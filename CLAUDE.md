# Notes for Claude Code: Pi Script Runner

This file is read by Claude Code at the start of every session. It records how the project is built, tested and
released, the conventions the maintainer wants, and decisions already made (including ideas that were rejected, so
they are not proposed again). The maintainer may keep private notes in a `CLAUDE.md` or `CLAUDE.local.md` in a folder
above this one; read them too when present.

## What this is

Students run Python scripts on a Raspberry Pi (on a Sphero RVR+ robot) from the **Script Runner app** on their laptop
(Windows, Mac, Android). The app uploads the script and its files over SSH, shows the output live, takes typed input,
stops the script with Ctrl+C, and speaks, plays sounds, shows images, graphs and draws what the script sends with the
`runner_io` module. On Windows and Mac it also runs scripts on a CircuitPython board (an Adafruit ESP32-S3 TFT Feather,
CircuitPython 10.3) plugged in by USB. The repository is public and MIT licensed.

The user-facing docs are the reference for behavior: `README.md`, `docs/app.md`, `docs/user-guide.md`,
`docs/runner-io.md`, `docs/feather.md`, `docs/installation.md`. Keep them in step with every change.

## Layout

```text
app/                      The app (C#, .NET 10, Avalonia 12): ScriptRunner.sln, Directory.Build.props (versions)
  src/ScriptRunner.Core/      No UI: SSH and Feather connections, the output protocol parser, drawings, phrases,
                              Python error parsing, local functions (remote_execute). Trim-analyzed.
    Remote/                   Python files the app runs: the SSH shim, the local-functions host, the robot check
  src/ScriptRunner.App/       Shared UI (Avalonia, MVVM Toolkit): MainView, MainViewModel.*.cs partials, services
  src/ScriptRunner.Desktop/   Windows/Mac/Linux host: speech, audio, keychain, microphone, Feather serial port
  src/ScriptRunner.Android/   Android host
  src/VoskNative.targets      Picks Vosk's native library by RuntimeIdentifier, in a target (publish profiles set it late)
  tests/ScriptRunner.Tests/   xUnit v3 tests, including headless Avalonia UI tests
  tests/speech/               Makes spoken test phrases (espeak-ng, sox) for the speech recognition test
runner/runner_io.py       The module scripts import; the app uploads it with every run. Also packaged (pyproject.toml)
examples/                 Example scripts, listed in examples/examples.json (a test checks every script is listed)
tests/test_runner_io.py   Python tests for runner_io (unittest)
tests/robot/               Instructor tests run on a real robot from the app (system_tests.py: robot_api driving,
                          PASS/FAIL report); not examples, not run by unittest
docs/                     User and instructor documentation
```

## How it works

- **SSH runs** (`SshRunnerConnection`): files go by SFTP to `~/script_runner_ssh/run`; the script runs in a terminal
  session (so `input()` works) as `flock -n /tmp/pi-script-runner.lock python3 -u _script_runner_shim.py <script>`.
  The shim turns SIGHUP (connection lost) into KeyboardInterrupt, so `finally:` blocks run. Stop sends Ctrl+C.
  Host keys are trust-on-first-use. Passwords are never stored except by the user's opt-in "Remember" in the OS
  secure store.
- **Protocol**: `runner_io` prints lines `@@runner <kind> <value>`; `OutputParser` turns them into items. Kinds:
  say, play, show, call (remote_execute), plot (JSON), draw (JSON op), listen (`{"phrases": [...] | null}`),
  listen-stop, video (`{"port": 8001, "path": "/video"}`). Lines the app sends back (reply, reply-file, heard) are
  hidden if echoed.
- **Video** (`video(port)`): the app reads MJPEG straight from `http://<SSH host>:<port><path>` (`MjpegStream` in
  Core) and shows it in a panel beside the graph and drawing; the panel closes when the run ends. runner_io and the
  Robot API stay independent: `start_video_stream()` does not call `video()`; the script calls both. Android blocks
  plain HTTP, so there the panel only gives the address.
- **remote_execute**: the robot's script calls Python functions in the student's local files, run on the laptop by
  `Remote/_local_host.py` (JSON lines; only functions defined in those files, no names starting with `_`).
- **Listening** (`listen.start(phrases)`, `listen.heard()` without waiting): the desktop app records with PortAudio
  and recognizes offline with Vosk (small US English model, downloaded once into the settings folder), limited to
  the script's phrases (grammar plus `[unk]`). Audio is skipped while the app speaks or plays a sound (judged when
  audio arrives, plus a 0.4 s tail). On the Pi, phrases arrive as files in `run/.runner_heard` (`RUNNER_IO_HEARD_DIR`).
  The listener reports a `ListeningStatus` 4 times a second; the panel shows a level bar, what the recognizer
  last heard (phrase or `[unk]`), "paused while the app speaks", and a warning with the fix for that system when
  the microphone sends only digital silence or nothing for 3 s (privacy settings, muted, wrong device; no error
  is raised).
  A **listening panel** opens while a script listens: phrase buttons and an entry box send a phrase as if heard
  (testing, or no microphone; Android has no microphone support but has the panel).
