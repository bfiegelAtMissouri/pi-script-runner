"""
Feather hello: the app and a Feather (CircuitPython) working together.

The script asks for your name (click in the app's output and type it, then press Enter), the laptop says hello,
and then it graphs two things for 20 seconds: a wave the script computes and the Feather's BOOT button (1 while
pressed). It prints them as a tuple, print((wave, button)), the way Mu Editor's plotter and many Adafruit guides do;
the app graphs such lines as "value 1" and "value 2". runner_io's plot(wave=wave, button=pressed) graphs the same
numbers with names instead.

Run it: in the app, choose "Feather (USB)", add this file, and press Run. The app copies it to the CIRCUITPY drive
and runs it; code.py is not changed.

Needs: an Adafruit Feather with CircuitPython 7 or newer (for example the ESP32-S3 TFT Feather), plugged in by USB.
No libraries are needed.
"""
import math
import time

import board
import digitalio

from runner_io import say

name = input("What is your name? ")
say("Hello " + name + ", from the Feather")

button = None
if hasattr(board, "BUTTON"):                    # the BOOT button on most Feathers; pressed reads False
    button = digitalio.DigitalInOut(board.BUTTON)
    button.switch_to_input(pull=digitalio.Pull.UP)

start = time.monotonic()
try:
    while time.monotonic() - start < 20:
        seconds = time.monotonic() - start
        wave = math.sin(seconds)
        pressed = 1 if button is not None and not button.value else 0
        print((round(wave, 3), pressed))       # a tuple of numbers: the app graphs it
        time.sleep(0.1)
    say("Done")
finally:
    if button is not None:
        button.deinit()
