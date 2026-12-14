"""
Finding a colored object with the Robot API and OpenCV: takes a picture, finds the largest patch of a color in it,
boxes it, shows the picture in the app, and turns the robot toward it. The lights show the color while it is in
view.

get_camera_image() returns the picture as an OpenCV image (a numpy array of blue, green, red pixels), ready for
OpenCV's functions. take_picture() saves a picture to a file instead.

The color to look for is red unless an argument names another: add green, blue, or yellow in Settings,
"Arguments for camera_color_finder.py". Hold up a brightly colored object, or put one on the floor near the robot.

Add robot_api.py together with this file before pressing Run. Needs a 64-bit robot (Picamera2) with OpenCV.
"""
import sys

import cv2

from robot_api import Robot
from runner_io import say, show

# Colors as ranges of hue (0 to 179 in OpenCV), with enough saturation and brightness to rule out gray and black.
# Red sits at both ends of the hue circle, so it needs two ranges.
HUE_RANGES = {
    "red": [(0, 8), (170, 179)],
    "yellow": [(20, 35)],
    "green": [(40, 85)],
    "blue": [(95, 130)],
}
LIGHT_COLORS = {"red": (255, 0, 0), "yellow": (255, 200, 0), "green": (0, 255, 0), "blue": (0, 0, 255)}
MIN_SATURATION = 100
MIN_BRIGHTNESS = 70
MIN_AREA_PIXELS = 600       # ignores small specks; the picture is 640 x 480
LOOKS = 15
TURN_DEGREES = 15           # how far to turn when the object is off to one side
TURN_SECONDS = 0.6
PHOTO = "/tmp/color_finder.jpg"

words = [word.lower() for word in sys.argv[1:]]
target = words[0] if words and words[0] in HUE_RANGES else "red"


def find_color(image, color):
    """Returns the bounding box (x, y, width, height) of the largest patch of the color, or None."""
    hsv = cv2.cvtColor(image, cv2.COLOR_BGR2HSV)
    mask = None
    for low_hue, high_hue in HUE_RANGES[color]:
        in_range = cv2.inRange(hsv, (low_hue, MIN_SATURATION, MIN_BRIGHTNESS), (high_hue, 255, 255))
        mask = in_range if mask is None else cv2.bitwise_or(mask, in_range)
    contours, _ = cv2.findContours(mask, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    if not contours:
        return None
    largest = max(contours, key=cv2.contourArea)
    if cv2.contourArea(largest) < MIN_AREA_PIXELS:
        return None
    return cv2.boundingRect(largest)


def side_of(box, image_width):
    """Says which third of the picture the box's center is in."""
    x, _, width, _ = box
    center = x + width / 2
    if center < image_width / 3:
        return "left"
    if center > 2 * image_width / 3:
        return "right"
    return "center"


robot = None
try:
    robot = Robot(use_distance_sensor=False)
    print("Looking for", target)
    say("Looking for " + target)
    heading = 0
    last_side = None

    for look in range(LOOKS):
        image = robot.get_camera_image()
        box = find_color(image, target)

        if box is None:
            side = None
            robot.set_all_led(0, 0, 0)
            robot.setOLED_two_lines("Looking for", target)
        else:
            x, y, width, height = box
            side = side_of(box, image.shape[1])
            cv2.rectangle(image, (x, y), (x + width, y + height), (0, 255, 0), 3)
            cv2.putText(image, "%s, %s" % (target, side), (x, max(20, y - 8)),
                        cv2.FONT_HERSHEY_SIMPLEX, 0.7, (0, 255, 0), 2)
            robot.set_all_led(*LIGHT_COLORS[target])
            robot.setOLED_two_lines("Found " + target, side)

        cv2.imwrite(PHOTO, image)
        show(PHOTO)
        print("Look %d: %s" % (look + 1, "%s, box %s" % (side, box) if box else "not found"))
        if side != last_side:               # speak only when something changes, not on every picture
            if side is None:
                say("Not in view")
            elif "center" == side:
                say("%s, straight ahead" % target)
            else:
                say("%s, to the %s" % (target, side))
            last_side = side

        # Turn a little toward the object; drive() at speed 0 turns in place.
        if "left" == side:
            heading = (heading - TURN_DEGREES) % 360
            robot.drive(0, heading, TURN_SECONDS)
        elif "right" == side:
            heading = (heading + TURN_DEGREES) % 360
            robot.drive(0, heading, TURN_SECONDS)
        else:
            robot.wait(1)

except KeyboardInterrupt:
    print("Stopped by the Stop button (Ctrl+C)")

finally:
    if robot is not None:
        robot.cleanup()
