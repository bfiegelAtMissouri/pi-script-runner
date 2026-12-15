using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScriptRunner.App.Services;
using ScriptRunner.Core;

namespace ScriptRunner.App.ViewModels;

/// <summary>
/// runner_io's listen: the app listens through the computer's microphone while the script runs and sends each
/// phrase it hears to the script's listen.heard(). A listening panel shows what is listened for and what was heard,
/// and a phrase can also be clicked or typed there, as if it had been heard (for testing, or without a microphone).
/// Listening ends with listen.stop() or when the run ends.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Phrases shown in the panel's list of what was heard.</summary>
    private const int HeardShown = 8;

    /// <summary>Sounds from play() being played now; listening pauses while any are.</summary>
    private int soundsPlaying;

    /// <summary>Changes with every start and stop, so phrases from an earlier listening are dropped.</summary>
    private int listening;

    /// <summary>Matches typed phrases to the script's phrases (null: any words are accepted).</summary>
    private PhrasePlan? typedPlan;

    /// <summary>True while the microphone is on for the script.</summary>
    [ObservableProperty]
    public partial bool IsListening { get; set; }

    /// <summary>True while the script listens: the listening panel is open, with or without a microphone.</summary>
    [ObservableProperty]
    public partial bool IsListenPanelOpen { get; set; }

    /// <summary>What is being listened for.</summary>
    [ObservableProperty]
    public partial string ListeningText { get; set; } = "";

    /// <summary>Whether the microphone is on, or why not.</summary>
    [ObservableProperty]
    public partial string MicrophoneText { get; set; } = "";

    /// <summary>What to do about a microphone that sends only silence or nothing, or "".</summary>
    [ObservableProperty]
    public partial string MicrophoneAdvice { get; set; } = "";

    /// <summary>How loud the microphone is now, from 0 to 1.</summary>
    [ObservableProperty]
    public partial double MicrophoneLevel { get; set; }

    /// <summary>What the speech recognizer last heard, whether or not it was one of the phrases.</summary>
    [ObservableProperty]
    public partial string RecognizerText { get; set; } = "";

    /// <summary>The microphone warning now shown (so the output gets each warning once), or null.</summary>
    private string? shownWarning;

    /// <summary>The script's phrases, as buttons that send a phrase as if heard; empty when any words are heard.</summary>
    public ObservableCollection<string> ListenPhrases { get; } = new();

    /// <summary>The latest phrases sent to the script, newest first, each marked 🎤 (heard) or ⌨ (entered).</summary>
    public ObservableCollection<string> HeardPhrases { get; } = new();

    /// <summary>A phrase typed in the panel, sent with Enter.</summary>
    [ObservableProperty]
    public partial string ListenEntryText { get; set; } = "";

    /// <summary>Why the last typed phrase was not sent, or "".</summary>
    [ObservableProperty]
    public partial string ListenEntryError { get; set; } = "";

    /// <summary>False while the app speaks or plays a sound, so the app does not hear itself.</summary>
    private bool AppIsQuiet() => !platform.Speech.IsSpeaking && 0 == Volatile.Read(ref soundsPlaying);

    private void StartListening(IReadOnlyList<string>? phrases)
    {
        StopListening();
        IRunnerConnection? target = connection;
        if (target is null)
        {
            return;
        }
        int current = Interlocked.Increment(ref listening);
        ListeningText = phrases is null ? "Listening for any words" : "Listening for: " + string.Join(", ", phrases);
        Append("[" + ListeningText + "]\n");
        ListenPhrases.Clear();
        foreach (string phrase in phrases ?? Array.Empty<string>())
        {
            ListenPhrases.Add(phrase);
        }
        HeardPhrases.Clear();
        ListenEntryText = "";
        ListenEntryError = "";
        typedPlan = phrases is null ? null : new PhrasePlan(phrases, _ => true);
        IsListenPanelOpen = true;
        if (platform.Listener is not { } listener)
        {
            MicrophoneText = "This device cannot listen. Click a phrase or type one below.";
            return;
        }
        IsListening = true;
        MicrophoneText = "Starting the microphone and the speech recognizer...";
        MicrophoneAdvice = "";
        MicrophoneLevel = 0;
        RecognizerText = "Heard: nothing yet";
        shownWarning = null;
        _ = Task.Run(async () =>
        {
            try
            {
                await listener.StartAsync(phrases,
                    heard: phrase => ui.Post(() => Deliver(target, current, phrase, typed: false)),
                    notice: text => ui.Post(() => { Append("[Listening: " + text + "]\n"); ShowOutput(); }),
                    isQuiet: AppIsQuiet,
                    status: status => ui.Post(() => ShowStatus(current, status)));
                if (current != Volatile.Read(ref listening))
                {
                    listener.Stop();                    // stopped while it was starting
                }
                else
                {
                    ui.Post(() =>
                    {
                        if (current == Volatile.Read(ref listening) && null == shownWarning)
                        {
                            MicrophoneText = MicrophoneOnText;
                        }
                    });
                }
            }
            catch (ListeningException error)
            {
                ui.Post(() =>
                {
                    if (current == Volatile.Read(ref listening))
                    {
                        IsListening = false;
                        MicrophoneText = "The microphone is off: " + error.Message + " Click a phrase or type one below.";
                    }
                    Append("[Could not listen: " + error.Message + "]\n");
                    ShowOutput();
                });
            }
        });
    }

    private const string MicrophoneOnText = "🎤 The microphone is on. Speech is recognized on this computer.";

    /// <summary>Shows what the listener is doing: the level, what it heard, and a warning with the fix.</summary>
    private void ShowStatus(int current, ListeningStatus status)
    {
        if (current != Volatile.Read(ref listening))
        {
            return;
        }
        MicrophoneLevel = status.Level;
        if (status.Heard is { } text)
        {
            RecognizerText = HeardDescription(text);
        }
        string? warning = !status.ReceivesAudio ? "⚠ No sound at all arrives from the microphone."
                        : status.Silent ? "⚠ The microphone sends only silence."
                        : null;
        MicrophoneText = warning ?? (status.Paused ? "🔇 Not listening while the app speaks or plays a sound." : MicrophoneOnText);
        if (warning == shownWarning)
        {
            return;
        }
        shownWarning = warning;
        if (warning is null)
        {
            MicrophoneAdvice = "";
            Append("[Listening: the microphone hears sound now]\n");
            return;
        }
        MicrophoneAdvice = SilenceAdvice(status.Microphone, nothingArrives: !status.ReceivesAudio);
        Append("[Listening: " + MicrophoneAdvice + "]\n");
        ShowOutput();
    }

    /// <summary>What the recognizer heard, for the panel; "[unk]" stands for words that are not one of the phrases.</summary>
    public static string HeardDescription(string recognized)
    {
        string[] words = recognized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.All(word => "[unk]" == word))
        {
            return "Heard: something that is not one of the phrases";
        }
        return "Heard: \"" + string.Join(" ", words.Select(word => "[unk]" == word ? "..." : word)) + "\"";
    }

    /// <summary>
    /// What to do when the microphone sends only silence: the operating system's privacy settings usually keep the
    /// app from it (the app then gets silence, not an error), or the microphone is muted or not the one in use.
    /// PortAudio reads the list of microphones once, so a change of microphone needs the app reopened.
    /// </summary>
    public static string SilenceAdvice(string microphone, bool nothingArrives = false)
    {
        string which = 0 == microphone.Trim().Length ? "The microphone" : $"The microphone \"{microphone.Trim()}\"";
        string fix;
        if (OperatingSystem.IsWindows())
        {
            fix = "In Settings > Privacy & security > Microphone, turn on Microphone access and Let desktop apps " +
                  "access your microphone. In Settings > System > Sound > Input, choose the microphone you speak into " +
                  "and turn its volume up, and check that it is not muted (some laptops have a microphone mute key). " +
                  "Then close and reopen Script Runner and run the script again.";
        }
        else if (OperatingSystem.IsMacOS())
        {
            fix = "In System Settings > Privacy & Security > Microphone, turn on Script Runner. In System Settings > " +
                  "Sound > Input, choose the microphone you speak into and turn its input volume up. Then quit and " +
                  "reopen Script Runner and run the script again.";
        }
        else
        {
            fix = "In the system's sound settings, choose the microphone you speak into, unmute it, and turn its input " +
                  "volume up. Then close and reopen Script Runner and run the script again.";
        }
        return which + (nothingArrives ? " sends no sound at all" : " sends only silence") + ", so nothing can be heard. " + fix +
               " Until then, click a phrase or type one below.";
    }

    /// <summary>A phrase button: sends that phrase as if it had been heard.</summary>
    [RelayCommand]
    private void SendPhrase(string phrase)
    {
        if (connection is { } target && IsListenPanelOpen)
        {
            Deliver(target, Volatile.Read(ref listening), phrase, typed: true);
        }
    }

    /// <summary>
    /// The panel's entry box: sends what was typed as if it had been heard. With phrases, it must match one of them
    /// (capitals and punctuation do not matter), as the recognizer only ever hears those.
    /// </summary>
    [RelayCommand]
    private void SendListenEntry()
    {
        string text = ListenEntryText.Trim();
        if (0 == text.Length || connection is not { } target || !IsListenPanelOpen)
        {
            return;
        }
        IReadOnlyList<string> phrases = typedPlan is null ? new[] { text } : typedPlan.Match(text);
        if (0 == phrases.Count)
        {
            ListenEntryError = $"\"{text}\" is not one of the phrases.";
            return;
        }
        ListenEntryError = "";
        ListenEntryText = "";
        foreach (string phrase in phrases)
        {
            Deliver(target, Volatile.Read(ref listening), phrase, typed: true);
        }
    }

    /// <summary>Shows the phrase and sends it to the script, if it is still listening in the same run.</summary>
    private void Deliver(IRunnerConnection target, int which, string phrase, bool typed)
    {
        if (which != Volatile.Read(ref listening) || !ReferenceEquals(target, connection) || !IsRunning)
        {
            return;
        }
        string shown = (typed ? "⌨ " : "🎤 ") + phrase;
        Append(shown + "\n");
        ShowOutput();
        HeardPhrases.Insert(0, shown);
        while (HeardShown < HeardPhrases.Count)
        {
            HeardPhrases.RemoveAt(HeardPhrases.Count - 1);
        }
        _ = SendHeardAsync(target, phrase);
    }

    private async Task SendHeardAsync(IRunnerConnection target, string phrase)
    {
        try
        {
            await target.SendHeardAsync(phrase);
        }
        catch (RunnerException error)
        {
            ui.Post(() => { Append("[" + error.Message + "]\n"); ShowOutput(); });
        }
    }

    private void StopListening()
    {
        Interlocked.Increment(ref listening);
        IsListenPanelOpen = false;
        typedPlan = null;
        if (IsListening)
        {
            IsListening = false;
            ListeningText = "";
            platform.Listener?.Stop();
        }
    }
}
