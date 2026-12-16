# Script Runner app (Windows, macOS, Android)

The Script Runner app runs a Python script on a Raspberry Pi: it uploads the script and its files, shows its output
live, sends typed input, stops it with Ctrl+C, and speaks, plays, shows, graphs, and draws what the script sends with
`runner_io`. On Windows and Mac it can also run scripts on a CircuitPython board such as an Adafruit Feather,
plugged in by USB ([feather.md](feather.md)). It connects over SSH, signing in with the Pi account's user name and password, so the Pi needs nothing
beyond SSH and Python 3, which Raspberry Pi OS has ([installation.md](installation.md)). An update to the app needs
no change on the Pis.

## Install

Download the file for your computer from the repository's **Releases** page.

| File | For | First start |
| :--- | :--- | :--- |
| `ScriptRunner-Windows.exe` | Windows 10 and 11 | Windows may show "Windows protected your PC". Choose **More info**, then **Run anyway**. |
| `ScriptRunner-Mac-AppleSilicon.zip` | Macs with an M-series chip | Unzip, move **Script Runner** to Applications, then open it with right-click > **Open** and confirm. On recent macOS versions, if it is still blocked, open **System Settings > Privacy & Security** and choose **Open Anyway**. |
| `ScriptRunner-Mac-Intel.zip` | Macs with an Intel chip | As above |
| `ScriptRunner-Android.apk` | Android 7 or newer | Open the file on the phone and allow installing apps from that source when Android asks. |
| `runner_io-<version>-py3-none-any.whl` | The Python on a student's computer | Not an app: install it with pip so editors complete `say()`, `show()`, `plot()`, `draw`, and the rest, and show their help. See [runner-io.md](runner-io.md#completion-and-help-in-your-editor). |

The apps are not signed with a paid developer certificate, which is why each system asks for confirmation the
first time. Nothing needs to be installed besides the app itself.

On a Mac, the first connection may ask to allow Script Runner to find devices on the local network. Allow it, or
the app cannot reach the Pi.

## Use

1. Enter the Pi's IP address. The port is 22 (SSH's); change it only if your Pi uses a different one.
2. Enter the user name (normally `pi`) and the account's password.
3. **Add files…** (or drag files onto the box on the desktop): the `.py` file plus any sound or image files it uses.
   If you add more than one `.py` file, choose which one runs in the **Run:** list. When there are many files, the
   list scrolls instead of pushing the output down; drag the bar under it to make it taller or shorter (at most two
   thirds of the window). The app remembers the height, and **Restore defaults** in **Settings** resets it.
   **Examples** (beside **Settings**) lists the examples built into the app: **Use** puts an example's files in the
   list, ready to run, and **Copy to a folder…** saves them where you choose and adds those copies, so you can change
   them in your editor.
