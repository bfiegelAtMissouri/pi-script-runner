using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace ScriptRunner.Core;

/// <summary>A CircuitPython board plugged into this computer: its CIRCUITPY drive and its serial port.</summary>
/// <param name="DrivePath">The CIRCUITPY drive's folder, for example E:\ or /Volumes/CIRCUITPY.</param>
/// <param name="PortName">The serial port, for example COM5 or /dev/cu.usbmodem1101.</param>
/// <param name="Description">The first line of the drive's boot_out.txt, for example "Adafruit CircuitPython 9.2.1 on
/// 2024-11-20; Adafruit Feather ESP32-S3 TFT with ESP32S3".</param>
public sealed record FeatherBoard(string DrivePath, string PortName, string Description);

/// <summary>An open serial connection to a board. Text arrives on a background thread.</summary>
public interface IBoardLink : IDisposable
{
    /// <summary>Text from the board, decoded as UTF-8, in arbitrary pieces.</summary>
    event Action<string>? Received;

    /// <summary>The connection closed by itself (the board was unplugged or reset); the message is for the user.</summary>
    event Action<string>? Lost;

    /// <summary>Sends text to the board. Throws <see cref="RunnerException"/> when it cannot.</summary>
    void Write(string text);
}

/// <summary>Finds a plugged-in board and opens its serial port (each operating system does this its own way).</summary>
public interface IFeatherFinder
{
    /// <summary>
    /// Finds the board. <paramref name="portName"/> names the serial port to use, or is null to find it. Throws
    /// <see cref="RunnerException"/> with a message for the user when there is no board, or more than one.
    /// </summary>
    FeatherBoard Find(string? portName);

    /// <summary>Opens the serial port. Throws <see cref="RunnerException"/> when it cannot.</summary>
    IBoardLink Open(string portName);
}

/// <summary>
/// Runs scripts on a CircuitPython board (an Adafruit Feather) plugged into this computer by USB. Run copies the files
/// to the CIRCUITPY drive and has CircuitPython run the chosen file next (supervisor.set_next_code_file), so code.py
/// is not changed. The serial connection stays open between runs: output the board prints at any time is shown, and
/// typed keys reach the program or the >>> prompt (the REPL).
/// </summary>
public sealed partial class FeatherConnection : IRunnerConnection
{
    /// <summary>Lines CircuitPython prints about itself, never shown.</summary>
    private static readonly string[] HiddenLines =
    {
        "Press any key to enter the REPL. Use CTRL-D to reload.",
        "Auto-reload is on. Simply save files over USB to run them or enter REPL to disable.",
        "Auto-reload is off.",
    };

    /// <summary>The line that ends a program.</summary>
    private const string DoneLine = "Code done running.";

    /// <summary>CircuitPython is restarting (a file on the drive changed, or a reload).</summary>
    private const string RestartLine = "soft reboot";

    /// <summary>Longest wait for the >>> prompt, for the program to start, and between stop steps.</summary>
    private static readonly TimeSpan PromptTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(15);

    private enum State
    {
        Closed,

        /// <summary>Connected, no run: everything the board prints is shown.</summary>
        Idle,

        /// <summary>Getting to the >>> prompt and copying files: nothing is shown.</summary>
        Preparing,

        /// <summary>Restarting into the script: nothing is shown until its "... output:" line.</summary>
        Starting,

        Running,
    }

    private readonly IFeatherFinder finder;
    private readonly string? portName;
    private readonly int maxSeconds;
    private readonly object gate = new();
    private readonly StringBuilder tail = new();          // the latest text, for finding the >>> prompt
    private readonly StringBuilder line = new();          // the line being received
    private readonly OscFilter osc = new();
    private IBoardLink? link;
    private FeatherBoard? board;
    private State state = State.Closed;
    private int lineShown;                                // how much of line has been passed on
    private DateTime lastReceived = DateTime.MinValue;
    private bool stopRequested;
    private bool sawTraceback;
    private int run;                                      // counts runs, so a late timer cannot stop a newer run
    private CancellationTokenSource? runTimer;

    /// <param name="portName">The serial port to use, or null to find it.</param>
    /// <param name="maxSeconds">Seconds before a run is stopped; 0 means no limit.</param>
    public FeatherConnection(IFeatherFinder finder, string? portName, int maxSeconds)
    {
        this.finder = finder;
        this.portName = string.IsNullOrWhiteSpace(portName) ? null : portName.Trim();
        this.maxSeconds = maxSeconds;
    }

