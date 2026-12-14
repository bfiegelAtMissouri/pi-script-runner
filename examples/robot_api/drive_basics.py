"""
Driving with the Robot API: forward, backward, turning in place, and driving at a heading.

A heading is a direction in degrees, counted clockwise from the way the robot faced when it started (or at the
last reset_heading()): 0 is straight ahead, 90 right, 180 back, 270 left. Headings stay fixed to the room, so
drive(speed, 90, ...) always goes the same way, whichever way the robot faces before it.

  drive(speed, heading, seconds)                   turns to face the heading, then drives forward
  drive_backward_seconds(speed, heading, seconds)  faces the heading, then drives backward
  drive(0, heading, seconds)                       speed 0 turns in place to face the heading
  reset_heading()                                  makes the way the robot faces now heading 0

Speed goes from 0 to 255. Clear about a meter of floor around the robot before pressing Run.

Add robot_api.py together with this file before pressing Run. To try it without driving the hardware, add --simulate
in Settings, "Arguments for drive_basics.py": the Robot prints each command instead.
"""
import sys

from robot_api import Robot
from runner_io import say

SIMULATE = "--simulate" in sys.argv
SPEED = 60
SECONDS = 1.5
TURN_SECONDS = 1        # time to turn in place; more than enough for a half turn


def announce(text):
    """Says and prints what the robot is about to do."""
    print(text)
    say(text)


robot = None
try:
    robot = Robot(simulation=SIMULATE, use_oled=False, use_distance_sensor=False, use_camera=False)

    announce("Forward, then backward to where I started.")
    robot.drive(SPEED, 0, SECONDS)
    robot.drive_backward_seconds(SPEED, 0, SECONDS)

    announce("To my right and back. I turn to face each heading before driving.")
    robot.drive(SPEED, 90, SECONDS)
    robot.drive(SPEED, 270, SECONDS)

    announce("Turning in place to face each way in turn.")
    for heading in (90, 180, 270, 0):
        robot.drive(0, heading, TURN_SECONDS)

    announce("Facing right, then making that heading zero.")
    robot.drive(0, 90, TURN_SECONDS)
    robot.reset_heading()
    robot.drive(SPEED, 0, SECONDS)              # heading 0 is now the direction it faced after the turn
    robot.drive_backward_seconds(SPEED, 0, SECONDS)

    announce("Done.")

except KeyboardInterrupt:
    print("Stopped by the Stop button (Ctrl+C)")

finally:
    if robot is not None:
        robot.cleanup()