4. Press **Run**. To answer `input()`, click in the output and type, then press Enter (on Android, type in the box
   at the bottom). See [The console](#the-console).

   Each Run first reads the added files again and uses the ones that changed, so edits saved in another editor
   (VS Code, Thonny) are what runs; the output's first line names the files that changed. **Reload files** does the
   same without running, and each file shows when it was last updated. If a file was moved, renamed, or deleted, the
   app says so and runs nothing; remove it and add it again. Files that cannot be read again (the examples used
   directly) stay as they are. **Reload changed files before each run** in **Settings** turns the automatic reload
   off.
5. **Stop** (or the Esc key on the desktop) sends Ctrl+C to the script, so its `finally:` block runs. If the script
   does not stop within 3 seconds it is terminated, and then forced to quit if needed.

When a script ends with a Python error, a box above the output names the error, the file and line it points to (the
deepest line in your own files, not in a library), the line itself, and a hint for the common errors: a misspelled
name, a missing colon or bracket, a module that is not installed or a helper file that was not added, a Qwiic device
that does not answer, or another run still using the robot. Stopping a script is not an error.

When a script calls `plot()` (see [runner-io.md](runner-io.md)), a live graph appears above the output; drag the bar
between them to share the height. **Save data…** saves the numbers as a CSV file, and the graph is cleared at the
start of each run.

When a script draws with `draw` (see [runner-io.md](runner-io.md#drawing)), the drawing appears above the output, as
it is drawn, beside the graph when there is one; drag the bars to share the space. **Save drawing…** saves it as an
SVG file, the same file the script's `draw.save_svg()` writes on the Pi. The drawing is cleared at the start of each
run.

**Save run…** saves the latest run in a new folder inside one you choose: `output.txt` (a heading with the robot,
script, files, how it ended, and any error, then the output with the seconds from the start on each line), a `files`
folder with the files sent with the run as they were then, `plot.csv` when the script plotted, `drawing.svg` when it
drew, and a `shown` folder with the files it showed.

**Check robot** (beside **Run on Pi**) reports, without changing anything or moving the robot: the robot's
name, 32-bit or 64-bit system, and Python; free storage; whether the distance sensor (I2C 0x29) and the OLED display
(0x3C or 0x3D) answer; whether the camera is detected; any other Python programs still running (an earlier run that
did not end); and the RVR's battery level. Lines that need attention start with `!!`.

Each run is stopped automatically after the time limit in **Settings**: 300 seconds unless you change it, or 0 for
no limit. If a script cannot be confirmed stopped after the last step, the app stops waiting for it and says so,
rather than staying in "Stopping".

### The console

On Windows and Mac, the output area is a console: click in it and type, and each key goes to the running script as
it is typed. The Pi's terminal (or the Feather) shows what was typed, and Backspace works as in a terminal. Ctrl+C
stops the script (with text selected, it copies instead), and Ctrl+V pastes. With a Feather, the console also
reaches its `>>>` prompt between runs, with history (Up and Down) and completion (Tab); see
[feather.md](feather.md#type-in-the-output-the-console). The line under the status says where typed keys go. On
Android, an input box under the output sends a whole line when you press Enter.

### Feather (USB)

The list at the top left chooses where Run sends scripts: **Raspberry Pi (SSH)** or **Feather (USB)** (Windows and
Mac). In Feather mode the address and password fields are replaced by the board's name, its CircuitPython version,
and its serial port, with **Connect** to connect without running anything. The Pi commands row (**Run on Pi**,
**Check robot**, **Force stop all Python**) is hidden. Everything else works the same way. See
[feather.md](feather.md).

### Settings

**Settings** (beside the connection fields) opens the app's limits. Each is saved as soon as it is changed; a value
that is not allowed is reported and the previous one stays in effect. **Restore defaults** puts them all back.

| Setting | Default | Meaning |
| :--- | :--- | :--- |
| Time limit per run (s) | 300 | A run is stopped automatically after this long; 0 means no limit. |
| Files kept beside the output | 100 | Images and files from `show()`; the oldest is dropped past this |
| Largest file (MB) | 20 | Larger files from `show()` and `play()` are not downloaded; the output says so |
| Output kept (characters) | 200,000 | Older output is dropped past this |
| Pi command time limit (s) | 30 | Longest a command in the Pi command box may run |
| Local Python | automatic | Python that runs local files: a path or command; blank finds one |
| Local load time limit (s) | 120 | Longest the local files may take to load when a run starts |
| Local call time limit (s) | 60 | Longest one `remote_execute()` call may take on the laptop |
| Reload changed files before each run | On | Each Run first reads the added files again (see Use, step 4) |
| Arguments for *script* | none | Command-line arguments for the script selected in the **Run:** list (see below) |

**Arguments for *script*** passes command-line arguments to the script on every run, as `sys.argv[1:]`. Separate
them with spaces, and put quotes around one that contains spaces: `2.0 --simulate "two words"`. Each
script (by file name) keeps its own arguments, and they are kept when the app closes. They are not on the main screen,
since they rarely change; when a script has some, the first line of its output shows them, for example
`[Arguments: 2.0 --simulate]`, and **Save run…** records them. **Restore defaults** leaves them as they are.

**Disconnect** closes the app's connection to the Pi and returns the app to Ready. The app keeps its connection
open between runs, so use Disconnect when the connection seems stuck or before switching Pis. Closing the
connection sends a running script Ctrl+C. The next **Run** opens a new connection.

### Diagnostics

The app keeps a log of what it does (runs started and ended, buttons such as Stop and Disconnect, errors shown, local
function calls) in a `logs` folder: `%APPDATA%\ScriptRunner\logs` on Windows,
`~/Library/Application Support/ScriptRunner/logs` on macOS, and the app's private storage on Android. It never
records passwords, typed Pi commands, or script output. Each day has its own file, and files older than 14 days
are deleted.

When something unexpected goes wrong, the app saves a crash report (`crash-*.txt`) with the error's full details and
the most recent activity:

- An error in the user interface is reported in the app, which keeps running.
- An error on another thread that ends the app is recorded before it closes, and the app says so the next time it
  starts.

**Settings, Diagnostics** shows the folder and has **Open logs folder** (desktop) and **Copy latest report**, which
copies the newest report (or today's log) for pasting into an email or issue.

A crash inside native code (for example the graphics driver) can end the app before it can record anything. The
operating system usually keeps its own record: on Windows, Event Viewer, Windows Logs, Application (".NET Runtime" and
"Application Error" entries); on macOS, Console, Crash Reports (or `~/Library/Logs/DiagnosticReports`).

### Commands on the Pi

A command box under the Run controls runs any command on the Pi and shows its output, for example
`ps aux | grep python3`. Each command runs on its own short connection, so it works even while a script is
running or its connection is stuck. Commands that wait for input do not work there, and the app stops waiting for
a command after 30 seconds.

**Force stop all Python** sends Ctrl+C to every Python program the account started on the Pi (including scripts
started from the app or with `python3 -`), waits 2 seconds so `finally:` blocks can stop motors, then force-quits
whatever is left, and lists anything still running. Use it when a script or a previous session is stuck.

### Speech, sound, and images

Scripts use the `runner_io` functions ([runner-io.md](runner-io.md)). The app copies `runner_io.py` next to the
script on every run, so nothing needs to be installed on the Pi, and a new release of the app brings the new
`runner_io` with it.

| Function | App behavior |
| :--- | :--- |
| `say(text)` | Spoken with the system's text-to-speech (Windows speech, macOS `say`, Android text-to-speech) |
| `play(file)` | Played with the system's player. `.wav` works everywhere. macOS and Android also play `.mp3` (Android also `.ogg`); Windows plays `.mp3` only on computers that have its optional MPEG player, so use `.wav` for Windows users. |
| `video(port)` | Live video from a video server the script started on the robot, in a panel beside the graph and the drawing (Windows and Mac). See [runner-io.md](runner-io.md#video) |
| `show(file)` | Shown beside the output, any kind of file. Images (`.png`, `.jpg`, `.gif`, `.bmp`, `.webp`) are shown as pictures; `.svg` files are shown as a card (save one to open it in a web browser). Text files (`.csv`, `.txt`, `.json`, `.py`, and similar) are shown as a card with their first 20 lines. Other files are shown as a card with their name and size. |

Shown files are kept in the panel beside the output, in the order the script showed them, newest on screen as it
arrives, across runs and **Clear output**, until **Clear all** (the number kept is a setting). ◀ and ▶ move between
them. **Save…** saves the file on screen, and **Save all…** saves every file to a chosen folder, adding a number to
repeated names rather than replacing files. The Pi's copy is erased at the start of the next run, so save the files
you want to keep. A script can use `show()` to send any file it makes, such as a CSV of sensor readings, to the
laptop.

### Listening

When a script calls `listen.start()` ([runner-io.md](runner-io.md#listening)), the app turns on the computer's
default microphone and recognizes speech on the computer with Vosk, an offline recognizer: no audio leaves the
computer. While the script listens, a listening panel (with a red border) opens above the output. It shows the
phrases listened for, whether the microphone is on (or paused while the app speaks), a level bar that moves with
the sound the microphone picks up, what the recognizer last heard (even when it was not one of the phrases), and
the latest phrases sent to the script. When the level bar moves but the recognizer hears only "something that is
not one of the phrases", the microphone works and the words need to be clearer or closer to the script's
phrases. Each phrase heard
also appears in the output (🎤 go forward) as it is sent to the script. Listening stops when the script calls
`listen.stop()`, when the run ends, and on **Stop** or **Disconnect**; the panel closes then.

The panel can also send a phrase as if it had been heard, which is handy for testing a script quietly, in a noisy
room, or without a microphone: click one of the phrase buttons, or type a phrase in the panel's box and press
Enter. A typed phrase must be one of the script's phrases (capitals and punctuation do not matter), since the
recognizer only ever hears those; with `listen.start()` and no phrases, any text is sent. Entered phrases appear as
⌨ go forward.

- **The speech model:** the first time a script listens, the app downloads Vosk's small US English model (about
  40 MB, Apache 2.0 license) from alphacephei.com into its data folder (`speech` beside `settings.json`) and uses
  it from then on.
- **Microphone permission:** macOS asks the first time whether Script Runner may use the microphone. On Windows,
  **Settings > Privacy & security > Microphone** must allow desktop apps to use it. When the system keeps the app
  from the microphone, or the microphone is muted, the app gets only silence (not an error). After 3 seconds of
  nothing but silence (or no sound at all) the panel and the output say so, name the microphone, and give the steps for this system:
  the privacy setting, the input device and its volume, the mute key, then reopening Script Runner (the app reads
  the list of microphones when it starts). The panel returns to normal when sound arrives.
- **The app's own sound:** listening pauses while the app speaks a `say()` or plays a `play()` sound, and for 0.4
  seconds after, so the app does not hear itself.
- **Android:** the Android app does not use the microphone; the panel opens without it, so phrases can still be
  clicked or typed.

### Local functions

Check **Local** beside a file to keep it on this computer instead of sending it to the Pi. When a run starts,
Local `.py` files are imported with this computer's Python, and the robot's script calls their functions with
`remote_execute()` ([runner-io.md](runner-io.md#local-functions-app-only)). Other local files (for example
a model's weights) are placed beside them. This lets heavy work, such as Ultralytics YOLO, run on the laptop.

- The output shows `[Local functions: ...]` when they are loaded, `💻 name` for each call, and anything they print,
  marked `[local]`. A file that cannot be loaded stops the run before the script starts, with Python's error.
- Python: the app uses the Windows launcher (`py -3`), `python3`, or `python`, whichever it finds first. To use a
  specific one, for example a virtual environment with Ultralytics installed, set **Local Python** in Settings to
  its path.
- Not available on Android, which has no Python.

### Passwords

- **Remember (secure storage)** saves the password in the operating system's secure store: Windows
  Credential Manager, the macOS Keychain, or (on Android) encrypted with a key held in the Android Keystore.
  It is never written to a file by the app, and it is off unless you check the box. Unchecking it deletes the
  saved copy.
- The app's settings file (`settings.json` in the app's data folder) holds the IP address, port, user name, the
  options in **Settings** and beside the output, each script's arguments, and the SSH key fingerprints described
  below. It never holds the password.

### SSH host keys

The first time the app connects to a Pi over SSH, it saves that Pi's SSH identity (its host key fingerprint). If a
later connection to the same address presents a different identity, the app refuses to connect and says so. That
is expected after the Pi's system is reinstalled; otherwise another computer may be using that address. To trust
the new identity, press **Forget saved SSH key** and connect again.

## The Sphero RVR firmware warning

When the Sphero RVR SDK thinks the robot's firmware is out of date, it prints "A NEWER VERSION OF FIRMWARE IS
AVAILABLE" and waits at "Press any key to continue..." before the script can run. In the app, click in the output,
type anything, and press Enter to continue.

To stop the warning:

- **Update the robot's firmware** with the Sphero EDU app. This removes the warning until Sphero releases newer
  firmware.
- **Or turn the check off.** The SDK checks only when more than 7 days have passed since the date stored in a file
  named `.fw` in the folder that holds the `sphero_sdk` package. Storing a date in late 2037 turns the check off
  until then (a later date can crash the SDK on 32-bit Raspberry Pi OS). For an SDK installed with pip for the
  user, run this on the Pi (for example in the app's command box):

  ```bash
  echo 2145830400 > "$(python3 -c 'import os, sphero_sdk; print(os.path.dirname(os.path.dirname(sphero_sdk.__file__)))')/.fw"
  ```

  This also removes the few seconds the check adds to every script's start, and its use of the internet.

## How runs work on the Pi

For people maintaining the Pis:

- Files are copied with SFTP to `~/script_runner_ssh/run` (replaced on every run), with two helper files:
  `runner_io.py` and `_script_runner_shim.py`.
- The script runs as `python3 -u` in a terminal session (so `input()` works) under `flock` on
  `/tmp/pi-script-runner.lock`, so two students' apps connected to the same Pi never run scripts at the same time.
- Stop sends `SIGINT` to the script's Python process only, then `SIGTERM`, then `SIGKILL`, 3 seconds apart.
- If the connection drops while a script runs (Wi-Fi loss, laptop closed), the script receives `SIGHUP`, which
  the shim turns into `KeyboardInterrupt`, so the `finally:` block still runs.

## Building and releasing

The app is written in C# with .NET 10 and Avalonia, in the `app` folder:

```text
app/
  src/ScriptRunner.Core      The SSH connection, the output parser, and the drawing; no user interface
  src/ScriptRunner.App       The screen, shared by desktop and Android
  src/ScriptRunner.Desktop   Windows, macOS, and Linux app
  src/ScriptRunner.Android   Android app
  tests/ScriptRunner.Tests   Tests (xUnit v3)
```

Builds run only when started by hand: on GitHub, **Actions > Release > Run workflow**, on `main`. A run tests
everything (unless **Run the test suite before publishing** is turned off), builds the Windows, Mac, and Android
files and the `runner_io` package, and publishes them as a release named for the build date and time (marked as a
pre-release when **Mark the release as a pre-release** is checked, so the release students see as Latest stays the
previous one). Pushing does not start a build. The package's version is
that same date and time (pip writes 07:04 as `704`, for example `2026.1120.704`). Nothing needs to be built on your own computer.

To build or test locally, install the .NET 10 SDK, then from the `app` folder:

```bash
dotnet test --project tests/ScriptRunner.Tests
dotnet run --project src/ScriptRunner.Desktop
```

The SSH tests run only when these environment variables name an SSH account to test against (any Linux computer
or Pi with `python3`, `flock`, and `pkill`):

```text
SCRIPT_RUNNER_TEST_SSH_HOST, SCRIPT_RUNNER_TEST_SSH_PORT, SCRIPT_RUNNER_TEST_SSH_USER, SCRIPT_RUNNER_TEST_SSH_PASSWORD
```

The password is read only from the environment; never put it in a file in the repository.

The build treats every warning as an error and fails if a package is deprecated or has a known vulnerability. The
GitHub build also reports when newer package versions are available.

### Android signing (one-time setup)

Android installs a new version over an older one only when both are signed with the same key. The key is a
keystore file that must never be committed. GitHub needs it and its password as two repository secrets:

1. On GitHub, open the repository's **Settings > Secrets and variables > Actions**.
2. **New repository secret**: name `SCRIPTRUNNER_KEYSTORE_BASE64`, value the long text from the
   `SCRIPTRUNNER_KEYSTORE_BASE64` section of `android-signing-secrets.txt`.
3. **New repository secret**: name `SCRIPTRUNNER_KEYSTORE_PASSWORD`, value the password from the same file.
4. Keep `scriptrunner-release.keystore` and `android-signing-secrets.txt` somewhere safe outside the repository.
   If the keystore is lost, a new one works, but users must uninstall the old Android app before installing a new
   one.

Until the secrets are set, the Android job fails with a message saying so, and the Windows and Mac files are still
released. The Android file is added to each release a few minutes after the release appears.

To create a new keystore (Java's `keytool`):

```bash
keytool -genkeypair -v -keystore scriptrunner-release.keystore -alias scriptrunner -keyalg RSA -keysize 4096 -validity 10000
```
