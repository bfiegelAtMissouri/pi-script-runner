"""Student-friendly hardware interface for ENGR 1050 Sphero RVR robots.

Students import Robot from this file rather than calling the Sphero SDK or
VL53L1X library directly. Keep this file instructor-managed.
"""

# The date and time of this copy (year.month.day.hourminute). Change it with every edit, so
#   python3 -c "import robot_api; print(robot_api.__version__, robot_api.__file__)"
# shows which copy a script is using.
__version__ = "2026.12.15.1140"

import sys
import time
import cv2
import threading
import board
import adafruit_ltr390
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

import qwiic_oled_display

sys.path.append('/home/pi/sphero-sdk-raspberrypi-python')

from sphero_sdk import SpheroRvrObserver
from qwiic_vl53l1x import QwiicVL53L1X
from sphero_sdk import RvrStreamingServices
from sphero_sdk import RvrLedGroups
from picamera2 import Picamera2

class Robot:
    """Simple wrapper around the Sphero RVR and SparkFun VL53L1X sensor."""

    def __init__(self, simulation=False, use_oled = True, use_distance_sensor=True, use_camera = True, use_light_sensor=False):
        self.simulation_mode = bool(simulation)
        self.use_oled = bool(use_oled)
        self.use_distance_sensor = bool(use_distance_sensor)
        self.use_camera = bool(use_camera)
        self.use_light_sensor = bool(use_light_sensor)
        
        self.oled = None
        self.rvr = None
        self.distance_sensor = None
        self.camera = None
        self.light_sensor = None
        self._camera_lock = threading.Lock()
        self._video_server = None
        self._video_thread = None
        self._video_stop = threading.Event()

        #Values used by sensors
        self.ambient_light = None
        self.detected_color = None
        self.position = None
        self.heading = 0        # the heading of the last drive; stop() holds it so the robot does not turn

        print("Initializing robot...")

        if self.simulation_mode:
            print("Robot ready in simulation mode.")
            return
        
      
        # If any part fails to start, release the parts that did start, so the RVR connection is not left open
        # and the next run can use the robot.
        try:
            # ORDER IS IMPORTANT
            if self.use_oled:
                self._initialize_oled()

            self._initialize_rvr()

            if self.use_distance_sensor:
                self._initialize_distance_sensor()
            if self.use_camera:
                self._initialize_camera()
            if self.use_light_sensor:
                self._initialize_light_sensor()
            if self.use_oled:
                self.setOLED("Robot Ready!")
        except BaseException:
            self.cleanup()
            raise

        print("Robot ready.")

    # -------------------------
    # HARDWARE INITIALIZATION
    # -------------------------

    def _initialize_oled(self):
        self.oled = qwiic_oled_display.QwiicOledDisplay()
        self.oled.begin()
        self.oled.set_font_type(0)
        self.oled.flip_vertical(True)
        self.oled.flip_horizontal(True)
        self.oled.clear(self.oled.PAGE)
        self.oled.display()

    def _initialize_rvr(self):
        """Initalize after OLED"""
        self.rvr = SpheroRvrObserver()
        self.rvr.wake()
        time.sleep(2)
        self.rvr.reset_yaw()

    def _initialize_distance_sensor(self):

        self.distance_sensor = QwiicVL53L1X()

        # sensor_init() returns None (older library versions) or 0 when the sensor answered. It waits for the
        # sensor's first measurement, but only for about 50 quick checks, which can end before the measurement
        # does (about 100 ms); then it returns an error. The measurement carries on, so another try after a short
        # pause works.
        for _ in range(5):
            if self.distance_sensor.sensor_init() in (None, 0):
                return
            time.sleep(0.2)
        self.distance_sensor = None
        raise RuntimeError("The distance sensor did not respond. Check its Qwiic cable.")
        
    def _initialize_light_sensor(self):
        """Initialize the external Adafruit LTR390 over I2C."""
        self.light_sensor = adafruit_ltr390.LTR390(board.I2C())

    def _initialize_camera(self):
        """Intialize the Raspberry Pi Camera"""
        self.camera = Picamera2()
        config = self.camera.create_video_configuration(
            main={"size": (640, 480), "format": "RGB888"}
        )

        self.camera.configure(config)
        self.camera.start()

        # Give automatic exposure/white balance a moment to settle
        time.sleep(2)

   # -------------------------
   # SENSOR HANDLERS
   # -------------------------
    def _ambient_light_handler(self, sensor_data):
        """Store the ambient light value received from the RVR."""

        self.ambient_light = sensor_data["AmbientLight"]["Light"]
  
    def _color_detected_handler(self, color_detected_data):
        """Store the RGB color detected by the RVR floor sensor."""
        my_color = color_detected_data["ColorDetection"]

        self.detected_color = (
            my_color["R"],
            my_color["G"],
            my_color["B"]
        )

    def _position_handler(self, sensor_data):
        """Store locator data received from the RVR."""

        locator = sensor_data["Locator"]

        if locator["is_valid"]:
            self.position = (
            locator["X"],
            locator["Y"]
        )
   
    # -------------------------
    # LED Dictionary
    # -------------------------

    LED_NAMES = {
        "right_headlight": RvrLedGroups.headlight_right,
        "left_headlight": RvrLedGroups.headlight_left,
        "battery_door_front": RvrLedGroups.battery_door_front,
        "battery_door_rear": RvrLedGroups.battery_door_rear,
        "power_button_front": RvrLedGroups.power_button_front,
        "power_button_rear": RvrLedGroups.power_button_rear,
        "brakelight_left": RvrLedGroups.brakelight_left,
        "brakelight_right": RvrLedGroups.brakelight_right,
        "status_left": RvrLedGroups.status_indication_left,
        "status_right": RvrLedGroups.status_indication_right,
        "undercarriage": RvrLedGroups.undercarriage_white,
    }

    # -------------------------
    # STUDENT COMMANDS
    # -------------------------

    @staticmethod
    def _clamp(value, low, high):
        return max(low, min(high, int(value)))

    @staticmethod
    def _ask_number(prompt):
        """In simulation mode: asks for a sensor value until a number is typed."""
        while True:
            text = input(prompt).strip()
            try:
                return float(text)
            except ValueError:
                print("Type a number, for example 120.")

    def drive(self, speed, heading, duration):
        """Drive using speed 0-255, heading 0-359 degrees, and seconds."""
        speed = self._clamp(speed, 0, 255)
        heading = int(heading) % 360
        duration = max(0.0, float(duration))
        self.heading = heading

        if self.simulation_mode:
            print(f"Driving: speed={speed}, heading={heading}, duration={duration}")
            time.sleep(duration)
            return

        try:
            self.rvr.drive_control.drive_forward_seconds(
                speed=speed,
                heading=heading,
                time_to_drive=duration,
            )
        finally:
            self.stop()

    def reset_heading(self):
        """Make the robot's current direction heading zero"""
        self.heading = 0
        if self.simulation_mode:
            print("Heading reset to 0")
            return
        self.rvr.reset_yaw()

    def reset_position(self):
        """Reset the RVR locator so the current position becomes X=0, Y=0."""

        if self.simulation_mode:
            self.position = (0.0, 0.0)
            print("Position reset to (0, 0).")
            return

        self.rvr.reset_locator_x_and_y()

        # Clear the previously stored locator reading
        self.position = None

        # Give the RVR a short moment to process the reset
        time.sleep(0.25)

    def drive_backward_seconds(self, speed, heading, duration):
        speed = self._clamp(speed, 0,255)
        heading = int(heading) % 360
        duration = max(0.0, float(duration))
        self.heading = heading

        if self.simulation_mode:
            print( 
                f"Driving backward: speed={speed}, "
                f"heading={heading}, "
                f"duration={duration}"
            )
            time.sleep(duration)
            return
        self.rvr.drive_control.drive_backward_seconds(
            speed,
            heading,
            duration
        )
    
    def drive_to(self, x, y, speed=0.3, final_heading=0):
        """Drive to an X/Y position using SI units."""

        x = float(x)
        y = float(y)
        speed = float(speed)
        final_heading = int(final_heading) % 360

        if self.simulation_mode:
            print(
                f"Driving to X={x}, Y={y}, "
                f"speed={speed}, "
                f"final heading={final_heading}"
            )
            self.position = (x, y)
            return

        # final_heading counts counterclockwise (90 = left), drive() headings clockwise (90 = right).
        self.heading = (-final_heading) % 360
        self.rvr.drive_to_position_si(
            final_heading,
            x,
            y,
            speed,
            0
        )

    def stop(self):
        """Stop the RVR immediately, still facing the heading it was driving."""
        if self.simulation_mode:
            print("Robot stopped.")
            return
        
        if self.rvr is not None:
            # Speed 0 at a heading turns the robot to face it, so stop at the heading it was driving.
            self.rvr.drive_with_heading(
                speed=0,
                heading=self.heading,
                flags=0
            )

    def read_position(self, timeout=3):
        """Return locator data from the RVR."""

        if self.simulation_mode:
            # drive_to() sets the simulated position; driving by time does not change it.
            if self.position is None:
                self.position = (0.0, 0.0)
            return self.position

        self.position = None

        self.rvr.sensor_control.add_sensor_data_handler(
            service=RvrStreamingServices.locator,
            handler=self._position_handler
        )

        self.rvr.sensor_control.start(interval=250)

        start_time = time.time()

        while self.position is None:

            if time.time() - start_time > timeout:
                self.rvr.sensor_control.stop()

                raise RuntimeError(
                    "No position data received."
                )

            time.sleep(0.1)

        self.rvr.sensor_control.stop()

        return self.position

    def set_all_led(self, red, green, blue):
        """Set all RVR LEDs to one RGB color; each value is 0-255."""
        red = self._clamp(red, 0, 255)
        green = self._clamp(green, 0, 255)
        blue = self._clamp(blue, 0, 255)

        if self.simulation_mode:
            print("LED:", red, green, blue)
            return

        self.rvr.led_control.set_all_leds_rgb(
            red=red,
            green=green,
            blue=blue
        )

    def set_individual_led(self, led_name, red, green, blue):
        """Set one RVR LED to an RGB color."""

        led_name = str(led_name).lower()

        if led_name not in self.LED_NAMES:
            valid_names = ", ".join(self.LED_NAMES.keys())

            raise ValueError(
                f"Unknown LED name: {led_name}. "
                f"Valid names are: {valid_names}"
            )

        red = self._clamp(red, 0, 255)
        green = self._clamp(green, 0, 255)
        blue = self._clamp(blue, 0, 255)

        if self.simulation_mode:
            print(
                f"LED {led_name}: "
                f"red={red}, green={green}, blue={blue}"
            )
            return

        self.rvr.led_control.set_led_rgb(
            self.LED_NAMES[led_name],
            red,
            green,
            blue
        )

    def read_distance(self):
        """
        Take one VL53L1X reading and return the distance in millimeters, or None when the sensor has no
        trustworthy reading: usually because nothing is in range, so the light it sends out does not come back
        strongly enough. Check for None before using the number, for example:

            distance = robot.read_distance()
            if distance is None:
                print("Nothing in range")
            elif distance < 300:
                print("Close!")
        """
        if self.simulation_mode:
            while True:
                text = input("Enter simulated distance in millimeters (Enter for nothing in range): ").strip()
                if not text:
                    return None
                try:
                    return float(text)
                except ValueError:
                    print("Type a number, or press Enter for nothing in range.")
        if self.distance_sensor is None:
            raise RuntimeError("This Robot was started without a distance sensor.")

        self.distance_sensor.start_ranging()
        try:
            # Wait for the measurement to finish; reading earlier returns an old or empty value.
            deadline = time.monotonic() + 1.0
            while not self.distance_sensor.check_for_data_ready():
                if deadline < time.monotonic():
                    raise RuntimeError("No reading from the distance sensor.")
                time.sleep(0.005)
            distance = self.distance_sensor.get_distance()
            # The sensor always gives a number; its range status says whether to trust it (0 = valid). With
            # nothing in range the status is a failure and the number is meaningless.
            status = self.distance_sensor.get_range_status()
            self.distance_sensor.clear_interrupt()
            return float(distance) if 0 == status else None
        finally:
            self.distance_sensor.stop_ranging()
    
    def _check_oled(self):
        """Returns False in simulation mode (the text is printed instead); raises if there is no OLED."""
        if self.simulation_mode:
            return False
        if self.oled is None:
            raise RuntimeError("This Robot was started without the OLED; use Robot(use_oled=True).")
        return True

    def setOLED(self, message):
        """Display one line of text on the OLED."""
        if not self._check_oled():
            print(f"OLED: {message}")
            return
        self.oled.clear(self.oled.PAGE)
        self.oled.set_cursor(0, 0)
        self.oled.print(str(message))
        self.oled.display()

    def setOLED_two_lines(self, line1, line2):
        """Display two lines of text on the OLED."""
        if not self._check_oled():
            print(f"OLED: {line1} / {line2}")
            return

        self.oled.clear(self.oled.PAGE)
        self.oled.set_cursor(0, 0)
        self.oled.print(str(line1))
        self.oled.set_cursor(0, 12)
        self.oled.print(str(line2))
        self.oled.display()

    def get_light_level(self):
        """Return external LTR390 ambient illumination in lux."""
        if self.simulation_mode:
            return self._ask_number("Enter simulated light level in lux: ")
        if self.light_sensor is None:
            raise RuntimeError("LTR390 not initialized; use Robot(use_light_sensor=True).")
        return self.light_sensor.lux

    def get_uv_level(self):
        """Return the external LTR390 raw UV sensor count (not UV index)."""
        if self.simulation_mode:
            return self._ask_number("Enter simulated UV count: ")
        if self.light_sensor is None:
            raise RuntimeError("LTR390 not initialized; use Robot(use_light_sensor=True).")
        return self.light_sensor.uvs

    def get_uv_index(self):
        """Return the LTR390 estimated UV index; not a safety-grade reading."""
        if self.simulation_mode:
            return self._ask_number("Enter simulated UV index: ")
        if self.light_sensor is None:
            raise RuntimeError("LTR390 not initialized; use Robot(use_light_sensor=True).")
        return self.light_sensor.uvi

    def read_ambient_light(self, timeout=3):
        """Return one ambient light measurement."""

        if self.simulation_mode:
            return self._ask_number("Enter simulated RVR ambient light: ")

        self.ambient_light = None

        self.rvr.sensor_control.add_sensor_data_handler(
            service=RvrStreamingServices.ambient_light,
            handler=self._ambient_light_handler
        )

        self.rvr.sensor_control.start(interval=250)

        start_time = time.time()

        while self.ambient_light is None:

            if time.time() - start_time > timeout:
                self.rvr.sensor_control.stop()

                raise RuntimeError(
                    "No ambient light data received."
                )

            time.sleep(0.1)

        self.rvr.sensor_control.stop()

        return self.ambient_light

    def read_floor_color_rgb(self, timeout=3):
        """Return the floor color detected by the RVR as (R, G, B)."""

        if self.simulation_mode:
            return (
                self._clamp(self._ask_number("Enter simulated floor red (0-255): "), 0, 255),
                self._clamp(self._ask_number("Enter simulated floor green (0-255): "), 0, 255),
                self._clamp(self._ask_number("Enter simulated floor blue (0-255): "), 0, 255),
            )

        self.detected_color = None

        self.rvr.sensor_control.add_sensor_data_handler(
            service=RvrStreamingServices.color_detection,
            handler=self._color_detected_handler
        )

        self.rvr.enable_color_detection(is_enabled=True)

        self.rvr.sensor_control.start(interval=250)

        start_time = time.time()

        while self.detected_color is None:

            if time.time() - start_time > timeout:

                self.rvr.enable_color_detection(is_enabled=False)
                self.rvr.sensor_control.stop()

                raise RuntimeError(
                "No floor color data received."
                )

            time.sleep(0.1)

        self.rvr.enable_color_detection(is_enabled=False)
        self.rvr.sensor_control.stop()

        return self.detected_color

    def read_floor_color_name(self):
        """Return a simple name for the detected floor color."""
        red, green, blue = self.read_floor_color_rgb()
    # Very dark surface
        if red < 50 and green < 50 and blue < 50:
            return "black"

        # Very light surface
        elif red > 180 and green > 180 and blue > 180:
            return "white"

        # Red is dominant
        elif red > green * 1.4 and red > blue * 1.4:
            return "red"
        # Green is dominant
        elif green > red * 1.4 and green > blue * 1.4:
            return "green"
        # Blue is dominant
        elif blue > red * 1.4 and blue > green * 1.4:
            return "blue"
        # Red + green produces yellow
        elif red > 100 and green > 100 and blue < 100:
            return "yellow"
        else:
            return "unknown"

    def _check_camera(self):
        if self.simulation_mode:
            raise RuntimeError("The camera does not work in simulation mode.")
        if self.camera is None:
            raise RuntimeError("Camera is not initialized; use Robot(use_camera=True).")

    def take_picture(self, filename="/tmp/robot_image.jpg"):
        """Take a picture and save it to a file."""

        self._check_camera()

        with self._camera_lock:
            self.camera.capture_file(filename)

        return filename
   
    def get_camera_image(self):
        """Take a picture and return it as an OpenCV image."""

        self._check_camera()

        with self._camera_lock:
            image = self.camera.capture_array()

        # No color conversion: despite its name, Picamera2's "RGB888" format stores each pixel as blue, green, red,
        # which is the order OpenCV expects. (Converting it again swapped red and blue: yellow showed as blue.)
        return image

    def _camera_jpeg(self):
        """Encode a current frame for the HTTP snapshot/video endpoints."""
        image = self.get_camera_image()
        ok, encoded = cv2.imencode(".jpg", image, [cv2.IMWRITE_JPEG_QUALITY, 80])
        if not ok:
            raise RuntimeError("Could not encode camera frame.")
        return encoded.tobytes()

    def start_video_stream(self, port=8001, host="0.0.0.0"):
        """Start a local-network HTTP snapshot and MJPEG server in the background.

        Browser URLs: http://PI_IP:PORT/snapshot and http://PI_IP:PORT/video
        No authentication: use only on a trusted classroom network.
        """
        self._check_camera()
        if self._video_server is not None:
            raise RuntimeError("Video stream is already running.")
        robot = self
        self._video_stop.clear()

        class CameraHandler(BaseHTTPRequestHandler):
            def do_GET(self):
                if self.path not in ("/snapshot", "/video"):
                    self.send_error(404, "Use /snapshot or /video")
                    return
                try:
                    if self.path == "/snapshot":
                        jpeg = robot._camera_jpeg()
                        self.send_response(200)
                        self.send_header("Content-Type", "image/jpeg")
                        self.send_header("Content-Length", str(len(jpeg)))
                        self.send_header("Cache-Control", "no-store")
                        self.end_headers()
                        self.wfile.write(jpeg)
                    else:
                        self.send_response(200)
                        self.send_header("Content-Type", "multipart/x-mixed-replace; boundary=frame")
                        self.send_header("Cache-Control", "no-store")
                        self.end_headers()
                        while not robot._video_stop.is_set():
                            jpeg = robot._camera_jpeg()
                            self.wfile.write(
                                b"--frame\r\nContent-Type: image/jpeg\r\n"
                                + b"Content-Length: " + str(len(jpeg)).encode("ascii")
                                + b"\r\n\r\n" + jpeg + b"\r\n"
                            )
                            self.wfile.flush()
                            time.sleep(0.1)  # Limit load to approximately 10 FPS.
                except (BrokenPipeError, ConnectionResetError):
                    pass  # Browser closed the stream.
                except Exception as exc:
                    print("Camera HTTP error:", exc)

        class CameraServer(ThreadingHTTPServer):
            daemon_threads = True
            allow_reuse_address = True

        self._video_server = CameraServer((host, int(port)), CameraHandler)
        self._video_thread = threading.Thread(
            target=self._video_server.serve_forever, daemon=True
        )
        self._video_thread.start()
        print(f"Camera stream running on port {port}: /snapshot and /video")

    def stop_video_stream(self):
        """Stop the HTTP stream without shutting down the camera."""
        self._video_stop.set()
        if self._video_server is not None:
            self._video_server.shutdown()
            self._video_server.server_close()
            self._video_server = None
        if self._video_thread is not None:
            self._video_thread.join(timeout=2)
            self._video_thread = None

    def wait(self, seconds):
        """Pause the program for a nonnegative number of seconds."""
        time.sleep(max(0.0, float(seconds)))

    def cleanup(self):
        """Safely shut down all robot hardware."""

        if self.simulation_mode:
            print("Robot shutdown complete.")
            return
        
    # Stop sensor streaming
        if self.rvr is not None:
            try:
                self.rvr.sensor_control.stop()
            except Exception:
                pass
    # Stop the HTTP stream before closing the camera
        self.stop_video_stream()

    # Close camera
        if self.camera is not None:
            self.camera.close()
            self.camera = None

    # Stop robot, turn off LEDs, close RVR connection
        if self.rvr is not None:
            self.stop()
            self.set_all_led(0, 0, 0)

        # Close the RVR SDK connection
        if self.rvr is not None:
            self.rvr.close()

    # Clear OLED
        if self.oled is not None:
            self.oled.clear(self.oled.PAGE)
            self.oled.display()
        
        print("Robot shutdown complete.")
    def __enter__(self):
        return self

    def __exit__(self, exc_type, exc_value, traceback):
        self.cleanup()
        return False
