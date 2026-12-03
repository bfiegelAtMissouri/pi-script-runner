using CommunityToolkit.Mvvm.ComponentModel;
using ScriptRunner.App.Services;
using ScriptRunner.Core;

namespace ScriptRunner.App.ViewModels;

/// <summary>
/// runner_io's listen: the app listens through the computer's microphone while the script runs and sends each
/// phrase it hears to the script's listen.heard(). Listening ends with listen.stop() or when the run ends.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Sounds from play() being played now; listening pauses while any are.</summary>
    private int soundsPlaying;

    /// <summary>Changes with every start and stop, so phrases from an earlier listening are dropped.</summary>
    private int listening;

    /// <summary>True while the microphone is on for the script; the app shows it.</summary>
    [ObservableProperty]
    public partial bool IsListening { get; set; }

    /// <summary>What is being listened for, beside the listening sign.</summary>
    [ObservableProperty]
    public partial string ListeningText { get; set; } = "";

    /// <summary>False while the app speaks or plays a sound, so the app does not hear itself.</summary>
    private bool AppIsQuiet() => !platform.Speech.IsSpeaking && 0 == Volatile.Read(ref soundsPlaying);

    private void StartListening(IReadOnlyList<string>? phrases)
    {
        StopListening();
        if (platform.Listener is not { } listener)
        {
            Append("[The script asked to listen, but listening needs the app on a Windows, Mac, or Linux computer.]\n");
            return;
        }
        IRunnerConnection? target = connection;
        if (target is null)
        {
            return;
        }
        int current = Interlocked.Increment(ref listening);
        IsListening = true;
        ListeningText = phrases is null ? "Listening" : "Listening for: " + string.Join(", ", phrases);
        Append("[" + ListeningText + "]\n");
        _ = Task.Run(async () =>
        {
            try
            {
                await listener.StartAsync(phrases,
                    heard: phrase => ui.Post(() => Deliver(target, current, phrase)),
                    notice: text => ui.Post(() => { Append("[Listening: " + text + "]\n"); ShowOutput(); }),
                    isQuiet: AppIsQuiet);
                if (current != Volatile.Read(ref listening))
                {
                    listener.Stop();                    // stopped while it was starting
                }
            }
            catch (ListeningException error)
            {
                ui.Post(() =>
                {
                    if (current == Volatile.Read(ref listening))
                    {
                        IsListening = false;
                    }
                    Append("[Could not listen: " + error.Message + "]\n");
                    ShowOutput();
                });
            }
        });
    }

    /// <summary>Shows the phrase and sends it to the script, if it is still listening in the same run.</summary>
    private void Deliver(IRunnerConnection target, int which, string phrase)
    {
        if (which != Volatile.Read(ref listening) || !ReferenceEquals(target, connection) || !IsRunning)
        {
            return;
        }
        Append("🎤 " + phrase + "\n");
        ShowOutput();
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
        if (IsListening)
        {
            IsListening = false;
            ListeningText = "";
            platform.Listener?.Stop();
        }
    }
}
