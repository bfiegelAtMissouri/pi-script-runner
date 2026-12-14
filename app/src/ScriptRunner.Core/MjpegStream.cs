using System.Text;

namespace ScriptRunner.Core;

/// <summary>
/// Reads MJPEG video, the format most Pi camera servers send (robot_api's start_video_stream() among them): one HTTP
/// response holding a JPEG picture after another, each with a few header lines before it. The pictures are found by
/// the Content-Length header when there is one, and otherwise by the JPEG start and end markers, so any boundary and
/// header layout works. A single JPEG (a snapshot address) is read as a video of one picture.
/// </summary>
public static class MjpegStream
{
    /// <summary>The largest picture read; a stream with more than this between pictures is not MJPEG.</summary>
    public const int DefaultMaxFrameBytes = 16 * 1024 * 1024;

    private static ReadOnlySpan<byte> StartOfImage => [0xFF, 0xD8, 0xFF];
    private static ReadOnlySpan<byte> EndOfImage => [0xFF, 0xD9];

    /// <summary>
    /// Requests the address and calls <paramref name="onFrame"/> with each JPEG picture as it arrives, until the
    /// server ends the response or <paramref name="token"/> is canceled.
    /// </summary>
    /// <exception cref="HttpRequestException">The server could not be reached or did not answer with success.</exception>
    /// <exception cref="InvalidDataException">The response is not MJPEG or JPEG.</exception>
    public static async Task ReadAsync(HttpClient http, Uri address, Action<byte[]> onFrame, CancellationToken token)
    {
        using HttpResponseMessage response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using Stream body = await response.Content.ReadAsStreamAsync(token);
        await ReadFramesAsync(body, onFrame, token);
    }

    /// <summary>Calls <paramref name="onFrame"/> with each JPEG picture in the stream, until it ends.</summary>
    public static async Task ReadFramesAsync(Stream stream, Action<byte[]> onFrame, CancellationToken token,
                                             int maxFrameBytes = DefaultMaxFrameBytes)
    {
        byte[] buffer = new byte[64 * 1024];
        int filled = 0;
        int endSearchFrom = -1;             // where to go on looking for the end marker of the picture begun at 0
        while (true)
        {
            // Take every whole picture in the buffer.
            while (TakeFrame(buffer, ref filled, ref endSearchFrom) is { } frame)
            {
                onFrame(frame);
            }
            if (buffer.Length == filled)
            {
                if (maxFrameBytes <= filled)
                {
                    throw new InvalidDataException("The response is not MJPEG video: no whole JPEG picture in " +
                                                   $"{maxFrameBytes / 1024} KB.");
                }
                Array.Resize(ref buffer, Math.Min(maxFrameBytes, 2 * buffer.Length));
            }
            int read = await stream.ReadAsync(buffer.AsMemory(filled), token);
            if (0 == read)
            {
                return;
            }
            filled += read;
        }
    }

    /// <summary>Removes the first whole picture from the buffer and returns it, or returns null if there is none yet.</summary>
    private static byte[]? TakeFrame(byte[] buffer, ref int filled, ref int endSearchFrom)
    {
        Span<byte> data = buffer.AsSpan(0, filled);
        int start = data.IndexOf(StartOfImage);
        if (start < 0)
        {
            // Keep the header lines (they may hold the Content-Length) and the last bytes, which may be the
            // beginning of a start marker.
            return null;
        }
        int? length = ContentLength(data[..start]);
        int end;
        if (length is { } declared && StartOfImage.Length < declared)
        {
            if (filled < start + declared)
            {
                return null;
            }
            end = start + declared;
        }
        else
        {
            int from = Math.Max(start + StartOfImage.Length, endSearchFrom);
            int found = data[from..].IndexOf(EndOfImage);
            if (found < 0)
            {
                endSearchFrom = Math.Max(from, filled - 1);      // the last byte may be the first half of the marker
                return null;
            }
            end = from + found + EndOfImage.Length;
        }
        byte[] frame = data[start..end].ToArray();
        data[end..].CopyTo(buffer);
        filled -= end;
        endSearchFrom = -1;
        return frame;
    }

    /// <summary>The Content-Length in the header lines before a picture, if they give one.</summary>
    private static int? ContentLength(ReadOnlySpan<byte> headers)
    {
        if (0 == headers.Length)
        {
            return null;
        }
        foreach (string line in Encoding.ASCII.GetString(headers).Split('\n'))
        {
            int colon = line.IndexOf(':');
            if (0 < colon && line[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(line[(colon + 1)..].Trim(), out int length) && 0 < length)
            {
                return length;
            }
        }
        return null;
    }

    /// <summary>
    /// The address of a video server on the robot: http://host:port/path. The path may have a query, as in
    /// "/?action=stream".
    /// </summary>
    public static Uri AddressOf(string host, int port, string path)
    {
        int query = path.IndexOf('?');
        var address = new UriBuilder(Uri.UriSchemeHttp, host.Trim(), port, query < 0 ? path : path[..query]);
        if (0 <= query)
        {
            address.Query = path[(query + 1)..];
        }
        return address.Uri;
    }
}
