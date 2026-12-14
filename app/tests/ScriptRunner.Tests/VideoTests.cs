using System.Net;
using System.Net.Sockets;
using System.Text;
using ScriptRunner.Core;
using Xunit;

namespace ScriptRunner.Tests;

/// <summary>runner_io's video(): the message, reading MJPEG pictures, and the address of the robot's video server.</summary>
public sealed class VideoTests
{
    /// <summary>A stand-in JPEG: the start and end markers around some bytes, with an end marker look-alike inside
    /// the header segment, which only a Content-Length can step over.</summary>
    private static byte[] Picture(byte fill, int size) =>
        new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }.Concat(Enumerable.Repeat(fill, size)).Concat(new byte[] { 0xFF, 0xD9 }).ToArray();

    /// <summary>What robot_api's start_video_stream() sends after the HTTP headers.</summary>
    private static byte[] RobotApiStream(params byte[][] pictures)
    {
        var stream = new MemoryStream();
        foreach (byte[] picture in pictures)
        {
            stream.Write(Encoding.ASCII.GetBytes($"--frame\r\nContent-Type: image/jpeg\r\nContent-Length: {picture.Length}\r\n\r\n"));
            stream.Write(picture);
            stream.Write("\r\n"u8);
        }
        return stream.ToArray();
    }

    /// <summary>Returns at most a few bytes per read, as a slow network does.</summary>
    private sealed class Trickle(byte[] data, int most) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) =>
            base.ReadAsync(buffer[..Math.Min(most, buffer.Length)], token);
    }

    private static async Task<List<byte[]>> FramesAsync(Stream stream, int maxFrameBytes = MjpegStream.DefaultMaxFrameBytes)
    {
        var frames = new List<byte[]>();
        await MjpegStream.ReadFramesAsync(stream, frames.Add, TestContext.Current.CancellationToken, maxFrameBytes);
        return frames;
    }

    [Fact]
    public void ReadsVideoMessages()
    {
        IReadOnlyList<OutputItem> items = new OutputParser().Feed(
            "@@runner video {\"port\": 8001, \"path\": \"/video\"}\n@@runner video {\"port\": 0, \"path\": \"/video\"}\n" +
            "@@runner video {\"port\": 8001, \"path\": \"video\"}\n@@runner video {\"port\": 8001}\n");
        Assert.Equal(new VideoItem(8001, "/video"), items[0]);
        Assert.All(items.Skip(1), item => Assert.IsType<TextItem>(item));     // not valid: shown as they are
    }

    [Fact]
    public async Task ReadsPicturesByTheirLength()
    {
        byte[] first = Picture(1, 3000);
        byte[] second = Picture(2, 70000);                  // larger than the first buffer
        first[100] = 0xFF;
        first[101] = 0xD9;                                  // an end marker look-alike inside the picture
        byte[] stream = RobotApiStream(first, second);

        List<byte[]> whole = await FramesAsync(new MemoryStream(stream));
        Assert.Equal(new[] { first, second }, whole);
        List<byte[]> trickled = await FramesAsync(new Trickle(stream, 7));
        Assert.Equal(new[] { first, second }, trickled);
    }

    [Fact]
    public async Task ReadsPicturesByTheirMarkersWithoutALength()
    {
        byte[] first = Picture(3, 500);
        byte[] second = Picture(4, 900);
        byte[] stream = Encoding.ASCII.GetBytes("--boundary\r\nContent-Type: image/jpeg\r\n\r\n").Concat(first)
            .Concat(Encoding.ASCII.GetBytes("\r\n--boundary\r\n\r\n")).Concat(second).ToArray();
        Assert.Equal(new[] { first, second }, await FramesAsync(new Trickle(stream, 3)));

        // A single JPEG, as a snapshot address sends, is a video of one picture.
        Assert.Equal(new[] { first }, await FramesAsync(new MemoryStream(first)));
    }

    [Fact]
    public async Task SaysWhenTheResponseIsNotVideo()
    {
        byte[] page = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("<p>not a video</p>\n", 20000)));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => FramesAsync(new MemoryStream(page), 256 * 1024));
        Assert.Contains("not MJPEG", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MakesTheAddressOfTheRobotsServer()
    {
        Assert.Equal("http://robot7.local:8001/video", MjpegStream.AddressOf(" robot7.local ", 8001, "/video").ToString());
        Assert.Equal("http://192.168.1.20:8080/?action=stream",
                     MjpegStream.AddressOf("192.168.1.20", 8080, "/?action=stream").ToString());
        Assert.Equal("http://[fe80::1]:8001/video", MjpegStream.AddressOf("fe80::1", 8001, "/video").ToString());
    }

    [Fact]
    public async Task ReadsVideoFromAServer()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        byte[] first = Picture(5, 2000);
        byte[] second = Picture(6, 4000);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Task serve = Task.Run(async () =>
        {
            using TcpClient client = await listener.AcceptTcpClientAsync(token);
            await using NetworkStream stream = client.GetStream();
            var request = new StringBuilder();
            byte[] buffer = new byte[1024];
            while (!request.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
            {
                request.Append(Encoding.ASCII.GetString(buffer, 0, await stream.ReadAsync(buffer, token)));
            }
            Assert.StartsWith("GET /video HTTP/1.1", request.ToString(), StringComparison.Ordinal);
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                "HTTP/1.0 200 OK\r\nContent-Type: multipart/x-mixed-replace; boundary=frame\r\nCache-Control: no-store\r\n\r\n"), token);
            await stream.WriteAsync(RobotApiStream(first, second), token);
        }, token);

        using var http = new HttpClient();
        var frames = new List<byte[]>();
        await MjpegStream.ReadAsync(http, MjpegStream.AddressOf("127.0.0.1", port, "/video"), frames.Add, token);
        await serve;
        Assert.Equal(new[] { first, second }, frames);
    }

    [Fact]
    public async Task SaysWhenNothingServesTheVideo()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();                                    // a port with nothing listening
        using var http = new HttpClient();
        await Assert.ThrowsAsync<HttpRequestException>(() => MjpegStream.ReadAsync(
            http, MjpegStream.AddressOf("127.0.0.1", port, "/video"), _ => { }, TestContext.Current.CancellationToken));
    }
}
