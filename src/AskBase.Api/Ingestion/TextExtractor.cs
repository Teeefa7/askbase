using System.Text;
using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig;

namespace AskBase.Api.Ingestion;

public record PageText(int Page, string Text);

/// <summary>Turns an uploaded file into page-numbered text. PDF keeps real page numbers; DOCX/TXT/MD count as page 1.</summary>
public static partial class TextExtractor
{
    public static readonly string[] Supported = [".pdf", ".docx", ".txt", ".md"];

    public static IReadOnlyList<PageText> Extract(Stream file, string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".pdf" => Pdf(file),
            ".docx" => [new PageText(1, Docx(file))],
            ".txt" or ".md" => [new PageText(1, new StreamReader(file, Encoding.UTF8).ReadToEnd())],
            _ => throw new NotSupportedException($"File type {ext} is not supported."),
        };
    }

    private static List<PageText> Pdf(Stream file)
    {
        using var ms = new MemoryStream();
        file.CopyTo(ms);
        using var pdf = PdfDocument.Open(ms.ToArray());
        var pages = new List<PageText>();
        foreach (var page in pdf.GetPages())
        {
            // Rebuild lines from words so headings and paragraphs keep their breaks.
            var lines = page.GetWords()
                .GroupBy(w => Math.Round(w.BoundingBox.Bottom / 3))
                .OrderByDescending(g => g.Key)
                .Select(g => string.Join(' ', g.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text)));
            // Skip running headers/footers such as "Company · Title · page 3".
            pages.Add(new PageText(page.Number, string.Join('\n', lines.Where(l => !Footer().IsMatch(l)))));
        }
        return pages;
    }

    private static string Docx(Stream file)
    {
        using var ms = new MemoryStream();
        file.CopyTo(ms);
        using var doc = WordprocessingDocument.Open(ms, false);
        var body = doc.MainDocumentPart?.Document?.Body;
        if (body is null) return "";
        return string.Join('\n', body.Descendants<DocumentFormat.OpenXml.Wordprocessing.Paragraph>().Select(p => p.InnerText));
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"·\s*page\s+\d+\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex Footer();
}
