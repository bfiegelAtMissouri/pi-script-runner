using System.IO.Compression;
using System.Net;
using System.Text;
using Avalonia.Threading;
using ScriptRunner.App.Services;
using ScriptRunner.App.ViewModels;
using ScriptRunner.Core;
using Xunit;

namespace ScriptRunner.Tests;

/// <summary>
/// runner_io's listen: the messages, the phrases a recognizer can hear, the model download, recognition of recorded
/// speech (with a Vosk model named by SCRIPT_RUNNER_TEST_SPEECH_MODEL and 16 kHz recordings of phrases named by
/// SCRIPT_RUNNER_TEST_SPEECH_AUDIO; skipped without them), and heard phrases reaching a script over SSH.
/// </summary>
public sealed class ListeningTests
{
    [Fact]
    public void ReadsListenMessages()
    {
        IReadOnlyList<OutputItem> items = new OutputParser().Feed(
            "@@runner listen {\"phrases\": [\"stop\", \"go forward\"]}\n@@runner listen {\"phrases\": null}\n" +
            "@@runner listen-stop \n@@runner listen {\"phrases\": []}\n@@runner listen [1]\n");
        Assert.Equal(new[] { "stop", "go forward" }, Assert.IsType<ListenItem>(items[0]).Phrases);
        Assert.Null(Assert.IsType<ListenItem>(items[1]).Phrases);
        Assert.IsType<ListenStopItem>(items[2]);
        Assert.IsType<TextItem>(items[3]);                  // not valid: shown as it is
        Assert.IsType<TextItem>(items[4]);
    }

    private static readonly HashSet<string> Vocabulary = new() { "stop", "go", "forward", "turn", "left", "take", "a", "picture", "three" };

    [Fact]
    public void PlansThePhrasesTheRecognizerCanHear()
    {
        var plan = new PhrasePlan(new[] { "Stop!", "Go  Forward", "drive the RVR", "turn 3 times", "stop" },
                                  Vocabulary.Contains);
        Assert.Equal("[\"stop\",\"go forward\",\"[unk]\"]", plan.GrammarJson);
        Assert.Equal(2, plan.Problems.Count);
        Assert.Contains("\"drive the RVR\" cannot be heard", plan.Problems[0], StringComparison.Ordinal);
        Assert.Contains("\"drive\", \"the\", \"rvr\"", plan.Problems[0], StringComparison.Ordinal);
        Assert.Contains("write numbers as words", plan.Problems[1], StringComparison.Ordinal);
        Assert.True(plan.CanListen);

        // What was heard, as the script wrote it; one utterance may hold several phrases, and the rest is skipped.
        Assert.Equal(new[] { "Stop!" }, plan.Match("stop"));
        Assert.Equal(new[] { "Go  Forward", "Stop!" }, plan.Match("go forward [unk] stop"));
        Assert.Empty(plan.Match("[unk]"));
        Assert.Empty(plan.Match(""));

        Assert.False(new PhrasePlan(new[] { "drive the rvr" }, Vocabulary.Contains).CanListen);
        var anyWords = new PhrasePlan(null, Vocabulary.Contains);
        Assert.True(anyWords.CanListen);
        Assert.Null(anyWords.GrammarJson);
        Assert.Equal(new[] { "turn left please" }, anyWords.Match("Turn left, please"));
        Assert.Equal("[\"stop\"]", new PhrasePlan(new[] { "stop" }, Vocabulary.Contains, unknownWord: null).GrammarJson);
    }

