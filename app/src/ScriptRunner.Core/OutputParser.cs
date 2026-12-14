using System.Text;
using System.Text.Json;

namespace ScriptRunner.Core;

/// <summary>An item found in a script's output.</summary>
public abstract record OutputItem;

/// <summary>Text to display.</summary>
public sealed record TextItem(string Text) : OutputItem;

/// <summary>runner_io.say(): text to speak.</summary>
public sealed record SayItem(string Text) : OutputItem;

/// <summary>runner_io.play(): a sound file to play.</summary>
public sealed record PlayItem(string FileName) : OutputItem;

/// <summary>runner_io.show(): a file to display and keep.</summary>
public sealed record ShowItem(string FileName) : OutputItem;

/// <summary>runner_io.plot(): named numbers to add to the live graph, in the order the script gave them.</summary>
public sealed record PlotItem(IReadOnlyList<KeyValuePair<string, double>> Values) : OutputItem;

/// <summary>runner_io's draw object: a change to the drawing.</summary>
public sealed record DrawItem(DrawCommand Command) : OutputItem;

/// <summary>runner_io's listen.start(): the phrases to listen for, or null to hear any words.</summary>
public sealed record ListenItem(IReadOnlyList<string>? Phrases) : OutputItem;

/// <summary>runner_io's listen.stop().</summary>
public sealed record ListenStopItem : OutputItem;

/// <summary>runner_io.video(): live video to show from a server the script started on the robot.</summary>
public sealed record VideoItem(int Port, string Path) : OutputItem;

/// <summary>runner_io.remote_execute(): a request to call a local function, as JSON.</summary>
public sealed record CallItem(string RequestJson) : OutputItem;

/// <summary>
/// Splits a script's output into text to display and runner_io messages (lines starting with
/// <see cref="Protocol.Tag"/>). Output arrives in arbitrary chunks, so complete lines are returned by
/// <see cref="Feed"/>, and the unfinished last line (for example an input() prompt) is available as
/// <see cref="LiveText"/> to show until it is finished. Not thread-safe.
/// </summary>
public sealed class OutputParser
{
    private readonly StringBuilder pending = new();

    /// <summary>The unfinished last line, minus any part that may turn out to be a runner_io tag.</summary>
    public string LiveText
    {
        get
        {
            string text = TerminalText.Render(pending.ToString());
            int at = text.IndexOf('@');
            if (0 <= at)
            {
                string tail = text[at..];
                if (Protocol.Tag.StartsWith(tail, StringComparison.Ordinal) ||
                    tail.StartsWith(Protocol.Tag, StringComparison.Ordinal))
                {
                    return text[..at];
                }
            }
            return text;
        }
    }

    /// <summary>Adds output and returns the items from every line it completes.</summary>
    public IReadOnlyList<OutputItem> Feed(string chunk)
    {
        var items = new List<OutputItem>();
        pending.Append(chunk);
        string text = pending.ToString();
        int start = 0;
        int newline;
        while (0 <= (newline = text.IndexOf('\n', start)))
        {
            ParseLine(text[start..newline], items);
            start = newline + 1;
        }
        pending.Remove(0, start);
        return items;
    }

    /// <summary>Ends the unfinished line, for example when the script exits.</summary>
    public IReadOnlyList<OutputItem> Flush()
    {
        var items = new List<OutputItem>();
        if (0 < pending.Length)
        {
            string line = pending.ToString();
            pending.Clear();
            ParseLine(line, items);
        }
        return items;
    }

    /// <summary>
    /// Returns the unfinished line as text without ending it, so typed input that follows stays on the same
    /// line as its prompt. Returns null when there is nothing to commit or the line may be a tag.
    /// </summary>
    public TextItem? CommitPartial()
    {
        string text = TerminalText.Render(pending.ToString());
        if (0 == text.Length || text.Contains('@'))
        {
            return null;
        }
        pending.Clear();
        return new TextItem(text);
    }

    /// <summary>A plot message's values ({"name": number, ...}), or null if it is not one.</summary>
    private static PlotItem? ReadPlot(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (JsonValueKind.Object != document.RootElement.ValueKind)
            {
                return null;
            }
            var values = new List<KeyValuePair<string, double>>();
            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                if (JsonValueKind.Number == property.Value.ValueKind)
                {
                    values.Add(new(property.Name, property.Value.GetDouble()));
                }
            }
            return 0 < values.Count ? new PlotItem(values) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// When true, a line that is only a tuple of numbers, such as "(1.5, 20, -3)", is also added to the graph, as Mu
    /// Editor's plotter does (CircuitPython guides print values this way). The numbers are named "value 1", "value 2".
    /// </summary>
    public bool PlotTuples { get; init; }

