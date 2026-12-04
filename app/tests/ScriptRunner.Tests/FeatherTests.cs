using System.Collections.Concurrent;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using ScriptRunner.App.Services;
using ScriptRunner.App.ViewModels;
using ScriptRunner.App.Views;
using ScriptRunner.Core;
using Xunit;

namespace ScriptRunner.Tests;

/// <summary>
/// The Feather connection, against a pretend CircuitPython board that answers Ctrl+C, the >>> prompt, and
/// supervisor.set_next_code_file() the way CircuitPython does, and prints the same messages about itself.
/// </summary>
public sealed class FeatherTests : IDisposable
{
    private const string BootLine = "Adafruit CircuitPython 9.2.1 on 2024-11-20; Adafruit Feather ESP32-S3 TFT with ESP32S3";
    private readonly string drive = Path.Combine(Path.GetTempPath(), "circuitpy-" + Guid.NewGuid().ToString("N"));
    private readonly FakeBoard board = new();

    public FeatherTests()
    {
        Directory.CreateDirectory(drive);
        File.WriteAllText(Path.Combine(drive, "boot_out.txt"), BootLine + "\n");
    }

    public void Dispose() => Directory.Delete(drive, true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FeatherConnection Connect(int maxSeconds = 0, string boot = BootLine) =>
        new(new FakeFinder(new FeatherBoard(drive, "FAKE0", boot), board), null, maxSeconds);

    [Fact]
    public async Task RunsTheChosenFileAndShowsOnlyItsOutput()
    {
        board.Programs["hello.py"] = program =>
        {
            program.Print("Hello from the Feather\r\n");
            program.Print("@@runner say hi\r\n");
        };
        await using FeatherConnection connection = Connect();
        var log = new EventLog(connection);
        File.WriteAllText(Path.Combine(drive, "code.py"), "print('mine')\n");

        await connection.StartAsync(new[] { new RunFile("hello.py", "print('Hello')\n"u8.ToArray()) }, "hello.py", null, Ct);
        ExitedEvent exited = await log.WaitForExitAsync();

        Assert.Equal("Finished", exited.Message);
        Assert.Equal(0, exited.Code);
        Assert.Contains(log.Events, e => e is StartedEvent { FileName: "hello.py" });
        string output = log.Output;
        Assert.Contains("Hello from the Feather\r\n@@runner say hi\r\n", output);
        foreach (string hidden in new[] { "soft reboot", "Auto-reload", "output:", "Code done running", "Press any key", "\u001b", ">>>" })
        {
            Assert.False(output.Contains(hidden, StringComparison.Ordinal), hidden);
        }
        Assert.Equal("print('Hello')\n", File.ReadAllText(Path.Combine(drive, "hello.py")));
        Assert.True(File.Exists(Path.Combine(drive, "runner_io.py")));
        Assert.Equal("print('mine')\n", File.ReadAllText(Path.Combine(drive, "code.py")));     // code.py is left alone
        Assert.Contains("supervisor.set_next_code_file('hello.py')", board.Typed);
    }

    [Fact]
    public async Task TypedKeysReachInputAndTheReplAfterTheRun()
    {
        board.Programs["ask.py"] = program =>
        {
            program.Print("Name? ");
            string name = program.ReadLine();
            program.Print($"Hi {name}\r\n");
        };
        await using FeatherConnection connection = Connect();
        var log = new EventLog(connection);
        await connection.StartAsync(new[] { new RunFile("ask.py", "x"u8.ToArray()) }, "ask.py", null, Ct);
        await log.WaitForAsync(() => log.Output.Contains("Name? ", StringComparison.Ordinal));
        await connection.SendKeysAsync("Am", Ct);
        await connection.SendKeysAsync("\by\r", Ct);
        await log.WaitForExitAsync();
        Assert.Contains("Name? Am\by\r\nHi Ay\r\n", log.Output);
        Assert.Equal("Name? Ay", TerminalText.Render("Name? Am\by"));

        // After the run, the first key enters the REPL (as in a terminal), and lines typed there are run.
        await connection.SendKeysAsync("\r", Ct);
        await log.WaitForAsync(() => log.Output.EndsWith(">>> ", StringComparison.Ordinal));
        await connection.SendKeysAsync("1+1\r", Ct);
        await log.WaitForAsync(() => log.Output.EndsWith("2\r\n>>> ", StringComparison.Ordinal));
        Assert.Contains(BootLine, log.Output);
        Assert.DoesNotContain("Press any key", log.Output);
    }

    [Fact]
    public async Task ReportsErrorsAndStops()
    {
        board.Programs["broken.py"] = program =>
        {
            program.Print("Traceback (most recent call last):\r\n  File \"broken.py\", line 1, in <module>\r\nNameError: name 'x' is not defined\r\n");
        };
        board.Programs["forever.py"] = program =>
        {
            while (!program.Interrupted)
            {
                program.Print("tick\r\n");
                Thread.Sleep(20);
            }
        };
        await using FeatherConnection connection = Connect();
        var log = new EventLog(connection);
        await connection.StartAsync(new[] { new RunFile("broken.py", "x"u8.ToArray()) }, "broken.py", null, Ct);
        ExitedEvent error = await log.WaitForExitAsync();
        Assert.Equal(("Finished with an error", 1), (error.Message, error.Code));

        log.Clear();
        await connection.StartAsync(new[] { new RunFile("forever.py", "x"u8.ToArray()) }, "forever.py", null, Ct);
        await log.WaitForAsync(() => log.Output.Contains("tick", StringComparison.Ordinal));
        Assert.True(connection.IsRunning);
        await connection.StopAsync(Ct);
        ExitedEvent stopped = await log.WaitForExitAsync();
        Assert.True(stopped.Stopped);
        Assert.Contains("KeyboardInterrupt", log.Output);
        Assert.False(connection.IsRunning);
    }

    [Fact]
    public async Task SendsPhrasesAndAnswersAsLines()
    {
        board.Programs["listen.py"] = program =>
        {
            program.Print($"got {program.ReadLine()}\r\n");
            program.Print($"got {program.ReadLine()}\r\n");
        };
        await using FeatherConnection connection = Connect();
        var log = new EventLog(connection);
        await connection.StartAsync(new[] { new RunFile("listen.py", "x"u8.ToArray()) }, "listen.py", null, Ct);
        await log.WaitForAsync(() => log.Events.OfType<StartedEvent>().Any());
        await connection.SendHeardAsync("go forward", Ct);
        await connection.SendReplyAsync("{\"id\": 1, \"ok\": true, \"value\": 2}", Ct);
        await log.WaitForExitAsync();
        Assert.Contains("got @@runner heard go forward\r\n", log.Output);
        Assert.Contains("got @@runner reply {\"id\": 1, \"ok\": true, \"value\": 2}\r\n", log.Output);
    }

    [Fact]
    public async Task CopiesOnlyChangedFilesAndChecksTheVersion()
    {
        board.Programs["a.py"] = _ => { };
        string path = Path.Combine(drive, "a.py");
        File.WriteAllText(path, "same");
        DateTime old = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, old);
        await using (FeatherConnection connection = Connect())
        {
            var log = new EventLog(connection);
            await connection.StartAsync(new[] { new RunFile("a.py", "same"u8.ToArray()) }, "a.py", null, Ct);
            await log.WaitForExitAsync();
            Assert.Equal(old, File.GetLastWriteTimeUtc(path));
        }
        await using FeatherConnection oldBoard = Connect(boot: "Adafruit CircuitPython 6.3.0 on 2021-06-01; Adafruit Feather");
        RunnerException tooOld = await Assert.ThrowsAsync<RunnerException>(
            () => oldBoard.StartAsync(new[] { new RunFile("a.py", "same"u8.ToArray()) }, "a.py", null, Ct));
        Assert.Contains("version 7 or newer", tooOld.Message);
    }

