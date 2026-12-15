using System.Runtime.InteropServices;
using PortAudioSharp;
using ScriptRunner.App.Services;

namespace ScriptRunner.Desktop.Platform;

/// <summary>
/// The computer's default microphone through PortAudio, at the microphone's own sample rate (the recognizer
/// resamples). Mono when the microphone offers it; otherwise the first channel of a stereo recording.
/// </summary>
internal sealed class PortAudioMicrophone : IMicrophone
{
    private static readonly object InitializeLock = new();
    private static bool initialized;

    private readonly object gate = new();
    private PortAudioSharp.Stream? stream;
    private PortAudioSharp.Stream.Callback? callback;      // kept here, so it is not collected while PortAudio calls it

    public string Name { get; private set; } = "";

    public int Start(Action<short[]> audio)
    {
        lock (gate)
        {
            Stop();
            try
            {
                InitializeOnce();
                int device = PortAudio.DefaultInputDevice;
                if (PortAudio.NoDevice == device)
                {
                    throw new ListeningException("No microphone was found. Connect one, or turn on the computer's built-in microphone, and run again.");
                }
                DeviceInfo info = PortAudio.GetDeviceInfo(device);
                Name = info.name ?? "";
                int rate = (int)Math.Round(info.defaultSampleRate);
                PortAudioException? last = null;
                foreach (int channels in new[] { 1, 2 })
                {
                    if (info.maxInputChannels < channels)
                    {
                        continue;
                    }
                    try
                    {
                        Open(device, info, channels, rate, audio);
                        return rate;
                    }
                    catch (PortAudioException error)
                    {
                        last = error;
                    }
                }
                throw new ListeningException("The microphone could not be opened" + (last is null ? "." : $": {last.Message}") +
                                             " Check that the app may use the microphone in the computer's privacy settings.", last);
            }
            catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                throw new ListeningException("The microphone library is not available on this computer (" + error.Message + ").", error);
            }
        }
    }

    public void Stop()
    {
        lock (gate)
        {
            PortAudioSharp.Stream? current = stream;
            stream = null;
            if (current is null)
            {
                return;
            }
            try
            {
                current.Stop();
            }
            catch (PortAudioException)
            {
                // already stopped
            }
            current.Dispose();
            callback = null;
        }
    }

    private void Open(int device, DeviceInfo info, int channels, int rate, Action<short[]> audio)
    {
        var parameters = new StreamParameters
        {
            device = device,
            channelCount = channels,
            sampleFormat = SampleFormat.Int16,
            suggestedLatency = info.defaultHighInputLatency,
            hostApiSpecificStreamInfo = IntPtr.Zero,
        };
        callback = (IntPtr input, IntPtr output, uint frames, ref StreamCallbackTimeInfo time, StreamCallbackFlags flags, IntPtr data) =>
        {
            if (IntPtr.Zero != input && 0 < frames)
            {
                var interleaved = new short[frames * channels];
                Marshal.Copy(input, interleaved, 0, interleaved.Length);
                if (1 == channels)
                {
                    audio(interleaved);
                }
                else
                {
                    var mono = new short[frames];
                    for (int i = 0; i < mono.Length; ++i)
                    {
                        mono[i] = interleaved[i * channels];
                    }
                    audio(mono);
                }
            }
            return StreamCallbackResult.Continue;
        };
        var opened = new PortAudioSharp.Stream(parameters, null, rate, PortAudio.FramesPerBufferUnspecified,
                                               StreamFlags.ClipOff, callback, null!);
        opened.Start();
        stream = opened;
    }

    private static void InitializeOnce()
    {
        lock (InitializeLock)
        {
            if (!initialized)
            {
                PortAudio.LoadNativeLibrary();
                PortAudio.Initialize();
                initialized = true;
            }
        }
    }
}
