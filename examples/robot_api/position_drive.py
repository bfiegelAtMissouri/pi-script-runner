"""
Driving to positions with the Robot API: the RVR keeps track of where it is, so it can be told where to go rather
than how long to drive. This example drives a triangle through target positions, reads where the robot thinks it
is as it goes, and draws its path in the app.

  reset_position()                          makes where the robot is now (0, 0)
  drive_to(x, y, speed, final_heading)      drives to (x, y), in meters: x to the right, y forward from the start
  read_position()                           returns (x, y), in meters, where the robot thinks it is

drive_to() returns as soon as the robot starts moving, so the program must wait for it to arrive: this example
reads the position twice a second until the robot is close to the target or has stopped moving.

speed is in meters per second, and final_heading is the way to face at the end, counted counterclockwise
(90 = left), the opposite of drive()'s headings. Each target here ends facing the next one.

The position comes from the wheels, so it drifts: mark the start on the floor and compare where the robot really
ends with where it thinks it is. Clear about a meter of floor in front of and to the right of the robot.

Add robot_api.py together with this file before pressing Run.
"""
import math
import time

from robot_api import Robot
from runner_io import draw, say, show

SPEED_MPS = 0.25
CLOSE_ENOUGH_M = 0.05       # counts as arrived within 5 cm of the target
STILL_M = 0.01              # moved less than this between readings: stopped
SECONDS_BETWEEN_READINGS = 0.5
# (x, y, facing at the end) for each corner of the triangle, back to the start.
TARGETS = [(0.0, 0.6, -90), (0.5, 0.6, 140), (0.0, 0.0, 0)]
MAP_FILE = "/tmp/position_drive.svg"


def drive_and_wait(robot, x, y, facing, path):
    """Drives to (x, y), adding each position read on the way to path, and returns where it ended."""
    robot.drive_to(x, y, SPEED_MPS, facing)
    # The longest it should take, with time to start, turn, and slow down.
    deadline = time.monotonic() + 5 + 3 * math.hypot(x - path[-1][0], y - path[-1][1]) / SPEED_MPS
    still_readings = 0
    while time.monotonic() < deadline:
        robot.wait(SECONDS_BETWEEN_READINGS)
        here = robot.read_position()
        moved = math.hypot(here[0] - path[-1][0], here[1] - path[-1][1])
        path.append(here)
        draw.polyline(path, color="royalblue", name="path")
        draw.marker(here[0], here[1], shape="circle", color="royalblue", name="robot")
        if math.hypot(x - here[0], y - here[1]) < CLOSE_ENOUGH_M:
            break
        # Stopped short of the target, for example blocked: two still readings in a row, so a pause to turn
        # at the start does not count.
        still_readings = still_readings + 1 if moved < STILL_M else 0
        if 2 <= still_readings:
            break
    return path[-1]


robot = None
try:
    robot = Robot(use_distance_sensor=False, use_camera=False)
    robot.reset_position()

    draw.canvas(-0.3, 0.8, -0.3, 0.9, grid=0.1)
    draw.marker(0, 0, shape="square", color="gray")
    draw.text(0.03, -0.08, "start", color="gray")
    for x, y, _ in TARGETS:
        draw.marker(x, y, shape="x", color="crimson")

    path = [robot.read_position()]
    for number, (x, y, facing) in enumerate(TARGETS, start=1):
        robot.setOLED_two_lines("Target %d" % number, "%.2f, %.2f m" % (x, y))
        end_x, end_y = drive_and_wait(robot, x, y, facing, path)
        missed_cm = 100 * math.hypot(x - end_x, y - end_y)
        print("Target %d (%.2f, %.2f): the robot thinks it is at (%.2f, %.2f), %.1f cm away"
              % (number, x, y, end_x, end_y, missed_cm))

    say("Back at the start, as far as I can tell.")

except KeyboardInterrupt:
    print("Stopped by the Stop button (Ctrl+C)")

finally:
    if robot is not None:
        robot.cleanup()

show(draw.save_svg(MAP_FILE))
