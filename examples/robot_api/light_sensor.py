"""
Light and UV with the Robot API: reads the Adafruit LTR390 light sensor every second until Stop, graphs its light
level next to the RVR's own light sensor, shows the readings on the OLED, and turns the headlights on when it is
dark.

  get_light_level()      the LTR390's light level, in lux (a bright classroom is a few hundred)
  get_uv_level()         the LTR390's raw ultraviolet count; larger means more UV, but it has no unit
  get_uv_index()         an estimate of the UV index, as in a weather report (not for safety decisions)
  read_ambient_light()   the RVR's own light sensor, on top of the robot

The LTR390 is off unless the Robot is made with use_light_sensor=True. Indoor lights give almost no UV: try a
window, or sunlight outside. Cover the sensors with a hand to see the headlights come on.

Add robot_api.py together with this file before pressing Run.
"""
from robot_api import Robot
from runner_io import plot

SECONDS_BETWEEN_READINGS = 1
DARK_LUX = 20               # headlights on below this light level; try a value that suits your room
HEADLIGHTS = ["left_headlight", "right_headlight"]

robot = None
try:
    robot = Robot(use_light_sensor=True, use_distance_sensor=False, use_camera=False)
    headlights_on = False

    while True:
        lux = robot.get_light_level()
        uv_count = robot.get_uv_level()
        uv_index = robot.get_uv_index()
        rvr_light = robot.read_ambient_light()

        print("Light %.1f lux   RVR light %.1f   UV count %d   UV index %.1f" % (lux, rvr_light, uv_count, uv_index))
        plot(ltr390_lux=lux, rvr_light=rvr_light)
        robot.setOLED_two_lines("Light %d lux" % lux, "UV index %.1f" % uv_index)

        # Change the lights only when dark turns to light or back, not on every reading.
        dark = lux < DARK_LUX
        if dark != headlights_on:
            brightness = 255 if dark else 0
            for led_name in HEADLIGHTS:
                robot.set_individual_led(led_name, brightness, brightness, brightness)
            headlights_on = dark
            print("Dark: headlights on" if dark else "Light: headlights off")

        robot.wait(SECONDS_BETWEEN_READINGS)

except KeyboardInterrupt:
    print("Stopped by the Stop button (Ctrl+C)")

finally:
    if robot is not None:
        robot.cleanup()
