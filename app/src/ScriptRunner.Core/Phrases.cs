using System.Text;
using System.Text.Json;

namespace ScriptRunner.Core;

/// <summary>
/// What to listen for, from runner_io's listen.start(): the phrases a recognizer can hear, the grammar that limits it
/// to them, and the phrases it cannot hear because one of their words is not in its vocabulary.
/// </summary>
public sealed class PhrasePlan
{
    private readonly Dictionary<string, string> byWords = new(StringComparer.Ordinal);
    private readonly int longestPhraseWords;

    /// <param name="phrases">The script's phrases, or null to hear any words.</param>
    /// <param name="knowsWord">Whether the recognizer's vocabulary has a word (lowercase).</param>
    /// <param name="unknownWord">The recognizer's word for "something else" (Vosk: "[unk]"), or null if it has none.</param>
    public PhrasePlan(IReadOnlyList<string>? phrases, Func<string, bool> knowsWord, string? unknownWord = "[unk]")
    {
        if (phrases is null)
        {
            return;
        }
        var problems = new List<string>();
        var grammar = new List<string>();
        foreach (string phrase in phrases)
        {
            string words = Normalize(phrase);
            if (0 == words.Length)
            {
                problems.Add($"\"{phrase}\" has no words to listen for");
                continue;
            }
            string[] unknown = words.Split(' ').Where(word => !knowsWord(word)).Distinct().ToArray();
            if (0 < unknown.Length)
            {
                string list = string.Join(", ", unknown.Select(word => $"\"{word}\""));
                string advice = unknown.Any(word => word.Any(char.IsDigit)) ? " (write numbers as words, such as \"three\")" : "";
                problems.Add($"\"{phrase}\" cannot be heard: the recognizer does not know {list}{advice}");
                continue;
            }
            if (byWords.TryAdd(words, phrase))
            {
                grammar.Add(words);
                longestPhraseWords = Math.Max(longestPhraseWords, words.Split(' ').Length);
            }
        }
        Problems = problems;
        if (0 < grammar.Count)
        {
            if (unknownWord is not null)
            {
                grammar.Add(unknownWord);       // everything else is heard as this and ignored
            }
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartArray();
                foreach (string item in grammar)
                {
                    writer.WriteStringValue(item);
                }
                writer.WriteEndArray();
            }
            GrammarJson = Encoding.UTF8.GetString(buffer.ToArray());
        }
    }

    /// <summary>True when the script asked for its own phrases (false: any words are heard).</summary>
    public bool HasPhrases => null != GrammarJson || 0 < Problems.Count;

    /// <summary>The recognizer's grammar (a JSON list of phrases), or null to hear any words.</summary>
    public string? GrammarJson { get; }

    /// <summary>Why phrases cannot be heard, one message each, for the user.</summary>
    public IReadOnlyList<string> Problems { get; } = Array.Empty<string>();

    /// <summary>True when there is something to listen for.</summary>
    public bool CanListen => !HasPhrases || null != GrammarJson;

    /// <summary>
    /// The phrases in what the recognizer heard, as the script wrote them. With phrases, one utterance can hold
    /// several ("stop stop"), and anything else in it is skipped; without, the words themselves.
    /// </summary>
    public IReadOnlyList<string> Match(string recognized)
    {
        string words = Normalize(recognized.Replace("[unk]", " ", StringComparison.Ordinal));
        if (0 == words.Length)
        {
            return Array.Empty<string>();
        }
        if (!HasPhrases)
        {
            return new[] { words };
        }
        string[] all = words.Split(' ');
        var found = new List<string>();
        for (int at = 0; at < all.Length;)
        {
            int matched = 0;
            for (int length = Math.Min(longestPhraseWords, all.Length - at); 0 < length && 0 == matched; --length)
            {
                if (byWords.TryGetValue(string.Join(' ', all, at, length), out string? phrase))
                {
                    found.Add(phrase);
                    matched = length;
                }
            }
            at += Math.Max(1, matched);
        }
        return found;
    }

    /// <summary>A phrase as a recognizer writes it: lowercase words separated by single spaces, no punctuation.</summary>
    public static string Normalize(string phrase)
    {
        var text = new StringBuilder(phrase.Length);
        foreach (char c in phrase.ToLowerInvariant())
        {
            text.Append(char.IsLetterOrDigit(c) || '\'' == c ? c : ' ');
        }
        return string.Join(' ', text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
