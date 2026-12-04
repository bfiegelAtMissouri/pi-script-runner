namespace ScriptRunner.Core;

/// <summary>Where to connect, over SSH (nothing needs to be installed on the Pi). The password is held only in memory.</summary>
public sealed record ConnectionSettings(
    string Host,
    int Port,
    string User,
    string Secret,
    int MaxSeconds = ConnectionSettings.DefaultMaxSeconds)
{
    public const int DefaultSshPort = 22;
    public const int DefaultMaxSeconds = 300;

    /// <summary>Longest time limit that can be set; 0 means no limit.</summary>
    public const int LongestMaxSeconds = 24 * 60 * 60;
    public const string DefaultUser = "pi";

    /// <summary>Never include the secret when settings are printed or logged.</summary>
    public override string ToString() => $"SSH {User}@{Host}:{Port}";
}

/// <summary>A file to upload with the script: the script itself, or a sound or image it uses.</summary>
public sealed record RunFile(string Name, byte[] Data);

/// <summary>Something that happened during a run, in the order it happened.</summary>
public abstract record RunnerEvent;

/// <summary>Output from the script (standard output and standard error); not split on line boundaries.</summary>
public sealed record OutputEvent(string Text) : RunnerEvent;

/// <summary>A line of input the user sent, as it should appear in the output.</summary>
public sealed record EchoEvent(string Text) : RunnerEvent;

/// <summary>A message from Script Runner itself (time limit, stopping, connection problems).</summary>
public sealed record NoticeEvent(string Text) : RunnerEvent;

/// <summary>The script started.</summary>
public sealed record StartedEvent(string FileName) : RunnerEvent;

/// <summary>The script ended. <paramref name="Code"/> is null when no exit code is known.</summary>
public sealed record ExitedEvent(int? Code, bool Stopped, string? Message = null) : RunnerEvent;

/// <summary>A connection to one Raspberry Pi that runs one script at a time.</summary>
public interface IRunnerConnection : IAsyncDisposable
{
    /// <summary>Raised for every run event, on a background thread.</summary>
    event Action<RunnerEvent>? EventReceived;

    /// <summary>True from a successful <see cref="StartAsync"/> until the <see cref="ExitedEvent"/>.</summary>
    bool IsRunning { get; }

    /// <summary>Uploads the files and starts <paramref name="mainFile"/> with <paramref name="arguments"/> (its
    /// sys.argv[1:]). Throws <see cref="RunnerException"/> with a message for the user when the run cannot start.</summary>
    Task StartAsync(IReadOnlyList<RunFile> files, string mainFile, IReadOnlyList<string>? arguments = null,
        CancellationToken cancellationToken = default);

    /// <summary>Sends one line to the script's input() (a newline is added).</summary>
    Task SendInputAsync(string line, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends keys as they are typed in the console (Enter is "\r"), without adding a newline. The terminal or board
    /// echoes what it reads.
    /// </summary>
    Task SendKeysAsync(string keys, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends a remote_execute() reply (one line of JSON) to the script, without showing it as typed input. A reply
    /// too long for one terminal line is sent as a file next to the script.
    /// </summary>
    Task SendReplyAsync(string replyJson, CancellationToken cancellationToken = default);

    /// <summary>Delivers a phrase heard by the app's listening to the script's listen.heard().</summary>
    Task SendHeardAsync(string phrase, CancellationToken cancellationToken = default);

    /// <summary>Delivers Ctrl+C to the script, then terminates it if it does not stop.</summary>
    Task StopAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Downloads a file for play() and show(): a name in the run's folder, or an absolute path in /tmp. Throws
    /// <see cref="RunnerException"/> without downloading it if the file is larger than <paramref name="maxBytes"/>.
    /// </summary>
    Task<byte[]> GetFileAsync(string name, long maxBytes = long.MaxValue, CancellationToken cancellationToken = default);
}

/// <summary>Messages shared by the connections.</summary>
public static class FileSizes
{
    /// <summary>For example "2.4 MB" or "830 KB".</summary>
    public static string Describe(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} bytes",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / (1024.0 * 1024.0):0.#} MB",
    };

    public static RunnerException TooLarge(string name, long size, long maxBytes) =>
        new($"{name} is {Describe(size)}, larger than the {Describe(maxBytes)} limit in Settings.");
}

/// <summary>A problem to show the user, with a message written for them.</summary>
public sealed class RunnerException : Exception
{
    public RunnerException(string message) : base(message) { }

    public RunnerException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>Values shared with the Pi side (runner/runner_io.py, which the app uploads with each run).</summary>
public static class Protocol
{
    /// <summary>Lines starting with this are runner_io messages (say, play, show, call, reply).</summary>
    public const string Tag = "@@runner ";

    /// <summary>Held while a script from the app runs, so only one runs on a Pi at a time (two students' apps may
    /// be connected to the same robot).</summary>
    public const string LockFile = "/tmp/pi-script-runner.lock";

    /// <summary>The environment variable naming the folder heard phrases are written to (runner_io's listen).</summary>
    public const string HeardFolderVariable = "RUNNER_IO_HEARD_DIR";

    /// <summary>That folder's name, inside the run's folder.</summary>
    public const string HeardFolder = ".runner_heard";

    /// <summary>Exit code from flock when another script already holds the lock.</summary>
    public const int LockBusyExitCode = 75;

    /// <summary>Seconds to wait after Ctrl+C, and again after terminating, before the next step.</summary>
    public static readonly TimeSpan StopGrace = TimeSpan.FromSeconds(3);
}
