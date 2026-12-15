using System.Collections.Concurrent;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using ScriptRunner.Core;

namespace ScriptRunner.App.Services;

/// <summary>
/// Listens for runner_io's listen.start() through the computer's microphone and recognizes speech on the computer.
/// </summary>
public interface ISpeechListener
{
    /// <summary>
    /// Starts listening, replacing any earlier listening. Each phrase heard goes to <paramref name="heard"/> as the
    /// script wrote it (any words when <paramref name="phrases"/> is null); messages for the user go to
    /// <paramref name="notice"/>. Both are called on a background thread. Audio is ignored while
    /// <paramref name="isQuiet"/> is false (the app is speaking or playing a sound), so the app does not hear itself.
    /// <paramref name="status"/> is called a few times a second with what the listener is doing (see
    /// <see cref="ListeningStatus"/>), so the user can see where listening fails.
    /// Throws <see cref="ListeningException"/> with a message for the user when listening cannot start.
    /// </summary>
    Task StartAsync(IReadOnlyList<string>? phrases, Action<string> heard, Action<string> notice, Func<bool> isQuiet,
                    Action<ListeningStatus>? status = null, CancellationToken cancellationToken = default);

    /// <summary>Stops listening (the microphone is released). Does nothing when not listening.</summary>
    void Stop();
}

/// <summary>
/// What the listener is doing, reported a few times a second.
/// </summary>
/// <param name="Microphone">The microphone's name ("" if unknown).</param>
/// <param name="ReceivesAudio">False when no audio at all has arrived from the microphone for
/// <see cref="SilenceWatch.Patience"/>.</param>
/// <param name="Silent">True when the microphone has sent only digital silence for <see cref="SilenceWatch.Patience"/>.</param>
/// <param name="Paused">True when audio is being skipped because the app is speaking or playing a sound.</param>
/// <param name="Level">The loudest sound since the last report, from 0 to 1.</param>
/// <param name="Heard">What the recognizer heard since the last report ("[unk]" for words that are not one of the
/// phrases), or null when it finished nothing.</param>
public sealed record ListeningStatus(string Microphone, bool ReceivesAudio, bool Silent, bool Paused, double Level, string? Heard);

/// <summary>The computer's microphone: 16-bit mono samples, delivered on a background thread.</summary>
public interface IMicrophone
{
    /// <summary>
    /// Starts recording and returns the sample rate. Throws <see cref="ListeningException"/> with a message for
    /// the user when there is no microphone or it cannot be opened.
    /// </summary>
    int Start(Action<short[]> audio);

    /// <summary>The name of the microphone the last <see cref="Start"/> opened, for messages.</summary>
    string Name { get; }

    void Stop();
}

/// <summary>
/// Notices a microphone that sends only silence. Windows and macOS give a program digital silence, without an
/// error, when their privacy settings keep it from the microphone; a muted microphone does the same. A working
/// microphone always picks up some noise, even in a quiet room.
/// </summary>
public sealed class SilenceWatch(int rate)
{
    /// <summary>Samples this close to zero count as silence (of 32767).</summary>
    public const int SilentPeak = 4;

    /// <summary>How long only silence must arrive before it is reported.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    private readonly long needed = (long)(Patience.TotalSeconds * rate);
    private long silentSamples;

    public bool IsSilent { get; private set; }

    /// <summary>Takes the next audio; returns true when <see cref="IsSilent"/> changed.</summary>
    public bool Add(short[] samples)
    {
        foreach (short sample in samples)
        {
            if (SilentPeak < Math.Abs((int)sample))
            {
                silentSamples = 0;
                bool changed = IsSilent;
                IsSilent = false;
                return changed;
            }
        }
        silentSamples += samples.Length;
        if (IsSilent || silentSamples < needed)
        {
            return false;
        }
        IsSilent = true;
        return true;
    }
}

/// <summary>Listening could not start; the message is for the user.</summary>
public sealed class ListeningException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The English speech model, downloaded once into the app's data folder (Vosk's small US English model, Apache 2.0
/// license, about 40 MB).
/// </summary>
public sealed class SpeechModelStore
{
    public const string ModelName = "vosk-model-small-en-us-0.15";
    public static readonly Uri DefaultSource = new("https://alphacephei.com/vosk/models/" + ModelName + ".zip");

    private readonly string folder;
    private readonly Uri source;
    private readonly HttpMessageHandler? handler;

    public SpeechModelStore(string settingsFolder, Uri? source = null, HttpMessageHandler? handler = null)
    {
        folder = Path.Combine(settingsFolder, "speech", ModelName);
        this.source = source ?? DefaultSource;
        this.handler = handler;
    }

