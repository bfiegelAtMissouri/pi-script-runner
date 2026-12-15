"""
Robot API system tests: driving. For instructors; not a student example.

Checks, on a real robot, that robot_api.py drives the way its documentation says. Each test runs one or more
Robot commands and states the expected result; the tester watches the robot and records PASS or FAIL. A report
with the robot, the robot_api version, and every result is printed at the end, ready to copy and send.

Setup:
- In the app, add this file and examples/robot_api/robot_api.py (the copy to test), then press Run. No OLED,
  camera, or distance sensor is needed.
- Put the robot on the floor with about 1.5 m of clear space in front of it and 1 m on each side.
- Mark the start position, for example with tape under the robot's front edge.

During the run, each test waits for Enter before it moves the robot (type s to skip it). Afterward, press Enter
if the robot did what was expected (PASS), or type what it did instead (FAIL). Stop ends the run and still
prints the report.
"""
import platform
import socket
import sys
import time

import robot_api
from robot_api import Robot

SPEED = 60                      # 0 to 255; slow enough to watch each movement
SETTLE_TIMEOUT_SECONDS = 6      # longest wait for drive_to() to arrive
STILL_METERS = 0.01             # two position readings this close count as standing still

PASS = "PASS"
FAIL = "FAIL"
SKIPPED = "SKIPPED"


class TestRun:
    """Runs the tests one at a time and keeps each result for the report."""

    def __init__(self, robot):
        self.robot = robot
        self.results = []           # (number, name, outcome, note)

    def test(self, number, name, commands, action, expected, before=""):
        """
        Purpose: describe a test, run it when the tester is ready, and record the tester's verdict
        Inputs:  number and name; commands - the Robot calls, as shown to the tester; action - runs them (a text
                 it returns is shown as measurements); expected - the result to look for; before - setup to do first
        """
        print("\n" + "-" * 72)
        print("TEST %s  %s" % (number, name))
        print("Runs:     %s" % commands)
        if before:
            print("Before:   %s" % before)
        if "s" == input("Press Enter to run this test (s to skip): ").strip().lower():
            self.results.append((number, name, SKIPPED, ""))
            return
        started = time.monotonic()
        result = action()
        measured = result if isinstance(result, str) else ""      # a test may return a line of measurements
        elapsed = time.monotonic() - started
        print("Measured: commands took %.1f s%s" % (elapsed, "; " + measured if measured else ""))
        print("Expected: %s" % expected)
        seen = input("Enter if it did that (PASS), or type what it did (FAIL): ").strip()
        if seen:
            self.results.append((number, name, FAIL, "%s (commands took %.1f s%s)"
                                 % (seen, elapsed, "; " + measured if measured else "")))
        else:
            self.results.append((number, name, PASS, ""))

    def report(self):
        """Prints every result and the totals."""
        print("\n" + "=" * 72)
        print("ROBOT API SYSTEM TEST REPORT: DRIVING")
        print("Date:        %s" % time.strftime("%Y-%m-%d %H:%M"))
        print("Robot:       %s" % socket.gethostname())
        print("robot_api:   %s" % getattr(robot_api, "__version__", "no version"))
        print("Python:      %s on %s" % (platform.python_version(), platform.machine()))
        print("-" * 72)
        for number, name, outcome, note in self.results:
            print("%-7s Test %-3s %s" % (outcome, number, name))
            if note:
                print("          Observed: %s" % note)
        counts = {outcome: sum(1 for result in self.results if outcome == result[2])
                  for outcome in (PASS, FAIL, SKIPPED)}
        print("-" * 72)
        print("%d passed, %d failed, %d skipped, of %d run or skipped"
              % (counts[PASS], counts[FAIL], counts[SKIPPED], len(self.results)))
        print("=" * 72)


def position_text(robot):
    """The robot's position, for the measurements line."""
    try:
        x, y = robot.read_position()
        return "position x = %.2f m, y = %.2f m" % (x, y)
    except RuntimeError as error:
        return "position unavailable (%s)" % error


def wait_until_still(robot):
    """drive_to() returns at once; this waits until the position stops changing, then gives it."""
    last = None
    still_readings = 0
    deadline = time.monotonic() + SETTLE_TIMEOUT_SECONDS
    while time.monotonic() < deadline:
        time.sleep(0.5)
        try:
            now = robot.read_position()
        except RuntimeError:
            continue
        if last is not None and abs(now[0] - last[0]) < STILL_METERS and abs(now[1] - last[1]) < STILL_METERS:
            still_readings += 1
            if 2 <= still_readings:
                break
        else:
            still_readings = 0
        last = now
    return position_text(robot)


def back_to_start(robot):
    """Asks the tester to put the robot back on the start mark, then makes that position and direction zero."""
    print("\nPut the robot back on the start mark, facing the open space.")
    input("Press Enter when it is in place: ")
    robot.reset_heading()
    robot.reset_position()


