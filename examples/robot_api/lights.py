"""
Lights with the Robot API: lights each of the RVR's lights in turn and prints its name, then shows colors on all of
them and blinks the left turn signal. Use it to learn the names that set_individual_led() takes.

It also shows the other way to make sure cleanup() runs: "with Robot(...) as robot:" calls cleanup() when the block
ends, whether it finishes, fails, or is stopped with the Stop button.

Add robot_api.py together with this file before pressing Run. To try it without driving the hardware, add --simulate
in Settings, "Arguments for lights.py": the Robot prints what the lights would do instead.
"""
import sys

from robot_api import Robot

SIMULATE = "--simulate" in sys.argv
SECONDS_PER_LIGHT = 1
NAME_COLOR = (255, 120, 0)              # (red, green, blue): orange shows up well on every light
COLORS = [
    ("red", (255, 0, 0)),
    ("green", (0, 255, 0)),
    ("blue", (0, 0, 255)),
    ("yellow", (255, 255, 0)),
    ("purple", (128, 0, 255)),
    ("white", (255, 255, 255)),
]
LEFT_SIGNAL = ["left_headlight", "brakelight_left"]     # the lights a car blinks before turning left
SIGNAL_COLOR = (255, 160, 0)
BLINKS = 5


def set_lights(robot, led_names, red, green, blue):
    """Sets several lights to the same color."""
    for led_name in led_names:
        robot.set_individual_led(led_name, red, green, blue)


try:
    # The lights need only the RVR, so the other parts are left off; the script then runs without them attached.
    with Robot(simulation=SIMULATE, use_oled=False, use_distance_sensor=False, use_camera=False) as robot:
        robot.set_all_led(0, 0, 0)

        # Robot.LED_NAMES holds every name set_individual_led() accepts.
        for led_name in Robot.LED_NAMES:
            print("This is", led_name)
            robot.set_individual_led(led_name, *NAME_COLOR)
            robot.wait(SECONDS_PER_LIGHT)
            robot.set_individual_led(led_name, 0, 0, 0)

        for color_name, (red, green, blue) in COLORS:
            print("All lights", color_name)
            robot.set_all_led(red, green, blue)
            robot.wait(SECONDS_PER_LIGHT)
        robot.set_all_led(0, 0, 0)

        print("Left turn signal")
        for _ in range(BLINKS):
            set_lights(robot, LEFT_SIGNAL, *SIGNAL_COLOR)
            robot.wait(0.4)
            set_lights(robot, LEFT_SIGNAL, 0, 0, 0)
            robot.wait(0.4)

except KeyboardInterrupt:
    # The with block has already called cleanup(), which turned the lights off.
    print("Stopped by the Stop button (Ctrl+C)")