    /// <summary>The model's folder, downloading it first if needed.</summary>
    public async Task<string> GetAsync(Action<string> notice, CancellationToken cancellationToken)
    {
        if (IsModel(folder))
        {
            return folder;
        }
        notice("Downloading the speech recognizer's English model (about 40 MB). This happens once.");
        string work = folder + ".download";
        if (Directory.Exists(work))
        {
            Directory.Delete(work, true);
        }
        Directory.CreateDirectory(work);
        try
        {
            string zip = Path.Combine(work, "model.zip");
            using (var client = null == handler ? new HttpClient() : new HttpClient(handler, false))
            {
                client.Timeout = TimeSpan.FromMinutes(10);
                using HttpResponseMessage response = await client.GetAsync(source, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();
                await using FileStream file = File.Create(zip);
                await response.Content.CopyToAsync(file, cancellationToken);
            }
            string unpacked = Path.Combine(work, "unpacked");
            ZipFile.ExtractToDirectory(zip, unpacked);
            string? model = new[] { unpacked }.Concat(Directory.GetDirectories(unpacked, "*", SearchOption.AllDirectories))
                .FirstOrDefault(IsModel);
            if (model is null)
            {
                throw new ListeningException("The downloaded speech model is not complete. Try again.");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
            Directory.Move(model, folder);
            notice("The speech model is ready.");
            return folder;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or TaskCanceledException)
        {
            throw new ListeningException("Could not download the speech model (" + error.Message + "). Check the internet connection and run again.", error);
        }
        finally
        {
            try
            {
                Directory.Delete(work, true);
            }
            catch (IOException)
            {
                // left for the next try, which removes it first
            }
        }
    }

    private static bool IsModel(string path) => File.Exists(Path.Combine(path, "conf", "model.conf")) &&
                                                Directory.Exists(Path.Combine(path, "am"));
}

/// <summary>
/// Listening with Vosk (offline speech recognition). With phrases, the recognizer chooses only among them and
/// everything else is heard as "[unk]" and ignored.
/// </summary>
public sealed class VoskListener : ISpeechListener
{
    /// <summary>After the app stops speaking or playing, audio is still ignored this long (echoes, a sound's tail).</summary>
    private static readonly TimeSpan QuietTail = TimeSpan.FromMilliseconds(400);

    private readonly IMicrophone microphone;
    private readonly SpeechModelStore models;
    private readonly object gate = new();
    private Vosk.Model? model;
    private Thread? worker;
    private BlockingCollection<Chunk>? audio;

    /// <summary>Audio as it arrived, and whether the app was quiet then (not speaking or playing a sound).</summary>
    private readonly record struct Chunk(short[] Samples, bool Quiet);

    public VoskListener(IMicrophone microphone, SpeechModelStore models)
    {
        this.microphone = microphone;
        this.models = models;
    }

    public async Task StartAsync(IReadOnlyList<string>? phrases, Action<string> heard, Action<string> notice, Func<bool> isQuiet,
                                 Action<ListeningStatus>? status = null, CancellationToken cancellationToken = default)
    {
        Stop();
        Vosk.Model loaded = await LoadModelAsync(notice, cancellationToken);
        var plan = new PhrasePlan(phrases, word => 0 <= loaded.FindWord(word), 0 <= loaded.FindWord("[unk]") ? "[unk]" : null);
        foreach (string problem in plan.Problems)
        {
            notice(problem);
        }
        if (!plan.CanListen)
        {
            throw new ListeningException("None of the phrases can be heard, so the app is not listening.");
        }
        var queue = new BlockingCollection<Chunk>(boundedCapacity: 400);
        int rate = microphone.Start(samples => queue.TryAdd(new Chunk(samples, isQuiet())));
        Vosk.VoskRecognizer recognizer;
        try
        {
            recognizer = null == plan.GrammarJson ? new Vosk.VoskRecognizer(loaded, rate)
                                                  : new Vosk.VoskRecognizer(loaded, rate, plan.GrammarJson);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            microphone.Stop();
            throw new ListeningException("The speech recognizer could not start: " + error.Message, error);
        }
        string microphoneName = microphone.Name;
        var thread = new Thread(() => Recognize(queue, recognizer, plan, heard, rate, microphoneName,
                                                status ?? (_ => { })))
        {
            IsBackground = true, Name = "Speech recognition",
        };
        lock (gate)
        {
            audio = queue;
            worker = thread;
        }
        thread.Start();
    }

    public void Stop()
    {
        Thread? stopping;
        lock (gate)
        {
            if (audio is null)
            {
                return;
            }
            microphone.Stop();
            audio.CompleteAdding();
            audio = null;
            stopping = worker;
            worker = null;
        }
        stopping?.Join(TimeSpan.FromSeconds(5));
    }

    /// <summary>How often <see cref="ListeningStatus"/> is reported.</summary>
    private static readonly TimeSpan StatusEvery = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Feeds audio to the recognizer until stopped, skipping audio that arrived while the app made sound and for
    /// <see cref="QuietTail"/> after (measured in audio, so a busy computer does not change it), and reports what
    /// it is doing.
    /// </summary>
    private static void Recognize(BlockingCollection<Chunk> queue, Vosk.VoskRecognizer recognizer, PhrasePlan plan,
                                  Action<string> heard, int rate, string microphone, Action<ListeningStatus> status)
    {
        using (recognizer)
        {
            var watch = new SilenceWatch(rate);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            TimeSpan lastAudio = TimeSpan.Zero;
            TimeSpan lastReport = TimeSpan.Zero;
            bool receivesAudio = true;
            bool paused = false;
            int loudest = 0;
            string? newlyHeard = null;
            long skip = 0;                              // samples still to skip after the app's sound
            long tail = (long)(QuietTail.TotalSeconds * rate);
            bool interrupted = false;
            while (!queue.IsCompleted)
            {
                bool changed = false;
                if (queue.TryTake(out Chunk chunk, StatusEvery))
                {
                    lastAudio = clock.Elapsed;
                    changed = watch.Add(chunk.Samples);
                    foreach (short sample in chunk.Samples)
                    {
                        loudest = Math.Max(loudest, Math.Abs((int)sample));
                    }
                    string? result = Hear(chunk, recognizer, ref skip, tail, ref interrupted, out bool skipped);
                    changed |= skipped != paused;
                    paused = skipped;
                    if (!string.IsNullOrEmpty(result))
                    {
                        newlyHeard = result;
                        foreach (string phrase in plan.Match(result))
                        {
                            heard(phrase);
                        }
                    }
                }
                TimeSpan now = clock.Elapsed;
                bool receivingNow = now - lastAudio < SilenceWatch.Patience;
                if (receivingNow != receivesAudio)
                {
                    receivesAudio = receivingNow;
                    changed = true;
                }
                if (changed || null != newlyHeard || StatusEvery <= now - lastReport)
                {
                    status(new ListeningStatus(microphone, receivesAudio, watch.IsSilent, paused,
                                               Math.Min(1.0, loudest / 32767.0), newlyHeard));
                    lastReport = now;
                    loudest = 0;
                    newlyHeard = null;
                }
            }
        }
    }

    /// <summary>
    /// Gives one chunk of audio to the recognizer, unless the app was making sound then or just before
    /// (<paramref name="skipped"/>). Returns the text of an utterance the recognizer finished, or null.
    /// </summary>
    private static string? Hear(Chunk chunk, Vosk.VoskRecognizer recognizer, ref long skip, long tail,
                                ref bool interrupted, out bool skipped)
    {
        skipped = true;
        if (!chunk.Quiet)
        {
            skip = tail;
            interrupted = true;
            return null;
        }
        if (0 < skip)
        {
            skip -= chunk.Samples.Length;
            return null;
        }
        skipped = false;
        if (interrupted)
        {
            recognizer.Reset();                         // forget a phrase cut off by the app's own sound
            interrupted = false;
        }
        return recognizer.AcceptWaveform(chunk.Samples, chunk.Samples.Length) ? TextOf(recognizer.Result()) : null;
    }

    /// <summary>The "text" of a Vosk result.</summary>
    public static string TextOf(string resultJson)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(resultJson);
            return document.RootElement.TryGetProperty("text", out JsonElement text) ? text.GetString() ?? "" : "";
        }
        catch (JsonException)
        {
            return "";
        }
    }

