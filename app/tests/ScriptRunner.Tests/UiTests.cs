using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using ScriptRunner.App.Services;
using ScriptRunner.App.ViewModels;
using ScriptRunner.App.Views;
using Xunit;

namespace ScriptRunner.Tests;

/// <summary>
/// The real screen and view model, run headless against the SSH test server (see <see cref="ConnectionTests"/>):
/// files, Run, input, say(), Stop, and the output shown. Saves a picture of the window as ui-session.png in the
/// test output folder.
/// </summary>
public sealed class UiTests
{
    [Fact]
    public async Task SshSessionThroughTheScreen()
    {
        string? host = Environment.GetEnvironmentVariable("SCRIPT_RUNNER_TEST_SSH_HOST");
        string? password = Environment.GetEnvironmentVariable("SCRIPT_RUNNER_TEST_SSH_PASSWORD");
        Assert.SkipWhen(string.IsNullOrEmpty(host) || string.IsNullOrEmpty(password),
            "SCRIPT_RUNNER_TEST_SSH_* environment variables are not set");

        string settingsFolder = Directory.CreateTempSubdirectory("script-runner-ui").FullName;
        var speech = new RecordingSpeech();
        ScriptRunner.App.App.Platform = new PlatformServices(speech, new SilentAudio(), new NoSecretStore(), settingsFolder);

        Dispatcher ui = await HeadlessApp.StartAsync();
        CancellationToken cancel = TestContext.Current.CancellationToken;
        MainViewModel? model = null;
        Window? window = null;

        // Each step runs on the app's UI thread, whose message loop keeps running between steps (as in the real
        // app), so work the connection posts to it is processed while the test waits on its own thread.
        await ui.InvokeAsync(() =>
        {
            model = new MainViewModel(ScriptRunner.App.App.Platform);
            window = new Window { Width = 1000, Height = 700, Content = new MainView { DataContext = model } };
            window.Show();
            model.Host = host!;
            model.Port = Environment.GetEnvironmentVariable("SCRIPT_RUNNER_TEST_SSH_PORT") ?? "22";
            model.User = Environment.GetEnvironmentVariable("SCRIPT_RUNNER_TEST_SSH_USER") ?? "pi";
            model.Secret = password!;
            model.AddFiles(new[]
            {
                ("dot.png", File.ReadAllBytes(Path.Combine(ConnectionTests.RepoRoot(), "tests", "data", "dot.png"))),
                ("hello.py", Encoding.UTF8.GetBytes(
                    "import time\nfrom runner_io import say, show\nshow('dot.png')\nshow('dot.png')\n" +
                    "open('data.csv', 'w').write('time,distance\\n0,900\\n1,850\\n')\nshow('data.csv')\n" +
                    "name = input('Name? ')\nsay('Hello ' + name)\n" +
                    "try:\n    while True:\n        print('tick')\n        time.sleep(0.3)\nfinally:\n    print('cleanup done')\n")),
            });
            Assert.True(model.CanRun);
            Assert.Equal("hello.py", model.SelectedScript);
            model.RunCommand.Execute(null);
        }, DispatcherPriority.Normal, cancel);
        MainViewModel viewModel = model!;

        await WaitUntil(ui, viewModel, () => viewModel.OutputText.Contains("Name? ", StringComparison.Ordinal));
        await WaitUntil(ui, viewModel, () => 3 == viewModel.ShownFiles.Count);         // shown files arrive in order
        await ui.InvokeAsync(() =>
        {
            viewModel.InputText = "Ada";
            viewModel.SendCommand.Execute(null);
        }, DispatcherPriority.Normal, cancel);
        await WaitUntil(ui, viewModel, () => viewModel.OutputText.Contains("tick", StringComparison.Ordinal));
        await ui.InvokeAsync(() =>
        {
            Assert.Contains("Name? Ada", viewModel.OutputText, StringComparison.Ordinal);
            Assert.Contains("🔊 Hello Ada", viewModel.OutputText, StringComparison.Ordinal);
            Assert.DoesNotContain("@@runner", viewModel.OutputText, StringComparison.Ordinal);
            Assert.Equal(new[] { "Hello Ada" }, speech.Spoken);
            Assert.True(viewModel.IsRunning);
            Assert.Equal(3, viewModel.ShownFiles.Count);                      // nothing replaced anything
            Assert.Equal("3 of 3", viewModel.ShownPosition);
            Assert.True(viewModel.IsCurrentCard);                             // the CSV file is shown as a card
            Assert.Equal("time,distance\n0,900\n1,850", viewModel.CurrentPreview);
            viewModel.PreviousShownCommand.Execute(null);
            Assert.Equal("2 of 3", viewModel.ShownPosition);
            Assert.False(viewModel.IsCurrentCard);                            // the image is shown as a picture
            Assert.NotNull(viewModel.CurrentImage);
            Assert.True(viewModel.CanShowPrevious);
            Assert.True(viewModel.CanShowNext);
            viewModel.StopCommand.Execute(null);
        }, DispatcherPriority.Normal, cancel);
        await WaitUntil(ui, viewModel, () => !viewModel.IsRunning);
        await ui.InvokeAsync(() =>
        {
            Assert.Contains("cleanup done", viewModel.OutputText, StringComparison.Ordinal);
            Assert.Contains("[Stopped", viewModel.OutputText, StringComparison.Ordinal);
            Assert.Empty(viewModel.ErrorText);
            viewModel.PiCommandText = "echo hello-from-the-pi";
            viewModel.RunPiCommandCommand.Execute(null);
        }, DispatcherPriority.Normal, cancel);
        await WaitUntil(ui, viewModel, () => viewModel.OutputText.Contains("hello-from-the-pi\n[exit code 0]", StringComparison.Ordinal));

        // Disconnect while a script waits for input, then run again on a new connection.
        await ui.InvokeAsync(() =>
        {
            Assert.True(viewModel.IsConnected);
            viewModel.ClearCommand.Execute(null);
            viewModel.RunCommand.Execute(null);
        }, DispatcherPriority.Normal, cancel);
        await WaitUntil(ui, viewModel, () => viewModel.OutputText.Contains("Name? ", StringComparison.Ordinal));
        await WaitUntil(ui, viewModel, () => 6 == viewModel.ShownFiles.Count);         // shown files arrive in order
        await ui.InvokeAsync(() => viewModel.DisconnectCommand.Execute(null), DispatcherPriority.Normal, cancel);
        await WaitUntil(ui, viewModel, () => viewModel.OutputText.Contains("[Disconnected from the Pi.", StringComparison.Ordinal));
        await ui.InvokeAsync(() =>
        {
            Assert.False(viewModel.IsRunning);
            Assert.False(viewModel.IsConnected);
            Assert.True(viewModel.CanRun);
            viewModel.ClearCommand.Execute(null);
            viewModel.RunCommand.Execute(null);
        }, DispatcherPriority.Normal, cancel);
        await WaitUntil(ui, viewModel, () => viewModel.OutputText.Contains("Name? ", StringComparison.Ordinal));
        await WaitUntil(ui, viewModel, () => 9 == viewModel.ShownFiles.Count);         // shown files arrive in order
        await ui.InvokeAsync(() => viewModel.DisconnectCommand.Execute(null), DispatcherPriority.Normal, cancel);
        await WaitUntil(ui, viewModel, () => !viewModel.IsConnected);
        await ui.InvokeAsync(() =>
        {
            Assert.Equal(9, viewModel.ShownFiles.Count);                      // kept across runs and Clear output
            Assert.Equal("9 of 9", viewModel.ShownPosition);
            ui.RunJobs();
            using var frame = window!.CaptureRenderedFrame();
            frame?.Save(Path.Combine(AppContext.BaseDirectory, "ui-images.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            viewModel.IsSettingsOpen = true;
            viewModel.ShownFilesKeptText = "many";                           // not a number: refused, nothing dropped
            Assert.NotEmpty(viewModel.SettingsError);
            Assert.Equal(9, viewModel.ShownFiles.Count);
            viewModel.ShownFilesKeptText = "4";                              // fewer kept: the oldest are dropped
            Assert.Empty(viewModel.SettingsError);
            Assert.Equal("4 of 4", viewModel.ShownPosition);
            ui.RunJobs();
            using var settingsFrame = window!.CaptureRenderedFrame();
            settingsFrame?.Save(Path.Combine(AppContext.BaseDirectory, "ui-settings.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            viewModel.ResetSettingsCommand.Execute(null);
            viewModel.IsSettingsOpen = false;
            viewModel.ClearShownCommand.Execute(null);
            Assert.False(viewModel.HasShownFiles);
            Assert.Null(viewModel.CurrentImage);
        }, DispatcherPriority.Normal, cancel);
        await ui.InvokeAsync(() =>
        {
            ui.RunJobs();
            using var frame = window!.CaptureRenderedFrame();
            frame?.Save(Path.Combine(AppContext.BaseDirectory, "ui-session.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            window!.Close();
        }, DispatcherPriority.Normal, cancel);
        await viewModel.ShutdownAsync();

        string saved = File.ReadAllText(Path.Combine(settingsFolder, "settings.json"));
        Assert.DoesNotContain(password!, saved, StringComparison.Ordinal);          // the password is never saved
        Directory.Delete(settingsFolder, true);
    }

    /// <summary>
    /// runner_io's video(): a script on the Pi starts an MJPEG server, as robot_api's start_video_stream() does, and
    /// the video panel shows its pictures, keeps one, and closes when the run ends.
    /// </summary>
    [Fact]
    public async Task VideoFromThePiThroughTheScreen()
    {
        string? host = Environment.GetEnvironmentVariable("SCRIPT_RUNNER_TEST_SSH_HOST");
        string? password = Environment.GetEnvironmentVariable("SCRIPT_RUNNER_TEST_SSH_PASSWORD");
        Assert.SkipWhen(string.IsNullOrEmpty(host) || string.IsNullOrEmpty(password),
            "SCRIPT_RUNNER_TEST_SSH_* environment variables are not set");

        string settingsFolder = Directory.CreateTempSubdirectory("script-runner-ui").FullName;
        ScriptRunner.App.App.Platform = new PlatformServices(new RecordingSpeech(), new SilentAudio(), new NoSecretStore(), settingsFolder);
        Dispatcher ui = await HeadlessApp.StartAsync();
        CancellationToken cancel = TestContext.Current.CancellationToken;
        MainViewModel? model = null;
        Window? window = null;

        const string Script = """
            import threading
            import time
            from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
            from runner_io import video

            PICTURE = open("dot.jpg", "rb").read()

            class Camera(BaseHTTPRequestHandler):
                def do_GET(self):
                    self.send_response(200)
                    self.send_header("Content-Type", "multipart/x-mixed-replace; boundary=frame")
                    self.end_headers()
                    try:
                        while True:
                            self.wfile.write(b"--frame\r\nContent-Type: image/jpeg\r\nContent-Length: %d\r\n\r\n"
                                             % len(PICTURE) + PICTURE + b"\r\n")
                            self.wfile.flush()
                            time.sleep(0.1)
                    except OSError:
                        pass

                def log_message(self, *args):
                    pass

            server = ThreadingHTTPServer(("127.0.0.1", 0), Camera)
            server.daemon_threads = True
            threading.Thread(target=server.serve_forever, daemon=True).start()
            video(server.server_address[1])
            print("serving")
            time.sleep(60)
            """;

        await ui.InvokeAsync(() =>
        {
            model = new MainViewModel(ScriptRunner.App.App.Platform);
            window = new Window { Width = 1000, Height = 700, Content = new MainView { DataContext = model } };
            window.Show();
            model.Host = host!;
            model.Port = Environment.GetEnvironmentVariable("SCRIPT_RUNNER_TEST_SSH_PORT") ?? "22";
            model.User = Environment.GetEnvironmentVariable("SCRIPT_RUNNER_TEST_SSH_USER") ?? "pi";
            model.Secret = password!;
            model.AddFiles(new[]
            {
                ("dot.jpg", File.ReadAllBytes(Path.Combine(ConnectionTests.RepoRoot(), "tests", "data", "dot.jpg"))),
                ("camera.py", Encoding.UTF8.GetBytes(Script.Replace("\r\n", "\n"))),
            });
            model.RunCommand.Execute(null);
        }, DispatcherPriority.Normal, cancel);
        MainViewModel viewModel = model!;

        await WaitUntil(ui, viewModel, () => viewModel.VideoFrame is not null);
        await ui.InvokeAsync(() =>
        {
            Assert.True(viewModel.HasVideo);
            Assert.StartsWith("Live video from http://", viewModel.VideoText, StringComparison.Ordinal);
            Assert.Contains("[Video from http://", viewModel.OutputText, StringComparison.Ordinal);
            Assert.DoesNotContain("@@runner", viewModel.OutputText, StringComparison.Ordinal);
            viewModel.KeepVideoFrameCommand.Execute(null);
            Assert.Single(viewModel.ShownFiles);
            Assert.NotNull(viewModel.CurrentImage);
            ui.RunJobs();
            using var frame = window!.CaptureRenderedFrame();
            frame?.Save(Path.Combine(AppContext.BaseDirectory, "ui-video.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            viewModel.StopCommand.Execute(null);
        }, DispatcherPriority.Normal, cancel);
        await WaitUntil(ui, viewModel, () => !viewModel.IsRunning);
        await ui.InvokeAsync(() =>
        {
            Assert.False(viewModel.HasVideo);                                    // the panel closes with the run
            Assert.Null(viewModel.VideoFrame);
            window!.Close();
        }, DispatcherPriority.Normal, cancel);
        await viewModel.ShutdownAsync();
        Directory.Delete(settingsFolder, true);
    }

    internal static async Task WaitUntil(Dispatcher ui, MainViewModel model, Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            (bool done, string state) = await ui.InvokeAsync(
                () => (condition(), $"status: {model.StatusText}\nerror: {model.ErrorText}\noutput:\n{model.OutputText}"));
            if (done)
            {
                return;
            }
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), "Timed out waiting for the screen to update.\n" + state);
            await Task.Delay(50);
        }
    }

    internal sealed class RecordingSpeech : ISpeechService
    {
        public List<string> Spoken { get; } = new();

        public void Speak(string text) => Spoken.Add(text);

        public void StopSpeaking() { }

        public bool IsSpeaking { get; set; }
    }

    internal sealed class SilentAudio : IAudioService
    {
        public Task PlayAsync(string fileName, byte[] data) => Task.CompletedTask;
    }
}

/// <summary>
/// The shared app on Avalonia's headless platform (rendering with Skia so frames can be captured), running its
/// message loop on its own thread for the rest of the test run, like a real app's UI thread.
/// </summary>
public static class HeadlessApp
{
    private static readonly Lazy<Task<Dispatcher>> Started = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<ScriptRunner.App.App>()
                    .UseSkia()
                    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                    .SetupWithoutStarting();
                ready.SetResult(Dispatcher.UIThread);
                Dispatcher.UIThread.MainLoop(CancellationToken.None);
            }
            catch (Exception error)
            {
                ready.TrySetException(error);
            }
        })
        { IsBackground = true, Name = "Headless UI" };
        thread.Start();
        return ready.Task;
    });

    public static Task<Dispatcher> StartAsync() => Started.Value;
}
