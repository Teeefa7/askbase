using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using AskBase.Api.Ingestion;

namespace AskBase.Tests;

public class IngestionTests(OfflineApp app) : IClassFixture<OfflineApp>
{
    private static string SamplesDir => Path.Combine(AppContext.BaseDirectory, "samples");

    [Fact]
    public void Pdf_text_keeps_page_numbers_and_drops_footers()
    {
        using var s = File.OpenRead(Path.Combine(SamplesDir, "Employee Handbook 2026.pdf"));
        var pages = TextExtractor.Extract(s, "Employee Handbook 2026.pdf");

        Assert.True(pages.Count >= 2);
        Assert.Equal(Enumerable.Range(1, pages.Count), pages.Select(p => p.Page));
        Assert.Contains(pages, p => p.Text.Contains("25 days of paid annual leave"));
        Assert.DoesNotContain(pages, p => p.Text.Contains("· page 1"));
    }

    [Fact]
    public void Docx_text_is_extracted()
    {
        using var s = File.OpenRead(Path.Combine(SamplesDir, "Shipping and Delivery SLA.docx"));
        var text = TextExtractor.Extract(s, "x.docx").Single().Text;
        Assert.Contains("Next-day delivery", text);
    }

    [Fact]
    public void Chunker_overlaps_neighbours_and_respects_the_size_limit()
    {
        var text = string.Join(" ", Enumerable.Range(1, 120).Select(i => $"Sentence number {i} explains one rule of the policy."));
        var chunks = Chunker.Split([new PageText(3, text)], maxChars: 400, overlapChars: 80);

        Assert.True(chunks.Count > 5);
        Assert.All(chunks, c => Assert.True(c.Text.Length <= 400 + 60));
        Assert.All(chunks, c => Assert.Equal(3, c.Page));
        // The end of each chunk is repeated at the start of the next, so no fact is cut in half.
        var tailOfFirst = string.Join(' ', chunks[0].Text.Split(' ')[^5..]);
        Assert.Contains(tailOfFirst, chunks[1].Text[..Math.Min(140, chunks[1].Text.Length)]);
    }

    [Fact]
    public async Task Upload_indexes_a_text_file_and_search_finds_it()
    {
        var c = app.CreateClient();
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes("Parking policy. Staff can park in level B2 of the garage. Visitors park on level B1 and must register at reception."));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        form.Add(file, "file", "parking-policy.txt");

        var res = await c.PostAsync("/api/documents", form);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);

        var hits = await c.GetFromJsonAsync<List<Hit>>("/api/search?q=where%20do%20visitors%20park");
        Assert.Equal("parking policy", hits![0].DocumentTitle);
    }

    [Fact]
    public async Task Unsupported_files_are_rejected()
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent([1, 2, 3]), "file", "virus.exe" } };
        var res = await app.CreateClient().PostAsync("/api/documents", form);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Hybrid_search_ranks_the_right_policy_passage_first()
    {
        var hits = await app.CreateClient().GetFromJsonAsync<List<Hit>>("/api/search?q=who%20approves%20a%20refund%20over%20500%20dollars");
        Assert.Equal("Returns and Refunds Policy", hits![0].DocumentTitle);
        Assert.Contains("team lead", hits[0].Text);
    }

    private record Hit(int ChunkId, string DocumentTitle, int Page, string Text, float Score);
}
