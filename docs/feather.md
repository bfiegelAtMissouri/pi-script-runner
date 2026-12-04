# Running scripts on a Feather (CircuitPython)

The Script Runner app on Windows and Mac can also run scripts on an Adafruit Feather (or another CircuitPython board)
plugged into the computer by USB. Students write their code in an editor such as VS Code, and the app copies it to
the board, runs it, shows its output, and takes typed input. The same `runner_io` functions work as on the Pi, so a
Feather script can speak through the laptop with `say()`, graph with `plot()`, draw with `draw`, listen through the
laptop's microphone with `listen`, and call Python functions on the laptop with `remote_execute()`.

## Set up the board

1. Install CircuitPython 7 or newer on the board (version 9 or newer is best) from
   [circuitpython.org](https://circuitpython.org/downloads). The board then appears as a drive named **CIRCUITPY**.
2. Plug it in with a USB cable that carries data (some cables only charge).
3. Close other programs that use the board's serial connection: Mu, Thonny, a terminal program, or the serial
   monitor in VS Code. Only one program can use it at a time.

Libraries that a script imports (for example `adafruit_vl53l1x` for the distance sensor) go in the board's `lib`
folder as usual; the app does not install them. [circup](https://github.com/adafruit/circup) or the
[library bundle](https://circuitpython.org/libraries) installs them.

## Run a script

1. In the app, choose **Feather (USB)** in the list at the top left (where the Pi's address is in Pi mode).
2. **Add files…**: the `.py` file and any files it uses (sounds, images, helper modules).
3. Press **Run**.

The app finds the board by itself: its CIRCUITPY drive, and the serial port that goes with it. The line at the top
shows the board, its CircuitPython version, and the port. If the app cannot tell which port is the board's (for
example with two boards plugged in), enter the port in **Settings**, **Feather serial port**: `COM5` on Windows, or
`/dev/cu.usbmodem1101` on a Mac (the number varies).

What Run does:

1. Ctrl+C stops whatever the board is running, and the app waits for the board's `>>>` prompt.
2. The files, and `runner_io.py`, are copied to the CIRCUITPY drive. Files that are already the same there are not
   copied again.
3. The app tells CircuitPython to run the chosen file next (`supervisor.set_next_code_file`) and restarts it.
   `code.py` is not changed.
4. The output appears as the script prints it. CircuitPython's own messages ("soft reboot", "Code done running.",
   "Press any key to enter the REPL") are left out.

**Stop** (or Esc, or Ctrl+C in the output) sends Ctrl+C, so the script's `finally:` block runs. If the program does
not stop after two tries, the app stops waiting and says so; press the board's reset button. The time limit in
**Settings** applies as on the Pi (0 means no limit).

The connection stays open after a run, so anything the board prints later is shown too. **Disconnect** closes it.
**Connect** opens it without running anything, to see what the board prints or to use its `>>>` prompt.

## Type in the output (the console)

On Windows and Mac, the output area is a console: click in it and type. Each key goes to the program as it is typed,
as in a terminal:

| Key | What it does |
| :--- | :--- |
| Letters, numbers, Enter, Backspace | Answer `input()`, or type at the `>>>` prompt |
| Up and Down arrows | At the `>>>` prompt: earlier lines (history) |
| Left and Right arrows, Home, End | At the `>>>` prompt: move along the line |
| Tab | At the `>>>` prompt: complete a name (`board.` then Tab lists the board's pins) |
| Ctrl+C | Stop the program (with text selected, Ctrl+C copies instead) |
| Ctrl+D | At the `>>>` prompt: restart CircuitPython, which runs `code.py` |
| Ctrl+V | Paste. Several lines pasted at the `>>>` prompt use CircuitPython's paste mode, so they are not indented twice |

After a run, the first key gets the `>>>` prompt (the REPL), where Python lines run as they are typed. This is the
same prompt as in Mu's serial panel.

The console works the same way for a script on a Raspberry Pi, except that the Pi's terminal has no history,
completion, or cursor movement, so the arrows and Tab do nothing there.

## Graphs: plot() and Mu-style tuples

`plot()` from `runner_io` graphs named numbers, as on the Pi:

```python
from runner_io import plot
plot(distance=sensor.distance, light=light.value)
```

In Feather mode, the app also graphs any line that is only a tuple of numbers, as Mu Editor's plotter does, so
examples from Adafruit's guides work without changes:

```python
print((sensor.temperature, sensor.humidity))     # graphed as "value 1" and "value 2"
```

The tuple lines still appear in the output. **Save data…** saves the graph's numbers as a CSV file.

## Running without the laptop

When the board is powered on its own (a battery, a wearable), CircuitPython runs `code.py`. Run never changes
`code.py`, so to make a script the one that runs on its own, name it `code.py` (or copy it to the drive as
`code.py`). A script that runs without the app can still use `runner_io`: its messages are simply printed, and
`listen.heard()` returns None.

## What runner_io does on the board

| Function | On a Feather |
| :--- | :--- |
| `say()`, `play()`, `show()` | As on the Pi. `play()` and `show()` read the file from the CIRCUITPY drive, for example a `.wav` added with the script |
| `plot()`, `draw` | As on the Pi, except that `draw.save()` and `draw.save_svg()` fail (see below). `draw.load()` works |
| `listen` | As on the Pi. Phrases arrive over the USB serial connection, as typed answers do, so call `listen.stop()` before `input()` and `listen.start()` again after it (see below) |
| `remote_execute()` | As on the Pi; the answer arrives over the USB serial connection |

While a Feather script listens, typing in the app's output is turned off (the line under the status says so), and
the listening panel sends phrases instead; Ctrl+C and Stop still work. Typing comes back when the script calls
`listen.stop()`. To ask for typed input in a script that listens, pause the listening around `input()`:

```python
listen.stop()                        # the microphone is off while the student types
answer = input("How many laps? ")
listen.start(PHRASES)                # listening again
```

`listen.stop()` waits a moment (0.3 s) so a phrase the app was already sending is kept for `listen.heard()`
instead of being read by `input()`. Phrases spoken while listening is stopped are not heard. Phrases clicked or
typed in the app's listening panel travel the same way as heard ones, so the same applies to them. On the Pi, phrases
arrive as files instead, so `input()` and listening work at the same time without stopping.

While the board is plugged into a computer, only the computer can change files on CIRCUITPY; a script that tries to
write a file gets an error that says so. Arguments from **Settings** are not passed: CircuitPython has no
`sys.argv`.

## Editing in VS Code

VS Code works well for CircuitPython, with one setup step so it knows CircuitPython's modules (`board`,
`digitalio`, and the rest) instead of underlining them as errors:

```bash
pip install circuitpython-stubs
```

Install `runner_io` the same way for completion of `say()`, `plot()`, and the rest
([runner-io.md](runner-io.md#completion-and-help-in-your-editor)). Edit the files in a folder on the computer, add
them to the app, and press Run: each Run copies the saved changes to the board.

## Compared with Mu Editor

| Mu Editor (CircuitPython mode) | With VS Code and the app |
| :--- | :--- |
| Editor with Check and Tidy | VS Code (with `circuitpython-stubs`) |
| Save to CIRCUITPY, and the board restarts the program | Run copies the files and starts the chosen one |
| Serial panel and REPL | The console in the app's output |
| Plotter for `print((a, b))` tuples | The app's graph, for tuples and for `plot()` |
| | Speech, sounds, images, drawings, listening, and functions on the laptop through `runner_io` |

## Troubleshooting

| Message | What to do |
| :--- | :--- |
| No CircuitPython board was found | Use a data USB cable; wait until CIRCUITPY appears; install CircuitPython if it never does |
| Could not open the Feather's serial port ... | Close Mu, Thonny, a terminal program, or VS Code's serial monitor |
| More than one possible serial port | Enter the board's port in **Settings**, **Feather serial port** |
| The Feather did not stop its program for Ctrl+C | Press the board's reset button and run again |
| The Feather's USB connection closed | The board was unplugged or reset; the next Run or Connect reconnects |
| The Feather restarted (a file on its drive changed, or it was reset) | Saving a file to CIRCUITPY during a run restarts CircuitPython, which ends the run; keep your files on the computer and let Run copy them |
| The Feather has CircuitPython 6 ... | Install a newer CircuitPython |