    [Fact]
    public async Task UnpluggingEndsTheRun()
    {
        board.Programs["wait.py"] = program => program.ReadLine();
        await using FeatherConnection connection = Connect();
        var log = new EventLog(connection);
        await connection.StartAsync(new[] { new RunFile("wait.py", "x"u8.ToArray()) }, "wait.py", null, Ct);
        await log.WaitForAsync(() => log.Events.OfType<StartedEvent>().Any());
        board.Unplug();
        ExitedEvent exited = await log.WaitForExitAsync();
        Assert.Contains("USB connection closed", exited.Message);
        Assert.False(connection.IsRunning);
    }

    [Fact]
    public void PlotsTuplesLikeMu()
    {
        IReadOnlyList<OutputItem> items = new OutputParser { PlotTuples = true }.Feed("(1.5, -2, 3e2)\r\n(7,)\r\nnot (1, 2)\r\n(1, x)\r\n");
        PlotItem three = Assert.IsType<PlotItem>(items[1]);
        Assert.Equal(new[] { "value 1", "value 2", "value 3" }, three.Values.Select(v => v.Key));
        Assert.Equal(new[] { 1.5, -2, 300 }, three.Values.Select(v => v.Value));
        Assert.Single(Assert.IsType<PlotItem>(items[3]).Values);
        Assert.Equal(6, items.Count);                       // four lines shown, two plotted
        Assert.All(new OutputParser().Feed("(1, 2)\n"), item => Assert.IsType<TextItem>(item));
    }