    public event Action<RunnerEvent>? EventReceived;

    public bool IsRunning
    {
        get
        {
            lock (gate)
            {
                return State.Starting == state || State.Running == state || State.Preparing == state;
            }
        }
    }

    /// <summary>The board, once connected.</summary>
    public FeatherBoard? Board => board;

    /// <summary>Finds the board and opens its serial port, if not already open. Output is shown from then on.</summary>
    public Task OpenAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        lock (gate)
        {
            if (State.Closed != state)
            {
                return;
            }
        }
        FeatherBoard found = finder.Find(portName);
        IBoardLink opened = finder.Open(found.PortName);
        opened.Received += text => OnReceived(opened, text);
        opened.Lost += message => OnLost(opened, message);
        lock (gate)
        {
            link = opened;
            board = found;
            state = State.Idle;
            line.Clear();
            lineShown = 0;
            tail.Clear();
            Raise(new NoticeEvent($"Connected to {found.Description}. Files go to {found.DrivePath}; " +
                                  $"output comes from {found.PortName}. Click in the output to type to the board."));
        }
    }, cancellationToken);

    public async Task StartAsync(IReadOnlyList<RunFile> files, string mainFile, IReadOnlyList<string>? arguments = null,
        CancellationToken cancellationToken = default)
    {
        string main = SafeName(mainFile);
        await OpenAsync(cancellationToken).ConfigureAwait(false);
        FeatherBoard target = board!;
        CheckVersion(target);
        int thisRun;
        lock (gate)
        {
            if (State.Idle != state)
            {
                throw new RunnerException("A script is already running. Stop it first.");
            }
            state = State.Preparing;
            stopRequested = false;
            sawTraceback = false;
            thisRun = ++run;
        }
        try
        {
            if (arguments is { Count: > 0 })
            {
                Raise(new NoticeEvent("Arguments are not passed to scripts on the Feather (CircuitPython has no sys.argv); they were left out."));
            }
            await ReachPromptAsync(cancellationToken).ConfigureAwait(false);
            await Task.Run(() => CopyFiles(target, files), cancellationToken).ConfigureAwait(false);
            lock (gate)
            {
                state = State.Starting;
                line.Clear();
                lineShown = 0;
            }
            Write("import supervisor;supervisor.set_next_code_file(" + PythonString(main) + ");supervisor.reload()\r");
        }
        catch
        {
            lock (gate)
            {
                if (State.Preparing == state || State.Starting == state)
                {
                    state = State.Idle;
                }
            }
            throw;
        }
        _ = WatchStartAsync(thisRun, main);
    }

    /// <summary>Gives up on a run whose script never started, so the app is not stuck in "Running".</summary>
    private async Task WatchStartAsync(int thisRun, string main)
    {
        await Task.Delay(StartTimeout).ConfigureAwait(false);
        lock (gate)
        {
            if (thisRun == run && State.Starting == state)
            {
                state = State.Idle;
                Raise(new ExitedEvent(null, false, $"The Feather did not start {main}. Press its reset button and run again."));
            }
        }
    }

    /// <summary>Stops whatever the board runs (Ctrl+C) and waits for the >>> prompt.</summary>
    private async Task ReachPromptAsync(CancellationToken cancellationToken)
    {
        // Ctrl+C stops a program; Ctrl+B leaves the raw REPL that some editors use; Enter gets a fresh prompt
        // (at "Press any key to enter the REPL", Ctrl+B is that key).
        foreach (string[] keys in new[] { new[] { "\x03", "\x03", "\x02", "\r" }, new[] { "\x03", "\x03", "\r" } })
        {
            lock (gate)
            {
                tail.Clear();
            }
            foreach (string key in keys)
            {
                Write(key);
                await Task.Delay(150, cancellationToken).ConfigureAwait(false);
            }
            DateTime giveUp = DateTime.UtcNow + PromptTimeout;
            while (DateTime.UtcNow < giveUp)
            {
                lock (gate)
                {
                    // The prompt, with nothing after it for a moment (a stopping program may print more first).
                    if (tail.ToString().EndsWith(">>> ", StringComparison.Ordinal) &&
                        TimeSpan.FromMilliseconds(250) < DateTime.UtcNow - lastReceived)
                    {
                        return;
                    }
                    if (State.Closed == state)
                    {
                        throw new RunnerException("The Feather's USB connection closed. Plug it in and run again.");
                    }
                }
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }
        }
        throw new RunnerException("The Feather did not stop its program for Ctrl+C. Press its reset button and run again.");
    }

    /// <summary>Copies runner_io.py and the files to the drive, skipping files that are already the same there.</summary>
    private static void CopyFiles(FeatherBoard target, IReadOnlyList<RunFile> files)
    {
        var all = new List<RunFile> { new("runner_io.py", ReadResource("runner_io.py")) };
        all.AddRange(files.Where(file => "runner_io.py" != file.Name));
        foreach (RunFile file in all)
        {
            string path = DrivePath(target, file.Name);
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length == file.Data.Length &&
                    File.ReadAllBytes(path).AsSpan().SequenceEqual(file.Data))
                {
                    continue;                           // fewer writes: faster, and easier on the board's flash
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096,
                                                  FileOptions.WriteThrough);
                stream.Write(file.Data);
                stream.Flush(true);                     // on the board before it restarts
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new RunnerException($"Could not copy {file.Name} to the Feather's CIRCUITPY drive ({error.Message}). " +
                                          "If the drive is full, remove files you no longer need from it.", error);
            }
        }
    }

    /// <summary>CircuitPython 7 added supervisor.set_next_code_file, which Run uses.</summary>
    private static void CheckVersion(FeatherBoard target)
    {
        Match version = VersionPattern().Match(target.Description);
        if (version.Success && int.Parse(version.Groups[1].Value, CultureInfo.InvariantCulture) < 7)
        {
            throw new RunnerException($"The Feather has CircuitPython {version.Groups[1].Value}; the app needs version 7 or newer. " +
                                      "Install the latest CircuitPython from circuitpython.org.");
        }
    }

    [GeneratedRegex(@"CircuitPython (\d+)\.")]
    private static partial Regex VersionPattern();

    public Task SendInputAsync(string line, CancellationToken cancellationToken = default)
    {
        Write(line + "\r");                     // CircuitPython ends a line at Enter (\r) and echoes what it reads
        return Task.CompletedTask;
    }

    /// <summary>Sends keys as typed, to the program or to the >>> prompt.</summary>
    public Task SendKeysAsync(string keys, CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            if (State.Preparing == state || State.Starting == state)
            {
                return Task.CompletedTask;      // the app is talking to the board itself
            }
        }
        Write(keys);
        return Task.CompletedTask;
    }

    public Task SendReplyAsync(string replyJson, CancellationToken cancellationToken = default)
    {
        Write(Protocol.Tag + "reply " + replyJson + "\r");
        return Task.CompletedTask;
    }

    public Task SendHeardAsync(string phrase, CancellationToken cancellationToken = default)
    {
        Write(Protocol.Tag + "heard " + phrase.Replace('\r', ' ').Replace('\n', ' ') + "\r");
        return Task.CompletedTask;
    }

    /// <summary>
    /// Ctrl+C. During a run, again if the program has not stopped, then the run is given up on (the board may need
    /// its reset button). With no run, Ctrl+C stops a program the board started by itself.
    /// </summary>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        int thisRun;
        lock (gate)
        {
            if (State.Closed == state)
            {
                throw new RunnerException("The Feather is not connected.");
            }
            if (State.Idle == state)
            {
                thisRun = -1;
            }
            else
            {
                stopRequested = true;
                thisRun = run;
            }
        }
        Write("\x03");
        if (thisRun < 0)
        {
            return;
        }
        for (int attempt = 0; attempt < 2; ++attempt)
        {
            await Task.Delay(Protocol.StopGrace, cancellationToken).ConfigureAwait(false);
            lock (gate)
            {
                if (thisRun != run || State.Running != state && State.Starting != state)
                {
                    return;
                }
                if (1 == attempt)
                {
                    state = State.Idle;
                    runTimer?.Cancel();
                    Raise(new ExitedEvent(null, true, "Stopped waiting: the program did not stop for Ctrl+C. Press the Feather's reset button."));
                    return;
                }
            }
            Write("\x03");
        }
    }

    public Task<byte[]> GetFileAsync(string name, long maxBytes = long.MaxValue, CancellationToken cancellationToken = default)
    {
        FeatherBoard target = board ?? throw new RunnerException("The Feather is not connected.");
        return Task.Run(() =>
        {
            string path = DrivePath(target, name);
            try
            {
                long size = new FileInfo(path).Length;
                if (maxBytes < size)
                {
                    throw FileSizes.TooLarge(name, size, maxBytes);
                }
                return File.ReadAllBytes(path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new RunnerException($"Could not read {name} from the Feather's CIRCUITPY drive: {error.Message}", error);
            }
        }, cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        IBoardLink? closing;
        bool wasRunning;
        lock (gate)
        {
            closing = link;
            link = null;
            wasRunning = State.Running == state || State.Starting == state;
            state = State.Closed;
            runTimer?.Cancel();
        }
        if (wasRunning)
        {
            TryWrite(closing, "\x03");          // the robot or wearable should not keep going unattended
        }
        closing?.Dispose();
        return ValueTask.CompletedTask;
    }

    // ---- receiving ----------------------------------------------------------------------------------------

    private void OnReceived(IBoardLink from, string text)
    {
        lock (gate)
        {
            if (!ReferenceEquals(from, link))
            {
                return;
            }
            text = osc.Filter(text);
            if (0 == text.Length)
            {
                return;
            }
            lastReceived = DateTime.UtcNow;
            tail.Append(text);
            if (400 < tail.Length)
            {
                tail.Remove(0, tail.Length - 200);
            }
            if (State.Preparing != state)
            {
                Take(text);
            }
        }
    }

    /// <summary>
    /// Passes text on as output, line by line, keeping back lines CircuitPython prints about itself and acting on the
    /// ones that start and end a run. A line is passed on as it arrives (a prompt has no newline yet) unless it may
    /// turn out to be one of those.
    /// </summary>
    private void Take(string text)
    {
        var shown = new StringBuilder();
        foreach (char c in text)
        {
            line.Append(c);
            if ('\n' != c)
            {
                continue;
            }
            string complete = Clean(line.ToString()).Trim();
            bool hidden = State.Starting == state || HiddenLines.Contains(complete);
            if (State.Starting == state && complete.EndsWith(" output:", StringComparison.Ordinal))
            {
                state = State.Running;
                blankLines = 0;
                Raise(new StartedEvent(complete[..^" output:".Length]));
                StartTimeLimit(run);
            }
            else if (State.Running == state && (DoneLine == complete || RestartLine == complete))
            {
                Flush(shown);
                FinishRun(DoneLine == complete ? null : "The Feather restarted (a file on its drive changed, or it was reset).");
                blankLines = -1;                        // CircuitPython's blank lines around its messages: dropped
                hidden = true;
            }
            else if (State.Running == state && complete.StartsWith("Traceback (most recent call last)", StringComparison.Ordinal))
            {
                sawTraceback = true;
            }
            if (!hidden && 0 == complete.Length && 0 == lineShown)
            {
                // Kept until the next line shows whether the program printed it or CircuitPython did.
                if (0 <= blankLines)
                {
                    ++blankLines;
                }
                hidden = true;
            }
            if (!hidden)
            {
                ShowBlankLines(shown);
                shown.Append(line.ToString(lineShown, line.Length - lineShown));
            }
            line.Clear();
            lineShown = 0;
        }
        // The unfinished line: shown now, unless it may become a line that is kept back.
        string partial = Clean(line.ToString());
        if (State.Starting != state && lineShown < line.Length && 0 < partial.Length && !MayBecomeKeptBack(partial))
        {
            ShowBlankLines(shown);
            shown.Append(line.ToString(lineShown, line.Length - lineShown));
            lineShown = line.Length;
        }
        Flush(shown);
    }

    /// <summary>Blank lines kept back, or -1 to drop them (after a run, until something else is shown).</summary>
    private int blankLines;

    private void ShowBlankLines(StringBuilder shown)
    {
        for (; 0 < blankLines; --blankLines)
        {
            shown.Append("\r\n");
        }
        blankLines = 0;
    }

    private bool MayBecomeKeptBack(string partial)
    {
        if (0 == partial.Length)
        {
            return false;
        }
        IEnumerable<string> lines = State.Running == state ? HiddenLines.Append(DoneLine).Append(RestartLine) : HiddenLines;
        return lines.Any(kept => kept.StartsWith(partial, StringComparison.Ordinal));
    }

    private void Flush(StringBuilder shown)
    {
        if (0 < shown.Length)
        {
            Raise(new OutputEvent(shown.ToString()));
            shown.Clear();
        }
    }

    private void FinishRun(string? message)
    {
        state = State.Idle;
        runTimer?.Cancel();
        string ending = message ?? (stopRequested ? "Stopped" : sawTraceback ? "Finished with an error" : "Finished");
        Raise(new ExitedEvent(stopRequested || message is not null ? null : sawTraceback ? 1 : 0, stopRequested, ending));
    }

    private void OnLost(IBoardLink from, string message)
    {
        lock (gate)
        {
            if (!ReferenceEquals(from, link))
            {
                return;
            }
            link = null;
            board = null;
            bool wasRunning = State.Idle != state && State.Closed != state;
            state = State.Closed;
            runTimer?.Cancel();
            string text = "The Feather's USB connection closed (" + message + "). It reconnects at the next Run or Connect.";
            Raise(wasRunning ? new ExitedEvent(null, false, text) : new NoticeEvent(text));
        }
        from.Dispose();
    }

    private void StartTimeLimit(int thisRun)
    {
        runTimer?.Cancel();
        if (0 == maxSeconds)
        {
            return;
        }
        var timer = new CancellationTokenSource();
        runTimer = timer;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(maxSeconds), timer.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            lock (gate)
            {
                if (thisRun != run || State.Running != state)
                {
                    return;
                }
                Raise(new NoticeEvent($"Time limit of {maxSeconds} s reached; stopping the script."));
            }
            try
            {
                await StopAsync().ConfigureAwait(false);
            }
            catch (RunnerException)
            {
                // disconnected meanwhile
            }
        });
    }

    // ---- helpers ------------------------------------------------------------------------------------------

    private void Write(string text)
    {
        IBoardLink current;
        lock (gate)
        {
            current = link ?? throw new RunnerException("The Feather is not connected.");
        }
        current.Write(text);
    }

    private static void TryWrite(IBoardLink? target, string text)
    {
        try
        {
            target?.Write(text);
        }
        catch (RunnerException)
        {
            // closing anyway
        }
    }

    private void Raise(RunnerEvent runnerEvent) => EventReceived?.Invoke(runnerEvent);

    /// <summary>A line without its terminal controls (carriage returns and escape sequences).</summary>
    internal static string Clean(string text) => TerminalText.Render(text.TrimEnd('\n').TrimEnd('\r'));

    /// <summary>A path on the drive for a file name the script uses ("beep.wav", "/sounds/beep.wav").</summary>
    internal static string DrivePath(FeatherBoard target, string name)
    {
        string relative = name.Replace('\\', '/').TrimStart('/');
        string root = Path.GetFullPath(target.DrivePath);
        string path = Path.GetFullPath(Path.Combine(root, relative));
        string rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (0 == relative.Length || !path.StartsWith(rootWithSeparator, StringComparison.Ordinal))
        {
            throw new RunnerException($"\"{name}\" is not a file on the Feather's drive.");
        }
        return path;
    }

    private static string SafeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Contains('/') || name.Contains('\\') || name.Any(char.IsControl))
        {
            throw new RunnerException($"\"{name}\" cannot be run on the Feather: use a plain file name.");
        }
        return name;
    }

    /// <summary>A Python string literal.</summary>
    internal static string PythonString(string text) =>
        "'" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal) + "'";

    private static byte[] ReadResource(string name)
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("Missing embedded resource " + name);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>
    /// Removes operating system commands (ESC ] ... BEL or ESC \), which CircuitPython uses to put its status in the
    /// terminal's title. A command split across pieces of text is removed too.
    /// </summary>
    private sealed class OscFilter
    {
        private bool inside;
        private bool escape;                     // an ESC was the last character (inside, or pending before ']')

        public string Filter(string text)
        {
            var kept = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (inside)
                {
                    if ('\a' == c || escape && '\\' == c)
                    {
                        inside = false;
                    }
                    escape = '\x1b' == c;
                    continue;
                }
                if (escape)
                {
                    escape = false;
                    if (']' == c)
                    {
                        inside = true;
                        continue;
                    }
                    kept.Append('\x1b');
                }
                if ('\x1b' == c)
                {
                    escape = true;
                    continue;
                }
                kept.Append(c);
            }
            return kept.ToString();
        }
    }
}