def run_tests(run):
    robot = run.robot
    robot.reset_heading()
    robot.reset_position()

    # ---- Driving by time and heading ----------------------------------------------------------------------------
    run.test("1", "Forward", "drive(60, 0, 2)",
             lambda: robot.drive(SPEED, 0, 2),
             "drives straight forward for about 2 s and stops facing the same way, with no turn or twitch as it "
             "stops; the commands take about 2.0 s.",
             before="the robot is on the start mark, facing the open space.")

    run.test("2", "Driving time", "drive(60, 0, 3)",
             lambda: robot.drive(SPEED, 0, 3),
             "moves forward for the whole time, neither stopping early nor running on; the commands take "
             "3.0 to 3.3 s.")

    run.test("3", "Heading while driving", "drive(60, 90, 2)",
             lambda: robot.drive(SPEED, 90, 2),
             "turns to its right (90 degrees clockwise from the start direction) and drives that way for about "
             "2 s; a slight curve while it turns is normal.")

    run.test("4", "Headings are directions, not turns", "drive(60, 90, 2)",
             lambda: robot.drive(SPEED, 90, 2),
             "does not turn again: it keeps driving the same way as in test 3. Heading 90 always means 90 degrees "
             "clockwise from the start (or from the last reset_heading()).")

    run.test("5", "stop() keeps the heading", "drive(60, 270, 1.5); stop()",
             lambda: (robot.drive(SPEED, 270, 1.5), robot.stop()),
             "turns to face left of the start direction, drives about 1.5 s, and stays facing that way when it "
             "stops; it does not swing back toward the start direction.")

    run.test("6", "Turning in place", "drive(0, 180, 2)",
             lambda: robot.drive(0, 180, 2),
             "turns on the spot to face back toward the start, without driving forward, then stays still.")

    run.test("7", "Turning in place back to heading 0", "drive(0, 0, 2)",
             lambda: robot.drive(0, 0, 2),
             "turns on the spot to face the start direction again, without driving.")

    # ---- Driving backward ----------------------------------------------------------------------------------------
    run.test("8", "Backward", "drive_backward_seconds(60, 0, 2)",
             lambda: robot.drive_backward_seconds(SPEED, 0, 2),
             "backs up for about 2 s with its front still pointing the start direction (no spin around), and "
             "does not turn as it stops.")

    run.test("9", "Backward at a heading", "drive_backward_seconds(60, 90, 2)",
             lambda: robot.drive_backward_seconds(SPEED, 90, 2),
             "turns to face right of the start direction and backs up, moving toward the left of where it "
             "started. Not yet confirmed on a robot: if it fails, note which way it faced and which way it moved.")

    run.test("10", "stop() after driving backward", "stop()",
             lambda: robot.stop(),
             "nothing moves; the robot keeps facing the way it faced at the end of test 9.")

    run.test("11", "reset_heading()", "drive(0, 90, 2); reset_heading(); drive(60, 0, 1.5)",
             lambda: (robot.drive(0, 90, 2), robot.reset_heading(), robot.drive(SPEED, 0, 1.5)),
             "turns on the spot to face right, then drives straight ahead the way it now faces, with no turn "
             "back: reset_heading() makes the current direction heading 0.")

    # ---- Position --------------------------------------------------------------------------------------------------
    back_to_start(robot)
    run.test("12", "read_position() after driving forward", "drive(60, 0, 2); read_position()",
             lambda: (robot.drive(SPEED, 0, 2), position_text(robot))[1],
             "drives forward about 2 s. Measure the distance from the start mark: y matches it in meters "
             "(within about 0.05), and x is within 0.05 of 0.")

    back_to_start(robot)
    run.test("13", "drive_to() forward", "drive_to(0, 0.5, 0.3, 0), then wait until the robot is still",
             lambda: (robot.drive_to(0, 0.5, 0.3, 0), wait_until_still(robot))[1],
             "drives about 0.5 m straight forward and stops facing forward; position about x = 0.00, y = 0.50.")

    run.test("14", "drive_to() sideways (which way is x?)", "drive_to(0.3, 0.5, 0.3, 0), then wait",
             lambda: (robot.drive_to(0.3, 0.5, 0.3, 0), wait_until_still(robot))[1],
             "moves about 0.3 m to its RIGHT and ends facing forward; position about x = 0.30, y = 0.50. Not yet "
             "confirmed on a robot: if it goes left instead, record FAIL with 'went left'.")

    run.test("15", "drive_to() final heading", "drive_to(0, 0.5, 0.3, 90), then wait",
             lambda: (robot.drive_to(0, 0.5, 0.3, 90), wait_until_still(robot))[1],
             "returns to about x = 0.00, y = 0.50 and ends facing LEFT: drive_to() headings are taken to count "
             "counterclockwise, unlike drive(). Not yet confirmed: if it faces right, record FAIL with 'faced "
             "right'.")

    run.test("16", "stop() after drive_to() with a final heading", "stop()",
             lambda: robot.stop(),
             "nothing moves. A turn here means robot_api's handling of drive_to() headings is wrong; record "
             "which way it turned.")

    run.test("17", "drive_to() final heading past 180", "drive_to(0, 0.5, 0.3, 270), then wait",
             lambda: (robot.drive_to(0, 0.5, 0.3, 270), wait_until_still(robot))[1],
             "turns in place to face RIGHT (270 counterclockwise equals 90 clockwise) and stays at about "
             "x = 0.00, y = 0.50. An error, no movement, or facing left is a FAIL.")

    run.test("18", "A drive command right after drive_to()", "drive_to(0, 0, 0.3, 0); drive(0, 0, 0.5)",
             lambda: (robot.drive_to(0, 0, 0.3, 0), robot.drive(0, 0, 0.5)),
             "the robot barely starts toward the start mark: drive_to() returns at once, and the drive command "
             "right after it replaces it. This is the RVR's normal behavior; scripts must wait for arrival "
             "before the next command (see position_drive.py). The same happens when a script ends right after "
             "drive_to(), because cleanup() stops the robot.")


def main():
    print("ROBOT API SYSTEM TESTS: DRIVING")
    print("robot_api %s, Python %s" % (getattr(robot_api, "__version__", "(no version)"), sys.version.split()[0]))
    robot = Robot(use_oled=False, use_distance_sensor=False, use_camera=False)
    run = TestRun(robot)
    try:
        run_tests(run)
    except KeyboardInterrupt:
        print("\nStopped by the Stop button (Ctrl+C); the remaining tests were not run.")
    finally:
        robot.cleanup()
        run.report()


if '__main__' == __name__:
    main()
