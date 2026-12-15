"""
Take a photo, work out whether red, green, or blue is strongest in it on
average, show the photo, and say the answer.

Requires: a 64-bit robot with a Raspberry Pi camera (Picamera2, which brings numpy).
"""
import time

from picamera2 import Picamera2

from runner_io import say, show

PHOTO_FILE = "photo.jpg"
PHOTO_SIZE = (640, 480)        # pixels
WARM_UP_SECONDS = 2            # lets the camera set its exposure


def dominant_color(camera):
    """
    Purpose: find which color is strongest, on average, in what the camera sees
    Inputs:  camera - a started Picamera2
    Returns: "RED", "GREEN", or "BLUE"
    """
    pixels = camera.capture_array()          # rows x columns x 3; "RGB888" stores each pixel as blue, green, red
    blue, green, red = pixels.mean(axis=(0, 1))
    print("Average red: %.1f  green: %.1f  blue: %.1f" % (red, green, blue))
    if red > green and red > blue:
        return "RED"
    if green > blue:
        return "GREEN"
    return "BLUE"


if '__main__' == __name__:
    camera = Picamera2()
    try:
        camera.configure(camera.create_still_configuration(main={"size": PHOTO_SIZE, "format": "RGB888"}))
        camera.start()
        time.sleep(WARM_UP_SECONDS)
        camera.capture_file(PHOTO_FILE)
        show(PHOTO_FILE)
        color = dominant_color(camera)
        print("Dominant color:", color)
        say("Mostly " + color.lower())
    except KeyboardInterrupt:
        print("Stopped by the Stop button (Ctrl+C)")
    finally:
        camera.close()                    # always release the camera, or the next script cannot use it