    [Fact]
    public void RendersALineAsATerminalWould()
    {
        Assert.Equal(">>> print(2)", TerminalText.Render(">>> pri\b\b\b\x1b[Kprint(2)"));     // a line recalled from history
        Assert.Equal(">>> ab", TerminalText.Render(">>> abc\x1b[1D\x1b[K"));
        Assert.Equal("60% done", TerminalText.Render("10% done\r60%"));
        Assert.Equal("plain", TerminalText.Render("plain"));
        Assert.Equal(">>> x", new OutputParser().Feed(">>> y\b\x1b[Kx\r\n").OfType<TextItem>().Single().Text.TrimEnd('\n'));
    }

    /// <summary>
    /// The screen in Feather mode: Run, keys typed in the output reaching input(), tuples plotted, and the >>> prompt
    /// after the run. Saves a picture of the window as ui-feather.png in the test output folder.
    /// </summary>
    [Fact]
    public async Task FeatherThroughTheScreen()
    {
        board.Programs["feather.py"] = program =>
        {
            for (int i = 0; i < 20; ++i)
            {
                program.Print($"({i}, {i * i % 7})\r\n");
            }
            program.Print("Name? ");
            program.Print($"Hi {program.ReadLine()}\r\n");
        };
        string settingsFolder = Directory.CreateTempSubdirectory("script-runner-feather").FullName;
        ScriptRunner.App.App.Platform = new PlatformServices(new UiTests.RecordingSpeech(), new UiTests.SilentAudio(), new NoSecretStore(),
            settingsFolder, null, new FakeFinder(new FeatherBoard(drive, "COM7", BootLine), board), HasKeyboard: true);
        Dispatcher ui = await HeadlessApp.StartAsync();
        MainViewModel? model = null;
        Window? window = null;
        TextBox? output = null;
        await ui.InvokeAsync(() =>
        {
            model = new MainViewModel(ScriptRunner.App.App.Platform);
            var view = new MainView { DataContext = model };
            window = new Window { Width = 1000, Height = 700, Content = view };
            window.Show();
            Assert.True(model.CanUseFeather);
            model.ConnectionIndex = 1;
            Assert.True(model.IsFeatherMode);
            model.AddFiles(new[] { ("feather.py", "print('hi')\n"u8.ToArray()) });
            Assert.True(model.CanRun);                      // no Pi address needed
            model.RunCommand.Execute(null);
            output = view.FindControl<TextBox>("OutputBox");
        }, DispatcherPriority.Normal, Ct);
        MainViewModel viewModel = model!;
        await UiTests.WaitUntil(ui, viewModel, () => viewModel.OutputText.Contains("Name? ", StringComparison.Ordinal));
        await ui.InvokeAsync(() =>
        {
            output!.Focus();
            window!.KeyTextInput("Am");
            window!.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
            window!.KeyTextInput("y");
            window!.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        }, DispatcherPriority.Normal, Ct);
        await UiTests.WaitUntil(ui, viewModel, () => viewModel.OutputText.Contains("[Finished]", StringComparison.Ordinal));
        await ui.InvokeAsync(() =>
        {
            Assert.Contains("Name? Ay\nHi Ay\n", viewModel.OutputText, StringComparison.Ordinal);
            Assert.True(viewModel.HasPlot);
            Assert.True(viewModel.CanType);                 // still connected: keys now go to the >>> prompt
            Assert.Equal("Adafruit Feather ESP32-S3 TFT, CircuitPython 9.2.1 (COM7)", viewModel.FeatherStatus);
            window!.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        }, DispatcherPriority.Normal, Ct);
        await UiTests.WaitUntil(ui, viewModel, () => viewModel.OutputText.EndsWith(">>> ", StringComparison.Ordinal));
        await ui.InvokeAsync(() => window!.KeyTextInput("1+1"), DispatcherPriority.Normal, Ct);
        await ui.InvokeAsync(() => window!.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null), DispatcherPriority.Normal, Ct);
        await UiTests.WaitUntil(ui, viewModel, () => viewModel.OutputText.EndsWith(">>> 1+1\n2\n>>> ", StringComparison.Ordinal));
        await ui.InvokeAsync(() =>
        {
            ui.RunJobs();
            using var frame = window!.CaptureRenderedFrame();
            frame?.Save(Path.Combine(AppContext.BaseDirectory, "ui-feather.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            window!.Close();
        }, DispatcherPriority.Normal, Ct);
        await viewModel.ShutdownAsync();
        Directory.Delete(settingsFolder, true);
    }

    /// <summary>
    /// The listening panel: open while the script listens, with phrase buttons and an entry box that send a phrase
    /// as if heard, here without a microphone. Saves a picture of the window as ui-listen-panel.png.
    /// </summary>
    [Fact]
    public async Task ListeningPanelSendsPhrasesAsIfHeard()
    {
        board.Programs["voice.py"] = program =>
        {
            program.Print("@@runner listen {\"phrases\": [\"go forward\", \"stop\"]}\r\n");
            for (int i = 0; i < 2; ++i)
            {
                program.Print("got " + program.ReadLine().Replace("@@runner heard ", "", StringComparison.Ordinal) + "\r\n");
            }
            program.ReadLine();
        };
        string settingsFolder = Directory.CreateTempSubdirectory("script-runner-listen-panel").FullName;
        ScriptRunner.App.App.Platform = new PlatformServices(new UiTests.RecordingSpeech(), new UiTests.SilentAudio(), new NoSecretStore(),
            settingsFolder, null, new FakeFinder(new FeatherBoard(drive, "COM7", BootLine), board), HasKeyboard: true);
        Dispatcher ui = await HeadlessApp.StartAsync();
        MainViewModel? model = null;
        Window? window = null;
        await ui.InvokeAsync(() =>
        {
            model = new MainViewModel(ScriptRunner.App.App.Platform);
            window = new Window { Width = 1000, Height = 700, Content = new MainView { DataContext = model } };
            window.Show();
            model.ConnectionIndex = 1;
            model.AddFiles(new[] { ("voice.py", "x"u8.ToArray()) });
            model.RunCommand.Execute(null);
        }, DispatcherPriority.Normal, Ct);
        MainViewModel viewModel = model!;
        await UiTests.WaitUntil(ui, viewModel, () => viewModel.IsListenPanelOpen);
        await ui.InvokeAsync(() =>
        {
            Assert.Equal(new[] { "go forward", "stop" }, viewModel.ListenPhrases);
            Assert.False(viewModel.IsListening);                // no microphone here, but the panel still sends phrases
            Assert.Contains("cannot listen", viewModel.MicrophoneText, StringComparison.Ordinal);
            viewModel.ListenEntryText = "fly";
            viewModel.SendListenEntryCommand.Execute(null);
            Assert.Equal("\"fly\" is not one of the phrases.", viewModel.ListenEntryError);
            viewModel.ListenEntryText = "Go  Forward!";
            viewModel.SendListenEntryCommand.Execute(null);
            Assert.Empty(viewModel.ListenEntryError);
            Assert.Empty(viewModel.ListenEntryText);
            viewModel.SendPhraseCommand.Execute("stop");
            Assert.Equal(new[] { "⌨ stop", "⌨ go forward" }, viewModel.HeardPhrases);
            // Typing in the output is off while the Feather listens, so keys cannot mix with phrases.
            Assert.False(viewModel.CanType);
            Assert.Contains("off while the Feather listens", viewModel.ConsoleHint, StringComparison.Ordinal);
            int typedBefore = board.Typed.Length;
            ((MainView)window!.Content!).FindControl<TextBox>("OutputBox")!.Focus();
            window.KeyTextInput("zz");
            Assert.Equal(typedBefore, board.Typed.Length);
        }, DispatcherPriority.Normal, Ct);
        await UiTests.WaitUntil(ui, viewModel, () => viewModel.OutputText.Contains("got stop", StringComparison.Ordinal));
        await ui.InvokeAsync(() =>
        {
            Assert.Contains("⌨ go forward\n", viewModel.OutputText, StringComparison.Ordinal);
            Assert.Contains("got go forward", viewModel.OutputText, StringComparison.Ordinal);
            ui.RunJobs();
            using var frame = window!.CaptureRenderedFrame();
            frame?.Save(Path.Combine(AppContext.BaseDirectory, "ui-listen-panel.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            viewModel.StopCommand.Execute(null);
        }, DispatcherPriority.Normal, Ct);
        await UiTests.WaitUntil(ui, viewModel, () => !viewModel.IsRunning);
        await ui.InvokeAsync(() =>
        {
            Assert.False(viewModel.IsListenPanelOpen);          // closes when the run ends
            window!.Close();
        }, DispatcherPriority.Normal, Ct);
        await viewModel.ShutdownAsync();
        Directory.Delete(settingsFolder, true);
    }

    // ---- the pretend board ----------------------------------------------------------------------------

    private sealed class FakeFinder(FeatherBoard found, FakeBoard board) : IFeatherFinder
    {
        public FeatherBoard Find(string? portName) => found;

        public IBoardLink Open(string portName) => board;
    }

    /// <summary>A program on the pretend board: what it prints, and the lines typed to it.</summary>
    private sealed class FakeProgram(FakeBoard board)
    {
        public readonly BlockingCollection<string> Lines = new();
        public volatile bool Interrupted;

        public void Print(string text) => board.Emit(text);

        public string ReadLine()
        {
            try
            {
                return Lines.Take(board.Interrupt.Token);
            }
            catch (OperationCanceledException)
            {
                Interrupted = true;
                return "";
            }
        }
    }

    private sealed class FakeBoard : IBoardLink
    {
        public readonly ConcurrentDictionary<string, Action<FakeProgram>> Programs = new();
        public CancellationTokenSource Interrupt = new();
        private readonly object gate = new();
        private readonly StringBuilder typed = new();
        private readonly StringBuilder line = new();
        private string mode = "program";            // a program started by itself; "waiting" for a key; "repl"
        private FakeProgram? program;

        public event Action<string>? Received;

        public event Action<string>? Lost;

        public string Typed
        {
            get
            {
                lock (gate)
                {
                    return typed.ToString();
                }
            }
        }

        public void Emit(string text) => Received?.Invoke(text);

        public void Unplug()
        {
            Lost?.Invoke("the port was closed");
            Interrupt.Cancel();
        }

        public void Write(string text)
        {
            lock (gate)
            {
                typed.Append(text);
                foreach (char c in text)
                {
                    Key(c);
                }
            }
        }

        private void Key(char c)
        {
            if ('\x03' == c)
            {
                if ("program" == mode)
                {
                    Interrupt.Cancel();
                    if (program is not null)
                    {
                        program.Interrupted = true;
                    }
                    else
                    {
                        Finish("Traceback (most recent call last):\r\n  File \"code.py\", line 3, in <module>\r\nKeyboardInterrupt: \r\n");
                    }
                }
                else if ("repl" == mode)
                {
                    Emit("\r\n>>> ");
                }
                else
                {
                    EnterRepl();
                }
                return;
            }
            switch (mode)
            {
                case "waiting":
                    EnterRepl();                    // the key is used up
                    break;
                case "repl" when '\r' == c:
                    string command = line.ToString();
                    line.Clear();
                    Emit("\r\n");
                    RunCommand(command);
                    break;
                case "repl":
                    line.Append(c);
                    Emit(c.ToString());
                    break;
                case "program" when program is not null && '\r' == c:
                    Emit("\r\n");
                    program.Lines.Add(line.ToString());
                    line.Clear();
                    break;
                case "program" when program is not null:
                    if ('\b' == c && 0 < line.Length)
                    {
                        line.Length -= 1;
                    }
                    else if ('\b' != c)
                    {
                        line.Append(c);
                    }
                    Emit(c.ToString());             // input() echoes
                    break;
            }
        }

        private void EnterRepl()
        {
            mode = "repl";
            Emit("\r\n" + BootLine + "\r\n>>> ");
        }

        private void RunCommand(string command)
        {
            const string Start = "supervisor.set_next_code_file('";
            int at = command.IndexOf(Start, StringComparison.Ordinal);
            if (0 <= at)
            {
                string file = command[(at + Start.Length)..command.IndexOf('\'', at + Start.Length)];
                mode = "program";
                Interrupt = new CancellationTokenSource();
                var started = new FakeProgram(this);
                program = started;
                Emit("soft reboot\r\n\r\nAuto-reload is on. Simply save files over USB to run them or enter REPL to disable.\r\n");
                Emit("\x1b]0;🐍" + file + " | 9.2.1\x1b\\" + file + " output:\r\n");
                Action<FakeProgram> body = Programs[file];
                new Thread(() =>
                {
                    body(started);
                    lock (gate)
                    {
                        program = null;
                        Finish(started.Interrupted
                            ? "Traceback (most recent call last):\r\n  File \"" + file + "\", line 3, in <module>\r\nKeyboardInterrupt: \r\n"
                            : "");
                    }
                }) { IsBackground = true }.Start();
                return;
            }
            Emit("1+1" == command ? "2\r\n>>> " : ">>> ");
        }

        private void Finish(string ending)
        {
            mode = "waiting";
            Emit(ending + "\r\nCode done running.\r\n\r\nPress any key to enter the REPL. Use CTRL-D to reload.\r\n");
        }

        public void Dispose() => Interrupt.Cancel();
    }

    private sealed class EventLog
    {
        private readonly object gate = new();
        private readonly List<RunnerEvent> events = new();

        public EventLog(IRunnerConnection connection) => connection.EventReceived += e =>
        {
            lock (gate)
            {
                events.Add(e);
            }
        };

        public List<RunnerEvent> Events
        {
            get
            {
                lock (gate)
                {
                    return events.ToList();
                }
            }
        }

        public string Output => string.Concat(Events.OfType<OutputEvent>().Select(e => e.Text));

        public void Clear()
        {
            lock (gate)
            {
                events.Clear();
            }
        }

        public async Task WaitForAsync(Func<bool> condition)
        {
            for (int waited = 0; !condition(); waited += 20)
            {
                Assert.True(waited < 10000, "Timed out. Events: " + string.Join(" | ", Events));
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }
        }

        public async Task<ExitedEvent> WaitForExitAsync()
        {
            await WaitForAsync(() => Events.OfType<ExitedEvent>().Any());
            return Events.OfType<ExitedEvent>().Single();
        }
    }
}
