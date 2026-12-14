"""
Stopping before an obstacle with the Robot API: drives forward in short steps, measures the distance ahead between
steps, slows down as something gets near, and stops, says so, and backs away before it gets too close. The lights
show how near: green for clear, yellow for slowing, red for stopped. The distance is graphed in the app.

Each drive() ends with a stop, so a robot that must keep checking moves in short steps: drive a little, measure,
decide, repeat. Shorter steps react sooner; longer steps move more smoothly.

Point the robot at a wall or a box a meter or two away before pressing Run.

Add robot_api.py together with this file before pressing Run. To try it without driving the hardware, add --simulate
in Settings, "Arguments for obstacle_stop.py": the Robot asks for each distance instead of measuring it.
"""
import sys

from robot_api import Robot
from runner_io import plot, say

SIMULATE = "--simulate" in sys.argv
FAST_SPEED = 70
SLOW_SPEED = 35
STEP_SECONDS = 0.3
SLOW_MM = 600               # slow down when something is nearer than this
STOP_MM = 250               # stop when something is nearer than this
BACK_UP_SECONDS = 1
MAX_STEPS = 60              # gives up after this many steps, in case nothing is ahead

GREEN = (0, 255, 0)
YELLOW = (255, 200, 0)
RED = (255, 0, 0)


robot = None
try:
    robot = Robot(simulation=SIMULATE, use_camera=False)

    for step in range(MAX_STEPS):
        distance = robot.read_distance()        # None when nothing is in range
        if distance is not None:
            plot(distance=distance)

        if distance is not None and distance < STOP_MM:
            print("Step %d: %d mm. Stopping." % (step + 1, distance))
            robot.set_all_led(*RED)
            robot.setOLED_two_lines("Stopped", "%d mm" % distance)
            say("Something is in my way. Backing up.")
            robot.drive_backward_seconds(SLOW_SPEED, 0, BACK_UP_SECONDS)
            break

        if distance is not None and distance < SLOW_MM:
            speed = SLOW_SPEED
            robot.set_all_led(*YELLOW)
        else:
            speed = FAST_SPEED
            robot.set_all_led(*GREEN)
        distance_text = "clear" if distance is None else "%d mm" % distance
        print("Step %d: %s, speed %d" % (step + 1, distance_text, speed))
        robot.setOLED_two_lines("Speed %d" % speed, distance_text)
        robot.drive(speed, 0, STEP_SECONDS)
    else:
        say("I did not find anything in my way.")

except KeyboardInterrupt:
    print("Stopped by the Stop button (Ctrl+C)")

finally:
    if robot is not None:
        robot.cleanup()
