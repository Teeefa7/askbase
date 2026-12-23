using System.Text.RegularExpressions;

namespace AskBase.Api.Ingestion;

public record TextChunk(int Page, int Index, string Text);

/// <summary>
/// Splits page text into overlapping chunks on paragraph and sentence boundaries,
/// so each chunk is small enough to embed and still reads as a whole thought.
/// </summary>
public static partial class Chunker
{
    public static List<TextChunk> Split(IEnumerable<PageText> pages, int maxChars = 700, int overlapChars = 120)
    {
        var chunks = new List<TextChunk>();
        foreach (var page in pages)
        {
            var sentences = Sentences(page.Text);
            var current = "";
            foreach (var s in sentences)
            {
                if (current.Length > 0 && current.Length + s.Length + 1 > maxChars)
                {
                    chunks.Add(new TextChunk(page.Page, chunks.Count, current.Trim()));
                    current = Tail(current, overlapChars);
                }
                current += (current.Length > 0 ? " " : "") + s;
            }
            if (current.Trim().Length > 0) chunks.Add(new TextChunk(page.Page, chunks.Count, current.Trim()));
        }
        // Drop overlap-only leftovers that add nothing.
        return chunks.Where(c => c.Text.Length >= 40).Select((c, i) => c with { Index = i }).ToList();
    }

    private static IEnumerable<string> Sentences(string text)
    {
        foreach (var para in Paragraphs().Split(text.Replace("\r", "")))
        {
            var p = Spaces().Replace(para, " ").Trim();
            if (p.Length == 0) continue;
            foreach (var s in SentenceEnd().Split(p))
            {
                // Very long "sentences" (tables, lists without punctuation) are cut by length.
                for (var i = 0; i < s.Length; i += 600) yield return s.Substring(i, Math.Min(600, s.Length - i));
            }
        }
    }

    private static string Tail(string text, int chars)
    {
        if (text.Length <= chars) return text;
        var tail = text[^chars..];
        var space = tail.IndexOf(' ');
        return space > 0 ? tail[(space + 1)..] : tail;
    }

    [GeneratedRegex(@"\n\s*\n")] private static partial Regex Paragraphs();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"(?<=[.!?])\s+(?=[A-Z0-9""'(])")] private static partial Regex SentenceEnd();
}
