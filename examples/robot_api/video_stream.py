"""
Live video with the Robot API: starts the camera's video stream, shows it in the app with runner_io's video(),
prints the addresses to open it in a web browser too, and turns the robot slowly in place so there is something to
watch. The stream runs until Stop.

  robot.start_video_stream()   serves the camera on port 8001 while the script keeps running:
                                 http://<robot address>:8001/video      live video
                                 http://<robot address>:8001/snapshot   one picture; reload for a new one
  robot.stop_video_stream()    stops it (cleanup() also does)
  video(8001)                  (runner_io) shows the video at that port in the app's video panel; "Keep picture"
                               there adds the picture on the screen to the files beside the output

The two are separate: the Robot API serves the video, and video() tells the app where to find it. The laptop must
be able to reach the robot on that port, as it reaches it for SSH. Anyone who can reach it can watch, so use it only
on a network you trust. While it streams, the script can still use get_camera_image(), for example to look for a
color as camera_color_finder.py does.

Add robot_api.py together with this file before pressing Run. Needs a 64-bit robot (Picamera2) with OpenCV.
"""
import subprocess

from robot_api import Robot
from runner_io import video

PORT = 8001
TURN_DEGREES = 45
SECONDS_PER_VIEW = 4


def robot_address():
    """Returns the robot's network address (the first one hostname -I lists), or its name if it has none."""
    addresses = subprocess.run(["hostname", "-I"], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                               universal_newlines=True).stdout.split()
    if addresses:
        return addresses[0]
    return subprocess.run(["hostname"], stdout=subprocess.PIPE, universal_newlines=True).stdout.strip()


robot = None
try:
    robot = Robot(use_distance_sensor=False)
    robot.start_video_stream(port=PORT)
    video(PORT)                             # show it in the app

    address = robot_address()
    print("The video is in the app. To open it in a web browser too:")
    print("  Live video:  http://%s:%d/video" % (address, PORT))
    print("  Snapshot:    http://%s:%d/snapshot" % (address, PORT))
    print("Press Stop to end the stream.")
    robot.setOLED_two_lines("Video on port %d" % PORT, address)

    heading = 0
    while True:
        robot.wait(SECONDS_PER_VIEW)
        heading = (heading + TURN_DEGREES) % 360
        robot.drive(0, heading, 1)          # speed 0 turns in place

except KeyboardInterrupt:
    print("Stopped by the Stop button (Ctrl+C)")

finally:
    if robot is not None:
        robot.cleanup()                     # also stops the stream