    [Fact]
    public async Task DownloadsTheModelOnce()
    {
        string settings = Directory.CreateTempSubdirectory("script-runner-model").FullName;
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, true))
        {
            foreach (string name in new[] { "some-model/conf/model.conf", "some-model/am/final.mdl", "some-model/README" })
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(name);
            }
        }
        var server = new FixedResponse(zip.ToArray());
        var store = new SpeechModelStore(settings, new Uri("https://example.invalid/model.zip"), server);
        var notices = new List<string>();
        string path = await store.GetAsync(notices.Add, TestContext.Current.CancellationToken);
        Assert.Equal(Path.Combine(settings, "speech", SpeechModelStore.ModelName), path);
        Assert.Equal("some-model/am/final.mdl", File.ReadAllText(Path.Combine(path, "am", "final.mdl")));
        Assert.Contains(notices, notice => notice.Contains("about 40 MB", StringComparison.Ordinal));
        Assert.Equal(path, await store.GetAsync(notices.Add, TestContext.Current.CancellationToken));
        Assert.Equal(1, server.Requests);                   // kept: downloaded only once
        Assert.Single(Directory.GetDirectories(Path.Combine(settings, "speech")));   // no download folder left

        var broken = new SpeechModelStore(Directory.CreateTempSubdirectory("script-runner-model").FullName,
                                          new Uri("https://example.invalid/model.zip"), new FixedResponse(Array.Empty<byte>(), HttpStatusCode.NotFound));
        var error = await Assert.ThrowsAsync<ListeningException>(() => broken.GetAsync(_ => { }, TestContext.Current.CancellationToken));
        Assert.Contains("Could not download the speech model", error.Message, StringComparison.Ordinal);
        Directory.Delete(settings, true);
    }

    [Fact]
    public async Task RecognizesThePhrasesAndIgnoresTheAppsOwnSound()
    {
        string? modelFolder = Environment.GetEnvironmentVariable("SCRIPT_RUNNER_TEST_SPEECH_MODEL");
        string? audioFolder = Environment.GetEnvironmentVariable("SCRIPT_RUNNER_TEST_SPEECH_AUDIO");
        Assert.SkipWhen(string.IsNullOrEmpty(modelFolder) || string.IsNullOrEmpty(audioFolder),
            "SCRIPT_RUNNER_TEST_SPEECH_MODEL and SCRIPT_RUNNER_TEST_SPEECH_AUDIO are not set");

        // The model where the app keeps it, so nothing is downloaded.
        string settings = Directory.CreateTempSubdirectory("script-runner-listen").FullName;
        Directory.CreateDirectory(Path.Combine(settings, "speech"));
        Directory.CreateSymbolicLink(Path.Combine(settings, "speech", SpeechModelStore.ModelName), modelFolder!);

        // stop, (turn left while the app is speaking), take a picture, something else, go forward.
        string[] recordings = { "stop", "turn_left", "take_a_picture", "hello_there_how_are_you", "go_forward" };
        var microphone = new RecordedMicrophone(recordings.Select(name => Path.Combine(audioFolder!, name + ".wav")).ToArray());
        var listener = new VoskListener(microphone, new SpeechModelStore(settings));
        var heard = new List<string>();
        var notices = new List<string>();
        var statuses = new List<ListeningStatus>();
        await listener.StartAsync(new[] { "Stop", "Turn left", "take a picture!", "go forward", "drive the rvr" },
            heard: phrase => { lock (heard) { heard.Add(phrase); } },
            notice: text => { lock (notices) { notices.Add(text); } },
            isQuiet: () => 1 != microphone.Playing, status: report => { lock (statuses) { statuses.Add(report); } },
            cancellationToken: TestContext.Current.CancellationToken);
        await microphone.Finished.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        await Task.Delay(500, TestContext.Current.CancellationToken);
        listener.Stop();

        lock (heard)
        {
            Assert.Equal(new[] { "Stop", "take a picture!", "go forward" }, heard);       // as the script wrote them
        }
        Assert.Contains(notices, notice => notice.Contains("\"rvr\"", StringComparison.Ordinal));
        Assert.False(microphone.IsOn);
        lock (statuses)
        {
            Assert.DoesNotContain(statuses, report => report.Silent || !report.ReceivesAudio);   // speech is never silence
            Assert.Contains(statuses, report => 0.05 < report.Level);
            Assert.Contains(statuses, report => report.Paused);                                // while "speaking"
            // What the recognizer heard is reported as it heard it, phrase or not ("[unk]": not one of the phrases).
            Assert.Contains(statuses, report => true == report.Heard?.Contains("go forward", StringComparison.Ordinal));
            Assert.Contains(statuses, report => true == report.Heard?.Contains("[unk]", StringComparison.Ordinal));
            Assert.All(statuses, report => Assert.Equal("Recorded speech", report.Microphone));
        }
        Directory.Delete(settings, true);
    }

    [Fact]
    public void NoticesAMicrophoneThatSendsOnlySilence()
    {
        const int Rate = 16000;
        var watch = new SilenceWatch(Rate);
        var silence = new short[Rate / 10];                         // a tenth of a second
        var noise = new short[Rate / 10];
        noise[50] = SilenceWatch.SilentPeak + 1;                    // the faint noise any working microphone has
        var quietButOn = new short[Rate / 10];
        quietButOn[7] = -SilenceWatch.SilentPeak;

        int tenths = (int)(SilenceWatch.Patience.TotalSeconds * 10);
        for (int i = 1; i < tenths; ++i)
        {
            Assert.False(watch.Add(silence));
        }
        Assert.True(watch.Add(silence));                            // reported once, at the patience
        Assert.True(watch.IsSilent);
        Assert.False(watch.Add(quietButOn));                        // still silence
        Assert.True(watch.Add(noise));                              // sound again: reported
        Assert.False(watch.IsSilent);
        Assert.False(watch.Add(noise));
        for (int i = 1; i < tenths; ++i)
        {
            Assert.False(watch.Add(silence));                       // the count started again with the noise
        }
        Assert.True(watch.Add(silence));

        string advice = MainViewModel.SilenceAdvice("Microphone Array (Realtek(R) Audio)");
        Assert.StartsWith("The microphone \"Microphone Array (Realtek(R) Audio)\" sends only silence", advice, StringComparison.Ordinal);
        Assert.Contains("reopen Script Runner", advice, StringComparison.Ordinal);
        Assert.Contains(OperatingSystem.IsWindows() ? "Let desktop apps access your microphone"
                        : OperatingSystem.IsMacOS() ? "Privacy & Security > Microphone, turn on Script Runner"
                        : "sound settings", advice, StringComparison.Ordinal);
        Assert.StartsWith("The microphone sends", MainViewModel.SilenceAdvice(" "), StringComparison.Ordinal);
        Assert.Contains("sends no sound at all", MainViewModel.SilenceAdvice("USB", nothingArrives: true), StringComparison.Ordinal);

        Assert.Equal("Heard: something that is not one of the phrases", MainViewModel.HeardDescription("[unk]"));
        Assert.Equal("Heard: something that is not one of the phrases", MainViewModel.HeardDescription("[unk] [unk]"));
        Assert.Equal("Heard: \"go forward\"", MainViewModel.HeardDescription("go forward"));
        Assert.Equal("Heard: \"... stop\"", MainViewModel.HeardDescription("[unk] stop"));
    }

    [Fact]
    public async Task HeardPhrasesReachTheScriptOverSsh()
    {
        string? host = Environment.GetEnvironmentVariable("SCRIPT_RUNNER_TEST_SSH_HOST");
        string? password = Environment.GetEnvironmentVariable("SCRIPT_RUNNER_TEST_SSH_PASSWORD");
        Assert.SkipWhen(string.IsNullOrEmpty(host) || string.IsNullOrEmpty(password),
            "SCRIPT_RUNNER_TEST_SSH_* environment variables are not set");
        const string Script = """
            import time
            from runner_io import listen
            listen.start(["stop", "go forward"])
            print("waiting")
            print("first:", listen.wait(20))
            time.sleep(0.5)
            print("second:", listen.heard())
            listen.stop()
            print("done")
            """;
        string settingsFolder = Directory.CreateTempSubdirectory("script-runner-listen-ssh").FullName;
        var listener = new ScriptedListener("go forward", "stop");
        ScriptRunner.App.App.Platform = new PlatformServices(new UiTests.RecordingSpeech(), new UiTests.SilentAudio(),
            new NoSecretStore(), settingsFolder, listener);
        Dispatcher ui = await HeadlessApp.StartAsync();
        CancellationToken cancel = TestContext.Current.CancellationToken;
        MainViewModel? model = null;
        await ui.InvokeAsync(() =>
        {
            model = new MainViewModel(ScriptRunner.App.App.Platform);
            model.Host = host!;
            model.Port = Environment.GetEnvironmentVariable("SCRIPT_RUNNER_TEST_SSH_PORT") ?? "22";
            model.User = Environment.GetEnvironmentVariable("SCRIPT_RUNNER_TEST_SSH_USER") ?? "pi";
            model.Secret = password!;
            model.AddFiles(new[] { ("voice.py", Encoding.UTF8.GetBytes(Script)) });
            model.RunCommand.Execute(null);
        }, DispatcherPriority.Normal, cancel);
        MainViewModel viewModel = model!;
        await UiTests.WaitUntil(ui, viewModel, () => viewModel.IsListening);
        Assert.Equal("Listening for: stop, go forward", viewModel.ListeningText);
        await UiTests.WaitUntil(ui, viewModel, () => !viewModel.IsRunning && viewModel.OutputText.Contains("[Finished", StringComparison.Ordinal));

        string output = viewModel.OutputText;
        Assert.Equal(new[] { "stop", "go forward" }, listener.Phrases);
        Assert.Contains("🎤 go forward", output, StringComparison.Ordinal);
        Assert.Contains("first: go forward", output, StringComparison.Ordinal);
        Assert.Contains("second: stop", output, StringComparison.Ordinal);
        Assert.Contains("[Stopped listening]", output, StringComparison.Ordinal);
        Assert.DoesNotContain("@@runner", output, StringComparison.Ordinal);
        Assert.False(viewModel.IsListening);
        Assert.True(listener.Stopped);
        await viewModel.ShutdownAsync();
        Directory.Delete(settingsFolder, true);
    }

    /// <summary>Hears the given phrases, one every half second, once started.</summary>
    private sealed class ScriptedListener(params string[] toHear) : ISpeechListener
    {
        public IReadOnlyList<string>? Phrases { get; private set; }

        public bool Stopped { get; private set; }

        public Task StartAsync(IReadOnlyList<string>? phrases, Action<string> heard, Action<string> notice, Func<bool> isQuiet,
                               Action<ListeningStatus>? status = null, CancellationToken cancellationToken = default)
        {
            Phrases = phrases;
            _ = Task.Run(async () =>
            {
                foreach (string phrase in toHear)
                {
                    await Task.Delay(500);
                    heard(phrase);
                }
            });
            return Task.CompletedTask;
        }

        public void Stop() => Stopped = true;
    }

    /// <summary>
    /// Plays 16 kHz mono .wav recordings as if spoken into the microphone, a tenth of a second at a time; the
    /// second recording plays as if the app were speaking (<see cref="Playing"/> = 1).
    /// </summary>
    private sealed class RecordedMicrophone(string[] files) : IMicrophone
    {
        private readonly TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile bool on;

        public Task Finished => done.Task;

        public bool IsOn => on;

        public int Playing { get; private set; } = -1;

        public string Name => "Recorded speech";

        public int Start(Action<short[]> audio)
        {
            on = true;
            _ = Task.Run(async () =>
            {
                for (int index = 0; index < files.Length && on; ++index)
                {
                    Playing = index;
                    byte[] bytes = File.ReadAllBytes(files[index])[44..];          // after the .wav header
                    var samples = new short[bytes.Length / 2];
                    Buffer.BlockCopy(bytes, 0, samples, 0, samples.Length * 2);
                    for (int at = 0; at < samples.Length && on; at += 1600)
                    {
                        audio(samples[at..Math.Min(samples.Length, at + 1600)]);
                        await Task.Delay(5);
                    }
                }
                Playing = -1;
                done.TrySetResult();
            });
            return 16000;
        }

        public void Stop() => on = false;
    }

    private sealed class FixedResponse(byte[] body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ++Requests;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(body) });
        }
    }
}