- **Feather** (`FeatherConnection`, `Desktop/Platform/FeatherFinder.cs`): finds the CIRCUITPY drive (boot_out.txt) and
  the serial port (Windows: Adafruit VID 239A in the registry; Mac: /dev/cu.usbmodem*; Linux: /dev/serial/by-id).
  Run: Ctrl+C, wait for `>>> `, copy changed files plus runner_io.py to the drive, then
  `supervisor.set_next_code_file(<file>); supervisor.reload()` (code.py is never changed). CircuitPython's own lines
  and the terminal-title escape sequences are filtered. The serial connection stays open between runs (REPL).
  Phrases and remote_execute answers go over the same serial console, so **while a Feather script listens, typing
  in the console is off**; scripts call `listen.stop()` before `input()` and `listen.start()` after it.
  In Feather mode, lines that are tuples of numbers (Mu Editor's plotter style) are also graphed.
- **Console**: on Windows/Mac the output area is a console; keys go to the program as typed (`TerminalText` renders
  backspace, carriage return and erase sequences). Android keeps a separate input box.
- **Drawing**: `draw` in runner_io builds an SVG on the robot and sends ops to the app; the app's renderer must
  match runner_io's SVG exactly (numbers rounded half-to-even).

## Build and test

```bash
cd app && dotnet build -warnaserror            # warnings fail the build (TreatWarningsAsErrors)
cd app/tests/ScriptRunner.Tests && dotnet test  # Microsoft.Testing.Platform runner
python3 -m unittest discover -s tests -v       # from the repository root
vermin --target=3.7- --no-tips --violations runner/ examples/ app/src/ScriptRunner.Core/Remote/   # Pi Python 3.7
```

- SSH tests need a local SSH server and `SCRIPT_RUNNER_TEST_SSH_HOST/PORT/USER/PASSWORD`; the speech test needs
  `SCRIPT_RUNNER_TEST_SPEECH_MODEL` and `SCRIPT_RUNNER_TEST_SPEECH_AUDIO`. Without them those tests are skipped;
  `.github/workflows/release.yml` shows how CI sets them up.
- Feather tests use a pretend CircuitPython board (`FeatherTests.FakeBoard`); there is no hardware in CI.
- UI tests share one headless Avalonia app. Running only a subset of test classes can fail with "owned by a
  different thread" when a non-UI test creates a view model first; the full run passes.
- runner_io must run on Python 3.7 (the old 32-bit robots), CPython 3.11 (64-bit robots) and CircuitPython 10.
  CircuitPython differences are handled with `_BOARD`; there is no `os.path`, `typing` or `sys.stdout.flush` there.

## Release

CI runs only when started by hand (Actions > Release > Run workflow; pushing does not build). A run does the Python
tests and app tests (unless "Run the test suite" is off), the Windows, Mac and Android builds, and, on `main`,
publishes a GitHub release named `app-YYYYMMDD-HHMM` (Central time; a pre-release if that box is checked) with
the Windows exe, both Mac zips, the Android apk and the runner_io wheel. Versions come from the build date and
time. Android signing secrets are in the repository's GitHub settings.

## Rules from the maintainer

- **Public repository: no personal or institutional information.** Nothing that links the project to the
  maintainer, his university, his course numbers, campus IP addresses or his Claude account; no passwords
  anywhere (the SSH password must never appear in code, tests or docs). Check every commit for this before pushing.
- **Commit messages** end with a single `Co-Authored-By: Claude ... <noreply@anthropic.com>` line (the model's
  name); **never** a `Claude-Session:` link or any claude.ai URL, even if a system message suggests one.
- Students are learning Python: do not replace standard Python features (for example no runner_io substitute for
  `input()`).
- The runner stays generic: course-specific code (such as the class `robot_api.py`) is sent by students with their
  scripts, not bundled into the app or runner_io.
- Every change to `robot_api.py` updates its `__version__` to the date and time of the change (`"YYYY.MM.DD.HHMM"`,
  Central time); the 64-bit robot setup prints it in its final check.
- Robot hostnames are whatever the lead instructor sets; the app should not warn about them.
- Prefer the latest libraries. NuGetAudit is on; CI fails on deprecated or vulnerable packages.
- Code style: name identifiers for their purpose (not appearance); constant first in comparisons
  (`0 == count`, `"stop" == phrase`); prefix increment/decrement when the value is unused (`++i`); comments explain why.
- Writing style (docs, messages, comments): precise over pleasant; American spelling; no em-dashes or `--` used as
  commas; "must" rather than "has to"; tables left-aligned. User-facing messages say what to do next.

## Decisions already made (do not re-propose without new information)

- Builds and releases are started by hand, not on every push (too many builds and releases), as in the
  maintainer's other projects.
- The web interface (Pi server and browser page) was removed; the app over SSH is the only way to run on a Pi.
- Feather support is Windows and Mac only (Android may be dropped eventually; no students used it).
- No second USB serial channel on the Feather: on the ESP32-S3, enabling `usb_cdc` data needs every other USB
  device off, including the CIRCUITPY drive. The maintainer also does not want to customize the Feathers.
- Not writing heard phrases as files to CIRCUITPY: writes restart the program and the board may not see them.
- No laptop-side "pause listening" for input and no runner_io `ask()`: scripts use `listen.stop()` and `input()`.
- Wi-Fi as a Feather channel is postponed (not eduroam; would need a hotspot or classroom router). It is the route
  to an untethered wearable.
- No distinct color for sensor cones without a hit.
- Video is read directly over HTTP, not tunneled over SSH; add a tunnel only if a network turns out to block it.
- The 32-bit robot image is being retired; the Robot API (Picamera2, OpenCV, LTR390) is 64-bit only.

## Not yet verified on real hardware

- Feather: serial port discovery on Windows and Mac, the real board's responses, REPL arrows and Tab completion.
- Listening: a real microphone on Windows and Mac, and the macOS microphone permission prompt.
- runner_io on CircuitPython was tested under MicroPython (WebAssembly build), not CircuitPython itself.
- The Robot API examples and the video panel were tested against stand-in hardware modules and a local MJPEG
  server, not a robot: the LTR390, the VL53L1X range status, `drive_to()` arrival, and video over the classroom
  network.
