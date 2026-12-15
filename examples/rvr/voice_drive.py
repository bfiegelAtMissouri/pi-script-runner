"""
Voice drive: drive the RVR by talking to the laptop, while the robot keeps watching for obstacles on its own.

Say (to the laptop's microphone):
    "go forward"    drive forward until told otherwise, or until something is in the way
    "go back"       back up for a moment (there is no sensor behind the robot, so it stops by itself)
    "turn left"     turn a quarter turn left, then keep doing what it was doing
    "turn right"    the same, to the right
    "faster"        "slower"
    "stop"
    "how far"       the robot says how far away the nearest thing ahead is
    "goodbye"       end the program

How it works: listen.start() asks the app to listen for these phrases. The main loop runs ten times a second; each
time, listen.heard() returns the next phrase the app heard (or None, without waiting), so the robot keeps checking
its distance sensor while it waits for commands. Listening takes about a second to report a phrase, so "stop" is
not an emergency stop: the robot stops by itself for obstacles, and the Stop button (or Esc) always works.

The app recognizes speech on the laptop and pauses listening while it speaks, so it does not hear the robot's
replies. It downloads its speech model (about 40 MB) the first time a script listens.

Run it:
  With the robot:  press Run.
  No robot:        in Settings, "Arguments for voice_drive.py": --simulate. A pretend robot drives in a drawn room.

Needs: the app on a Windows, Mac, or Linux computer with a microphone; Sphero RVR or RVR+ with its Raspberry Pi
(Sphero RVR SDK) and the SparkFun Qwiic VL53L1X distance sensor facing forward.
"""
import math
import sys
import time

from runner_io import draw, listen, plot, say

PHRASES = ["go forward", "go back", "turn left", "turn right", "faster", "slower", "stop", "how far", "goodbye"]
SPEEDS = [30, 50, 80]           # 0 to 255; "faster" and "slower" move along this list
OBSTACLE_MM = 300               # stop driving forward when something is closer than this
BACK_SECONDS = 1.5              # how long "go back" drives backward
LOOP_SECONDS = 0.1              # how often the loop checks for phrases and obstacles
TURN_DEGREES = 90
TURN_SECONDS = 1.2              # time allowed for a turn in place
SENSOR_INIT_TRIES = 5           # sensor_init() can give up before the sensor is ready; see _init_distance_sensor()
SENSOR_INIT_PAUSE_SECONDS = 0.2

FORWARD = "forward"
BACKWARD = "backward"
STOPPED = "stopped"


class RealRobot:
    """The RVR and its distance sensor. heading is in degrees, clockwise, 0 = the way it faced at the start."""

    def __init__(self):
        sys.path.append("/home/pi/sphero-sdk-raspberrypi-python")
        from qwiic_vl53l1x import QwiicVL53L1X
        from sphero_sdk import DriveFlagsBitmask, SpheroRvrObserver
        self.flags = {FORWARD: DriveFlagsBitmask.none.value, BACKWARD: DriveFlagsBitmask.drive_reverse.value,
                      STOPPED: DriveFlagsBitmask.none.value}
        self.tof = QwiicVL53L1X()
        if not self._init_distance_sensor():
            raise SystemExit("The distance sensor did not respond. Check its Qwiic cable.")
        self.tof.start_ranging()
        self.rvr = SpheroRvrObserver()
        self.rvr.wake()
        time.sleep(2)
        self.rvr.reset_yaw()

    def _init_distance_sensor(self):
        """True if the distance sensor answered (sensor_init() returns 0, or None in older library versions)."""
        # sensor_init() waits for the sensor's first measurement, but only for about 50 quick checks, which can end
        # before the measurement does (about 100 ms); then it returns an error. The measurement carries on, so
        # another try after a short pause works.
        for _ in range(SENSOR_INIT_TRIES):
            if self.tof.sensor_init() in (None, 0):
                return True
            time.sleep(SENSOR_INIT_PAUSE_SECONDS)
        return False

    def drive(self, motion, speed, heading):
        self.rvr.drive_with_heading(0 if STOPPED == motion else speed, int(heading) % 360, self.flags[motion])

    def distance_mm(self):
        """The distance ahead in millimeters, or None when nothing is in range."""
        while not self.tof.check_for_data_ready():
            time.sleep(0.005)
        distance = self.tof.get_distance()
        status = self.tof.get_range_status()        # 0 = a reading to trust
        self.tof.clear_interrupt()
        return distance if 0 == status else None

    def update(self, seconds):
        pass

    def close(self):
        for step in (lambda: self.rvr.raw_motors(0, 0, 0, 0), self.tof.stop_ranging):
            try:
                step()
            except Exception as error:              # keep cleaning up; report what failed
                print("Cleanup step failed:", error)
        time.sleep(0.5)
        self.rvr.close()


