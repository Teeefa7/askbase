using System.Text.Json;
using AskBase.Api.Ai;
using AskBase.Api.Data;
using AskBase.Api.Ingestion;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AskBase.Api.Endpoints;

public record AskRequest(string Question, int? ConversationId);

public static class Endpoints
{
    public static void MapAskBaseEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // Streams the answer as server-sent events: conversation, tool, delta, citations, table, done.
        api.MapPost("/chat", async (AskRequest req, AssistantService assistant, HttpContext http, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Question) || req.Question.Length > 2000)
            {
                http.Response.StatusCode = 400;
                await http.Response.WriteAsJsonAsync(new { error = "Ask a question of up to 2,000 characters." }, ct);
                return;
            }
            http.Response.Headers.ContentType = "text/event-stream";
            http.Response.Headers.CacheControl = "no-cache";
            await foreach (var e in assistant.AskAsync(req.ConversationId, req.Question.Trim(), ct))
            {
                await http.Response.WriteAsync($"event: {e.Type}\ndata: {JsonSerializer.Serialize(e.Data, AssistantService.Json)}\n\n", ct);
                await http.Response.Body.FlushAsync(ct);
            }
        }).WithTags("Chat").WithSummary("Ask a question (server-sent events)");

        api.MapGet("/conversations", async (AppDbContext db) =>
            await db.Conversations.OrderByDescending(c => c.Id).Take(30)
                .Select(c => new { c.Id, c.Title, c.CreatedAt, Messages = c.Messages.Count }).ToListAsync()).WithTags("Chat");

        api.MapGet("/conversations/{id:int}", async (int id, AppDbContext db) =>
        {
            var c = await db.Conversations.Include(x => x.Messages).FirstOrDefaultAsync(x => x.Id == id);
            if (c is null) return Results.NotFound();
            return Results.Ok(new
            {
                c.Id, c.Title,
                Messages = c.Messages.OrderBy(m => m.Id).Select(m => new
                {
                    m.Id, m.Role, m.Content, Meta = m.MetaJson is null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(m.MetaJson), m.CreatedAt,
                }),
            });
        }).WithTags("Chat");

        api.MapDelete("/conversations/{id:int}", async (int id, AppDbContext db) =>
        {
            await db.Messages.Where(m => m.ConversationId == id).ExecuteDeleteAsync();
            return await db.Conversations.Where(c => c.Id == id).ExecuteDeleteAsync() > 0 ? Results.NoContent() : Results.NotFound();
        }).WithTags("Chat");

        api.MapGet("/documents", async (AppDbContext db) =>
            await db.Documents.OrderByDescending(d => d.UploadedAt)
                .Select(d => new { d.Id, d.Title, d.FileName, d.ContentType, d.SizeBytes, d.Pages, d.ChunkCount, d.EmbeddingModel, d.UploadedAt }).ToListAsync())
            .WithTags("Documents");

        api.MapPost("/documents", async (IFormFile file, DocumentIndex index, CancellationToken ct) =>
        {
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!TextExtractor.Supported.Contains(ext))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["file"] = [$"Use one of: {string.Join(", ", TextExtractor.Supported)}"] });
            if (file.Length is 0 or > DocumentIndex.MaxBytes)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["file"] = ["Files must be between 1 byte and 10 MB."] });
            await using var s = file.OpenReadStream();
            using var ms = new MemoryStream();
            await s.CopyToAsync(ms, ct);
            ms.Position = 0;
            try
            {
                var doc = await index.IngestAsync(ms, Path.GetFileName(file.FileName), ct: ct);
                return Results.Created($"/api/documents/{doc.Id}", new { doc.Id, doc.Title, doc.Pages, doc.ChunkCount });
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["file"] = [ex.Message] });
            }
        }).DisableAntiforgery().WithTags("Documents").WithSummary("Upload and index a PDF, DOCX, TXT or MD file");

        api.MapGet("/documents/{id:int}/chunks", async (int id, AppDbContext db) =>
            await db.Chunks.Where(c => c.DocumentId == id).OrderBy(c => c.Index).Select(c => new { c.Id, c.Page, c.Index, c.Text }).ToListAsync())
            .WithTags("Documents");

        api.MapGet("/chunks/{id:int}", async (int id, AppDbContext db) =>
            await db.Chunks.Where(c => c.Id == id).Select(c => new { c.Id, c.DocumentId, Document = c.Document!.Title, c.Page, c.Text }).FirstOrDefaultAsync()
                is { } chunk ? Results.Ok(chunk) : Results.NotFound()).WithTags("Documents");

        api.MapDelete("/documents/{id:int}", async (int id, AppDbContext db) =>
        {
            await db.Chunks.Where(c => c.DocumentId == id).ExecuteDeleteAsync();
            return await db.Documents.Where(d => d.Id == id).ExecuteDeleteAsync() > 0 ? Results.NoContent() : Results.NotFound();
        }).WithTags("Documents");

        api.MapPost("/documents/reindex", async (DocumentIndex index, CancellationToken ct) => Results.Ok(new { chunks = await index.ReindexAllAsync(ct) }))
            .WithTags("Documents").WithSummary("Re-embed all chunks with the current embedding model");

        api.MapGet("/search", async (string q, DocumentIndex index) => await index.SearchAsync(q, 8)).WithTags("Documents");

        api.MapGet("/status", async (AppDbContext db, IOptions<AiOptions> ai) => new
        {
            mode = ai.Value.ChatEnabled ? "ai" : "offline",
            provider = ai.Value.Provider,
            chatModel = ai.Value.ChatEnabled ? ai.Value.ChatModel : null,
            embeddingModel = string.IsNullOrEmpty(ai.Value.EmbeddingModel) ? LocalEmbeddingGenerator.ModelId : ai.Value.EmbeddingModel,
            documents = await db.Documents.CountAsync(),
            chunks = await db.Chunks.CountAsync(),
            orders = await db.SalesOrders.CountAsync(),
            questions = await db.Messages.CountAsync(m => m.Role == "user"),
            tokens = await db.Messages.SumAsync(m => (m.InputTokens ?? 0) + (m.OutputTokens ?? 0)),
        }).WithTags("Status");

        api.MapGet("/sales/overview", async (AppDbContext db) =>
        {
            var since = DateTime.UtcNow.Date.AddMonths(-12);
            var rows = await db.SalesOrders.Where(o => o.OrderDate >= since && !o.Returned).Select(o => new { o.OrderDate, o.Amount, o.Region }).ToListAsync();
            return new
            {
                revenue12m = rows.Sum(r => r.Amount),
                orders12m = rows.Count,
                byMonth = rows.GroupBy(r => r.OrderDate.ToString("yyyy-MM")).OrderBy(g => g.Key).Select(g => new { month = g.Key, revenue = g.Sum(x => x.Amount) }),
                byRegion = rows.GroupBy(r => r.Region).Select(g => new { region = g.Key, revenue = g.Sum(x => x.Amount) }).OrderByDescending(x => x.revenue),
            };
        }).WithTags("Status");
    }
}
