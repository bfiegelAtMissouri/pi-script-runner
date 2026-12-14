using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScriptRunner.Core;

namespace ScriptRunner.App.ViewModels;

/// <summary>
/// runner_io's video(): the app shows live MJPEG video from a server the script started on the robot, read
/// straight from http://robot:port/path (the laptop already reaches the robot over the network for SSH). The panel
/// closes when the run ends.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>One client for every video: no time limit, as a video response lasts as long as the run.</summary>
    private static readonly HttpClient VideoHttp = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Ends the video being read; null when there is none.</summary>
    private CancellationTokenSource? videoCancel;

    /// <summary>1 while a picture is on its way to the screen: pictures that arrive meanwhile are skipped, so a
    /// slow screen never falls behind the video.</summary>
    private int videoFramePending;

    /// <summary>The picture on the screen, as the robot sent it, for "Keep picture".</summary>
    private byte[]? videoJpeg;

    /// <summary>True while the video panel is open.</summary>
    [ObservableProperty]
    public partial bool HasVideo { get; set; }

    /// <summary>The latest picture from the video.</summary>
    [ObservableProperty]
    public partial Bitmap? VideoFrame { get; set; }

    /// <summary>Where the video comes from, or why it stopped.</summary>
    [ObservableProperty]
    public partial string VideoText { get; set; } = "";

    private void StartVideo(VideoItem item)
    {
        StopVideo();
        if (connectionSettings is not { } settings)
        {
            Append("[video() works only when the script runs on a Raspberry Pi]\n");
            return;
        }
        Uri address = MjpegStream.AddressOf(settings.Host, item.Port, item.Path);
        Append("[Video from " + address + "]\n");
        HasVideo = true;
        if (OperatingSystem.IsAndroid())
        {
            // The Android app allows only encrypted connections, and the video is plain HTTP.
            VideoText = $"Live video works in the Windows and Mac app. Open {address} in a web browser instead.";
            return;
        }
        VideoText = "Connecting to " + address + " …";
        var cancel = new CancellationTokenSource();
        videoCancel = cancel;
        Volatile.Write(ref videoFramePending, 0);
        _ = Task.Run(() => ReadVideoAsync(address, cancel));
    }

    private async Task ReadVideoAsync(Uri address, CancellationTokenSource cancel)
    {
        string ending;
        try
        {
            await MjpegStream.ReadAsync(VideoHttp, address, jpeg => ShowVideoFrame(address, cancel, jpeg), cancel.Token);
            ending = "The video from " + address + " ended.";
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return;
        }
        catch (HttpRequestException error)
        {
            ending = $"Could not get video from {address}: {error.Message} Check that the script starts its video " +
                     "server before it calls video(), and that the port is right.";
        }
        catch (Exception error) when (error is InvalidDataException or IOException)
        {
            ending = $"The video from {address} stopped: {error.Message}";
        }
        ui.Post(() =>
        {
            if (ReferenceEquals(videoCancel, cancel))
            {
                VideoText = ending;
                Append("[" + ending + "]\n");
                ShowOutput();
            }
        });
    }

    /// <summary>On the reading thread: decodes a picture and puts it on the screen, unless one is still on its way.</summary>
    private void ShowVideoFrame(Uri address, CancellationTokenSource cancel, byte[] jpeg)
    {
        if (1 == Interlocked.Exchange(ref videoFramePending, 1))
        {
            return;
        }
        Bitmap bitmap;
        try
        {
            bitmap = new Bitmap(new MemoryStream(jpeg));
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException
                                      or NotSupportedException)
        {
            Volatile.Write(ref videoFramePending, 0);       // a damaged picture: skip it
            return;
        }
        ui.Post(() =>
        {
            Volatile.Write(ref videoFramePending, 0);
            if (!ReferenceEquals(videoCancel, cancel))
            {
                bitmap.Dispose();
                return;
            }
            Bitmap? previous = VideoFrame;
            VideoFrame = bitmap;
            videoJpeg = jpeg;
            previous?.Dispose();
            VideoText = "Live video from " + address;
        });
    }

    /// <summary>The panel's "Keep picture": adds the picture on the screen to the files beside the output, where it
    /// can be saved.</summary>
    [RelayCommand]
    private void KeepVideoFrame()
    {
        if (videoJpeg is { } jpeg)
        {
            AddShown(ShownFile.Create($"video-{DateTime.Now:HHmmss}.jpg", jpeg));
        }
    }

    /// <summary>The panel's Close: stops reading the video. The script's video server keeps running.</summary>
    [RelayCommand]
    private void CloseVideo() => StopVideo();

    private void StopVideo()
    {
        videoCancel?.Cancel();
        videoCancel = null;
        HasVideo = false;
        VideoText = "";
        videoJpeg = null;
        Bitmap? previous = VideoFrame;
        VideoFrame = null;
        previous?.Dispose();
    }
}