    private void ParseLine(string line, List<OutputItem> items)
    {
        line = TerminalText.Render(line.TrimEnd('\r'));    // terminals end lines with \r\n, and may redraw them
        int at = line.IndexOf(Protocol.Tag, StringComparison.Ordinal);
        if (at < 0)
        {
            items.Add(new TextItem(line + "\n"));
            if (PlotTuples && ReadTuple(line) is { } tuple)
            {
                items.Add(tuple);
            }
            return;
        }
        if (0 < at)
        {
            items.Add(new TextItem(line[..at] + "\n"));
        }
        string rest = line[(at + Protocol.Tag.Length)..];
        int space = rest.IndexOf(' ');
        string kind = space < 0 ? rest : rest[..space];
        string value = space < 0 ? "" : rest[(space + 1)..];
        switch (kind)
        {
            case "say":
                items.Add(new SayItem(value));
                break;
            case "play":
                items.Add(new PlayItem(value));
                break;
            case "show":
                items.Add(new ShowItem(value));
                break;
            case "call":
                items.Add(new CallItem(value));
                break;
            case "plot" when ReadPlot(value) is { } plot:
                items.Add(plot);
                break;
            case "draw" when DrawCommand.Parse(value) is { } command:
                items.Add(new DrawItem(command));
                break;
            case "listen" when ReadListen(value) is { } listen:
                items.Add(listen);
                break;
            case "video" when ReadVideo(value) is { } video:
                items.Add(video);
                break;
            case "listen-stop":
                items.Add(new ListenStopItem());
                break;
            case "reply":
            case "reply-file":
            case "heard":
                break;                          // sent to the script, and echoed by some terminals: not shown
            default:
                items.Add(new TextItem(line + "\n"));
                break;
        }
    }

    /// <summary>A line such as "(1.5, 20, -3)" as values named "value 1", "value 2", ..., or null.</summary>
    internal static PlotItem? ReadTuple(string line)
    {
        string text = line.Trim();
        if (text.Length < 3 || '(' != text[0] || ')' != text[^1])
        {
            return null;
        }
        string[] parts = text[1..^1].Split(',');
        if (1 < parts.Length && 0 == parts[^1].Trim().Length)
        {
            parts = parts[..^1];                // a one-value tuple: "(5,)"
        }
        var values = new List<KeyValuePair<string, double>>();
        foreach (string part in parts)
        {
            if (!double.TryParse(part.Trim(), System.Globalization.NumberStyles.Float,
                                 System.Globalization.CultureInfo.InvariantCulture, out double value) ||
                !double.IsFinite(value))
            {
                return null;
            }
            values.Add(new($"value {values.Count + 1}", value));
        }
        return new PlotItem(values);
    }

    /// <summary>A video message's port and path ({"port": 8001, "path": "/video"}), or null when it is not valid.</summary>
    private static VideoItem? ReadVideo(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (JsonValueKind.Object != root.ValueKind ||
                !root.TryGetProperty("port", out JsonElement port) || JsonValueKind.Number != port.ValueKind ||
                !port.TryGetInt32(out int number) || number < 1 || 65535 < number ||
                !root.TryGetProperty("path", out JsonElement path) || JsonValueKind.String != path.ValueKind ||
                path.GetString() is not { } text || !text.StartsWith('/'))
            {
                return null;
            }
            return new VideoItem(number, text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A listen message's phrases (null for any words), or null when it is not a valid message.</summary>
    private static ListenItem? ReadListen(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (JsonValueKind.Object != document.RootElement.ValueKind ||
                !document.RootElement.TryGetProperty("phrases", out JsonElement phrases))
            {
                return null;
            }
            if (JsonValueKind.Null == phrases.ValueKind)
            {
                return new ListenItem(null);
            }
            if (JsonValueKind.Array != phrases.ValueKind || 0 == phrases.GetArrayLength() ||
                phrases.EnumerateArray().Any(phrase => JsonValueKind.String != phrase.ValueKind))
            {
                return null;
            }
            return new ListenItem(phrases.EnumerateArray().Select(phrase => phrase.GetString()!).ToList());
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