class SimulatedRobot:
    """A pretend robot in a 3 m square room, drawn as it moves (x to the right, y forward, in meters)."""
    ROOM = 3.0
    METERS_PER_SECOND_PER_SPEED = 0.006

    def __init__(self):
        self.x, self.y, self.heading = self.ROOM / 2, self.ROOM / 2, 0.0
        self.motion, self.speed = STOPPED, 0
        self.path = [(self.x, self.y)]
        draw.canvas(0, self.ROOM, 0, self.ROOM, grid=0.5)
        draw.rect(0, 0, self.ROOM, self.ROOM, color="dimgray", width=3)
        self.draw_robot()

    def drive(self, motion, speed, heading):
        self.motion, self.speed, self.heading = motion, speed, heading % 360

    def distance_mm(self):
        """Distance to the wall ahead, or None beyond 4 m (as the real sensor)."""
        dx, dy = math.sin(math.radians(self.heading)), math.cos(math.radians(self.heading))
        limits = []
        for d, position in ((dx, self.x), (dy, self.y)):
            if 1e-9 < abs(d):
                limits.append(((self.ROOM if 0 < d else 0) - position) / d)
        meters = min(limits)
        return None if 4 < meters else int(meters * 1000)

    def update(self, seconds):
        if STOPPED == self.motion:
            return
        step = self.speed * self.METERS_PER_SECOND_PER_SPEED * seconds * (1 if FORWARD == self.motion else -1)
        self.x = min(self.ROOM - 0.05, max(0.05, self.x + step * math.sin(math.radians(self.heading))))
        self.y = min(self.ROOM - 0.05, max(0.05, self.y + step * math.cos(math.radians(self.heading))))
        self.path.append((self.x, self.y))
        self.draw_robot()

    def draw_robot(self):
        if 1 < len(self.path):
            draw.polyline(self.path, color="royalblue", name="path")
        draw.sector(self.x, self.y, 0.5, self.heading, 27, color="none", fill="gold", opacity=0.4, name="sensor")
        draw.marker(self.x, self.y, shape="circle", size=14, color="red", name="robot")

    def close(self):
        pass


def main():
    robot = SimulatedRobot() if "--simulate" in sys.argv else RealRobot()
    motion, speed_index, heading = STOPPED, 0, 0
    back_until = 0.0
    try:
        listen.start(PHRASES)
        say("Ready. Tell me where to go.")
        while True:
            phrase = listen.heard()                     # None most of the time: the loop keeps going
            distance = robot.distance_mm()
            if "go forward" == phrase:
                motion = FORWARD
            elif "go back" == phrase:
                motion, back_until = BACKWARD, time.monotonic() + BACK_SECONDS
            elif phrase in ("turn left", "turn right"):
                heading += -TURN_DEGREES if "turn left" == phrase else TURN_DEGREES
                robot.drive(STOPPED, 0, heading)        # turn in place first
                time.sleep(TURN_SECONDS)
            elif "faster" == phrase:
                speed_index = min(len(SPEEDS) - 1, speed_index + 1)
            elif "slower" == phrase:
                speed_index = max(0, speed_index - 1)
            elif "stop" == phrase:
                motion = STOPPED
            elif "how far" == phrase:
                say("Nothing is in range." if distance is None else "%d centimeters." % (distance // 10))
            elif "goodbye" == phrase:
                say("Goodbye.")
                break

            # The robot's own safety rules, checked every time around the loop, phrase or not.
            if FORWARD == motion and distance is not None and distance < OBSTACLE_MM:
                motion = STOPPED
                say("Something is in the way.")
            if BACKWARD == motion and back_until <= time.monotonic():
                motion = STOPPED

            robot.drive(motion, SPEEDS[speed_index], heading)
            robot.update(LOOP_SECONDS)
            plot(distance_mm=distance)                  # None (nothing in range) is left off the graph
            time.sleep(LOOP_SECONDS)
    except KeyboardInterrupt:
        print("Stopped by the Stop button (Ctrl+C)")
    finally:
        listen.stop()
        robot.close()


main()
