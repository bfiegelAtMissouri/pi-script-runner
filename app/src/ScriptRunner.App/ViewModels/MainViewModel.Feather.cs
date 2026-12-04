using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScriptRunner.Core;

namespace ScriptRunner.App.ViewModels;

/// <summary>
/// The Feather connection (a CircuitPython board plugged in by USB) and the console: typing in the output sends
/// each key to the program, or to the Feather's >>> prompt.
/// </summary>
public sealed partial class MainViewModel
{
    private const string FeatherMode = "feather";

    /// <summary>The Feather's serial port and time limit the open connection uses, to know when to reconnect.</summary>
    private (string Port, int MaxSeconds)? featherSettings;

    /// <summary>True where the app can connect to a Feather by USB (Windows, Mac, Linux).</summary>
    public bool CanUseFeather => platform.Feather is not null;

    /// <summary>Runs go to a Feather plugged into this computer instead of a Raspberry Pi over the network.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPiMode), nameof(CanRun), nameof(CanStop), nameof(CanType), nameof(ConsoleHint),
        nameof(ConnectionIndex))]
    public partial bool IsFeatherMode { get; set; }

    public bool IsPiMode => !IsFeatherMode;

    /// <summary>The Feather's serial port (Settings), or "" to find it.</summary>
    [ObservableProperty]
    public partial string FeatherPort { get; set; } = "";

    /// <summary>What the app knows about the Feather, shown where the Pi's address is in Pi mode.</summary>
    [ObservableProperty]
    public partial string FeatherStatus { get; set; } = "Feather: not connected";

    /// <summary>Typing in the output (a console) instead of an input box (Android).</summary>
    public bool HasConsole => platform.HasKeyboard;

    public bool HasInputBox => !platform.HasKeyboard;

    /// <summary>Stop works during a run, and on the Feather also stops a program it started by itself.</summary>
    public bool CanStop => IsRunning || IsFeatherMode && IsConnected;

    /// <summary>
    /// Keys typed in the console go somewhere: a running script, or the Feather's >>> prompt. Not while a Feather
    /// script listens: typed keys and heard phrases share its USB connection, so the listening panel is used instead
    /// until the script calls listen.stop().
    /// </summary>
    public bool CanType => (IsRunning || IsFeatherMode && IsConnected) && !IsTypingPausedForListening;

    /// <summary>True while a Feather script listens: typing in the console is off.</summary>
    public bool IsTypingPausedForListening => IsFeatherMode && IsListenPanelOpen;

    public string ConsoleHint => IsTypingPausedForListening
        ? "Typing in the output is off while the Feather listens (the script turns it back on with listen.stop()). Use the listening panel to send a phrase."
        : CanType
            ? "Click in the output and type: keys go to " + (IsRunning ? "the program." : "the Feather (a key gets its >>> prompt).")
            : IsFeatherMode ? "Connect or Run, then click in the output to type to the Feather." : "";

    partial void OnIsFeatherModeChanged(bool value)
    {
        settings.Set("connection", value ? FeatherMode : "pi");
        Handle(parser.Flush());
        parser = NewParser();
        ShowOutput();
        if (connection is not null && !IsRunning)
        {
            _ = CloseConnectionAsync();
        }
    }

    partial void OnFeatherPortChanged(string value) => settings.Set("featherPort", value.Trim());

    partial void OnIsConnectedChanged(bool value) => OnConsoleChanged();

    partial void OnIsRunningChanged(bool value) => OnConsoleChanged();

    partial void OnIsListenPanelOpenChanged(bool value) => OnConsoleChanged();

    private void OnConsoleChanged()
    {
        OnPropertyChanged(nameof(CanStop));
        OnPropertyChanged(nameof(CanType));
        OnPropertyChanged(nameof(IsTypingPausedForListening));
        OnPropertyChanged(nameof(ConsoleHint));
    }

    private void LoadFeatherSettings()
    {
        IsFeatherMode = CanUseFeather && FeatherMode == settings.Get("connection", "pi");
        FeatherPort = settings.Get("featherPort", "");
    }

    /// <summary>The time limit from the screen, or null (with ErrorText set).</summary>
    private int? ReadTimeLimit()
    {
        ErrorText = "";
        if (!int.TryParse(TimeLimitSeconds, out int maxSeconds) || maxSeconds is < 0 or > ConnectionSettings.LongestMaxSeconds)
        {
            ErrorText = $"The time limit must be a number of seconds from 0 (no limit) to {ConnectionSettings.LongestMaxSeconds}.";
            return null;
        }
        return maxSeconds;
    }

    /// <summary>The open Feather connection, or a new one (closing one to a Pi, or with other settings).</summary>
    private FeatherConnection UseFeatherConnection(int maxSeconds)
    {
        (string, int) wanted = (FeatherPort.Trim(), maxSeconds);
        if (connection is FeatherConnection open && wanted == featherSettings)
        {
            return open;
        }
        var created = new FeatherConnection(platform.Feather!, FeatherPort, maxSeconds);
        Adopt(created);
        featherSettings = wanted;
        return created;
    }

    /// <summary>Connects to the Feather without running anything, to see its output and type at its >>> prompt.</summary>
    [RelayCommand]
    private async Task ConnectFeatherAsync()
    {
        int? maxSeconds = ReadTimeLimit();
        if (maxSeconds is null || !CanUseFeather)
        {
            return;
        }
        if (connection is not null && connection is not FeatherConnection)
        {
            await CloseConnectionAsync();
        }
        FeatherConnection feather = UseFeatherConnection(maxSeconds.Value);
        try
        {
            StatusText = "Connecting to the Feather…";
            await feather.OpenAsync();
            StatusText = "Ready";
        }
        catch (RunnerException error)
        {
            StatusText = "Ready";
            ErrorText = error.Message;
            await CloseConnectionAsync();
        }
    }

    /// <summary>
    /// Keys typed in the console: printable text, Enter ("\r"), Backspace, Tab, arrows (escape sequences), Ctrl+C
    /// and Ctrl+D. Held while the laptop answers a remote_execute() call, so they are not read as its answer.
    /// </summary>
    public void SendKeys(string keys)
    {
        if ("\x03" == keys)
        {
            _ = StopAsync();                // Stop: Ctrl+C, then more if the program does not stop; works while listening too
            return;
        }
        if (0 == keys.Length || connection is null || !CanType)
        {
            return;
        }
        if (connection is not FeatherConnection)
        {
            keys = ForPiTerminal(keys);
            if (0 == keys.Length)
            {
                return;
            }
        }
        if (0 < pendingCalls)
        {
            heldKeys.Append(keys);
            return;
        }
        _ = SendKeysNowAsync(connection, keys);
    }

    private readonly System.Text.StringBuilder heldKeys = new();

    /// <summary>
    /// Pastes text as typed. At the Feather's >>> prompt, several lines are pasted in CircuitPython's paste mode
    /// (Ctrl+E, the text, Ctrl+D), so the prompt does not indent them a second time.
    /// </summary>
    public void Paste(string text)
    {
        string keys = text.Replace("\r\n", "\r", StringComparison.Ordinal).Replace('\n', '\r');
        if (IsFeatherMode && !IsRunning && keys.TrimEnd('\r').Contains('\r'))
        {
            keys = "\x05" + keys + "\x04";
        }
        SendKeys(keys);
    }

    /// <summary>The connection mode as a list position: 0 for a Raspberry Pi, 1 for a Feather.</summary>
    public int ConnectionIndex
    {
        get => IsFeatherMode ? 1 : 0;
        set => IsFeatherMode = 1 == value;
    }

    private async Task SendKeysNowAsync(IRunnerConnection target, string keys)
    {
        try
        {
            await target.SendKeysAsync(keys);
        }
        catch (RunnerException error)
        {
            ErrorText = error.Message;
        }
    }

    /// <summary>Sends keys held during a remote_execute() call, once it is answered.</summary>
    private void SendHeldKeys()
    {
        if (0 < heldKeys.Length && connection is not null)
        {
            string keys = heldKeys.ToString();
            heldKeys.Clear();
            _ = SendKeysNowAsync(connection, keys);
        }
    }

    /// <summary>
    /// The Pi's terminal edits a line itself (Backspace is DEL there) and has no history or completion, so arrows and
    /// Tab are left out rather than typed into the line as strange characters.
    /// </summary>
    private static string ForPiTerminal(string keys)
    {
        if (keys.StartsWith('\x1b') || "\t" == keys)
        {
            return "";
        }
        return keys.Replace('\b', '\x7f');
    }
}
