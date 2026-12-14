"""
Mission template: a starting point for a robot program of your own. It works as it is: the robot explores forward,
turns away from obstacles, and stops when it finds a red patch on the floor or when time runs out. Copy it, rename
it, and change the parts marked "Change" to make it do your mission.

How it is laid out, and why:

  Settings at the top     the numbers you will tune, in one place, with their units
  Small functions         each does one job and has a name that says what, so the main loop reads like a plan
  A state                 a word saying what the robot is doing now ("exploring", "avoiding"); the main loop
                          measures, then decides from the state and the measurements what to do next
  try / finally           cleanup() runs however the program ends, so Stop always stops the motors

Add robot_api.py together with this file before pressing Run. To try it without driving the hardware, add --simulate
in Settings, "Arguments for mission_template.py": the Robot prints what it would do and asks for each sensor reading.
"""
import sys
import time

from robot_api import Robot
from runner_io import say

# ---- Settings (Change: tune these for your mission) ----
SIMULATE = "--simulate" in sys.argv
SPEED = 50                  # 0 to 255
STEP_SECONDS = 0.4          # drive this long between measurements
OBSTACLE_MM = 300           # turn away when something is nearer than this
TURN_DEGREES = 90           # how far to turn away from an obstacle
GOAL_FLOOR_COLOR = "red"    # one of: black, white, red, green, blue, yellow
TIME_LIMIT_SECONDS = 60

EXPLORING_LIGHTS = (0, 255, 0)
AVOIDING_LIGHTS = (255, 120, 0)
GOAL_LIGHTS = (0, 0, 255)


# ---- Small functions (Change: add your own) ----
def obstacle_ahead(distance):
    """True when something is close in front. The distance is None when nothing is in range."""
    return distance is not None and distance < OBSTACLE_MM


def report(state, distance, floor):
    """Prints, and shows on the OLED, what the robot is doing and what it measured."""
    distance_text = "nothing in range" if distance is None else "%d mm" % distance
    print("%-10s %-16s floor %s" % (state, distance_text, floor))
    robot.setOLED_two_lines(state, "%s, %s" % (distance_text, floor))


robot = None
try:
    robot = Robot(simulation=SIMULATE, use_camera=False)
    say("Starting my mission.")

    state = "exploring"
    heading = 0
    obstacles_avoided = 0
    end_time = time.monotonic() + TIME_LIMIT_SECONDS

    while time.monotonic() < end_time:
        # 1. Measure.
        distance = robot.read_distance()
        floor = robot.read_floor_color_name()

        # 2. Decide. (Change: add states and the rules for moving between them.)
        if GOAL_FLOOR_COLOR == floor:
            state = "found goal"
        elif obstacle_ahead(distance):
            state = "avoiding"
        else:
            state = "exploring"
        report(state, distance, floor)

        # 3. Act.
        if "found goal" == state:
            break
        if "avoiding" == state:
            robot.set_all_led(*AVOIDING_LIGHTS)
            obstacles_avoided += 1
            heading = (heading + TURN_DEGREES) % 360
            robot.drive(0, heading, 1)          # speed 0 turns in place
        else:
            robot.set_all_led(*EXPLORING_LIGHTS)
            robot.drive(SPEED, heading, STEP_SECONDS)

    # Change: what the robot reports at the end.
    if "found goal" == state:
        robot.set_all_led(*GOAL_LIGHTS)
        say("I found the %s goal after avoiding %d obstacles." % (GOAL_FLOOR_COLOR, obstacles_avoided))
    else:
        say("Time is up. I avoided %d obstacles but did not find the goal." % obstacles_avoided)
    robot.wait(4)                               # time for the speech and to see the lights

except KeyboardInterrupt:
    print("Stopped by the Stop button (Ctrl+C)")

finally:
    if robot is not None:
        robot.cleanup()
