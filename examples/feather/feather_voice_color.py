"""
Voice color: say a color to the laptop and the Feather's screen turns that color.

Say (to the laptop's microphone): "red", "green", "blue", "white", "off", or "goodbye" to end the program.

How it works: listen.start() asks the app to listen for these phrases; listen.heard() returns the next phrase the
app heard, or None, without waiting, so the Feather keeps doing its own work (here, blinking a dot on the screen)
while it waits for a command. The app recognizes speech on the laptop and sends each phrase over the USB cable.

On the Feather, phrases and typed answers arrive on the same USB connection, so a script that listens calls
listen.stop() before input() and listen.start() again after it.

Run it: in the app, choose "Feather (USB)", add this file, and press Run. The first time, the app downloads its
speech model (about 40 MB).

Needs: the app on a Windows or Mac computer with a microphone; an Adafruit Feather with a built-in screen (for
example the ESP32-S3 TFT Feather) and CircuitPython 7 or newer. No libraries are needed. Without a screen, the
script only prints and says the colors.
"""
import time

import board
import displayio

from runner_io import listen, say

COLORS = {"red": 0xFF0000, "green": 0x00FF00, "blue": 0x0000FF, "white": 0xFFFFFF, "off": 0x000000}
PHRASES = list(COLORS) + ["goodbye"]

screen = None
dot = None
if hasattr(board, "DISPLAY"):
    display = board.DISPLAY
    background = displayio.Palette(1)
    background[0] = 0x000000
    dot_color = displayio.Palette(1)
    dot_color[0] = 0x808080
    screen = displayio.Group()
    screen.append(displayio.TileGrid(displayio.Bitmap(display.width, display.height, 1), pixel_shader=background))
    dot = displayio.TileGrid(displayio.Bitmap(12, 12, 1), pixel_shader=dot_color, x=display.width - 20, y=8)
    screen.append(dot)
    if hasattr(display, "root_group"):          # CircuitPython 8 and newer
        display.root_group = screen
    else:
        display.show(screen)

listen.start(PHRASES)
say("Say a color")
blink_at = time.monotonic()
try:
    while True:
        phrase = listen.heard()                 # None most of the time: the loop keeps going
        if "goodbye" == phrase:
            say("Goodbye")
            break
        if phrase is not None:
            print("Heard:", phrase)
            if screen is not None:
                background[0] = COLORS[phrase]
            say(phrase)
        # The Feather's own work, done every time around the loop, phrase or not: blink the dot.
        if dot is not None and blink_at <= time.monotonic():
            dot.hidden = not dot.hidden
            blink_at = time.monotonic() + 0.5
        time.sleep(0.05)
finally:
    listen.stop()