    private async Task<Vosk.Model> LoadModelAsync(Action<string> notice, CancellationToken cancellationToken)
    {
        if (model is not null)
        {
            return model;
        }
        string path = await models.GetAsync(notice, cancellationToken);
        VoskNative.Prepare();
        try
        {
            model = await Task.Run(() => new Vosk.Model(path), cancellationToken);
            return model;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            throw new ListeningException("The speech recognizer is not available on this computer (" + error.Message + ").", error);
        }
    }
}

/// <summary>
/// Finds Vosk's native library (libvosk) next to the app, where the desktop app's single file unpacks it. On
/// Windows, the libraries it depends on are loaded first from the same folder, so Windows need not search for them.
/// </summary>
public static class VoskNative
{
    private static int prepared;

    public static void Prepare()
    {
        if (0 != Interlocked.Exchange(ref prepared, 1))
        {
            return;
        }
        NativeLibrary.SetDllImportResolver(typeof(Vosk.Model).Assembly, Resolve);
        Vosk.Vosk.SetLogLevel(-1);                      // no Kaldi log lines on the console
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if ("libvosk" != name)
        {
            return IntPtr.Zero;
        }
        string folder = AppContext.BaseDirectory;
        string file = OperatingSystem.IsWindows() ? "libvosk.dll" : OperatingSystem.IsMacOS() ? "libvosk.dylib" : "libvosk.so";
        string path = Path.Combine(folder, file);
        if (!File.Exists(path))
        {
            return IntPtr.Zero;                         // the usual search
        }
        if (OperatingSystem.IsWindows())
        {
            foreach (string dependency in new[] { "libwinpthread-1.dll", "libgcc_s_seh-1.dll", "libstdc++-6.dll" })
            {
                string dependencyPath = Path.Combine(folder, dependency);
                if (File.Exists(dependencyPath))
                {
                    NativeLibrary.Load(dependencyPath);
                }
            }
        }
        return NativeLibrary.Load(path);
    }
}
