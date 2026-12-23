using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AskBase.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AskBase.Api.Ai;

/// <summary>One server-sent event for the chat UI: text delta, tool call, citations, data table, or done.</summary>
public record ChatEvent(string Type, object Data);

public partial class AssistantService(AppDbContext db, DocumentIndex index, IOptions<AiOptions> options, IServiceProvider sp, ILogger<AssistantService> log)
{
    private const string SystemPrompt = """
        You are AskBase, an assistant for the staff of Northwind Outfitters, an outdoor gear retailer.
        Today's date is {0:yyyy-MM-dd}.
        - For questions about policies, procedures, contracts or products, call search_documents first and answer only from the passages.
          Cite every fact with the passage number in square brackets, like [1] or [2][3].
        - For numbers about sales, revenue, orders, regions or products, call get_sales_summary or get_top_products. Never guess numbers.
        - If the documents and data don't contain the answer, say so plainly and suggest who might know.
        - Be concise: short paragraphs or bullet points. Use USD with thousands separators.
        """;

    public async IAsyncEnumerable<ChatEvent> AskAsync(int? conversationId, string question, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var convo = conversationId is { } id ? await db.Conversations.Include(c => c.Messages).FirstOrDefaultAsync(c => c.Id == id, ct) : null;
        if (convo is null)
        {
            convo = new Conversation { Title = question.Length > 60 ? question[..60] + "…" : question };
            db.Conversations.Add(convo);
            await db.SaveChangesAsync(ct);
        }
        yield return new ChatEvent("conversation", new { id = convo.Id, title = convo.Title });

        db.Messages.Add(new Message { ConversationId = convo.Id, Role = "user", Content = question });
        var tools = new AssistantTools(index, db);
        var answer = new StringBuilder();
        long? inTokens = null, outTokens = null;
        var model = options.Value.ChatEnabled ? options.Value.ChatModel : "none (offline mode)";

        var chat = sp.GetService<IChatClient>();
        if (chat is null)
        {
            // Offline mode: no model configured, so return the best passages as an extractive answer.
            var text = await OfflineAnswer(tools, question);
            foreach (var call in tools.Calls) yield return new ChatEvent("tool", call);
            answer.Append(text);
            yield return new ChatEvent("delta", new { text });
        }
        else
        {
            var messages = new List<ChatMessage> { new(ChatRole.System, string.Format(SystemPrompt, DateTime.UtcNow)) };
            messages.AddRange(convo.Messages.OrderBy(m => m.Id).TakeLast(10)
                .Select(m => new ChatMessage(m.Role == "user" ? ChatRole.User : ChatRole.Assistant, m.Content)));
            messages.Add(new ChatMessage(ChatRole.User, question));
            var chatOptions = new ChatOptions { Tools = tools.AsAITools(), Temperature = 0.2f };

            var seenCalls = 0;
            await foreach (var update in chat.GetStreamingResponseAsync(messages, chatOptions, ct))
            {
                while (seenCalls < tools.Calls.Count) yield return new ChatEvent("tool", tools.Calls[seenCalls++]);
                foreach (var usage in update.Contents.OfType<UsageContent>())
                {
                    inTokens = (inTokens ?? 0) + usage.Details.InputTokenCount;
                    outTokens = (outTokens ?? 0) + usage.Details.OutputTokenCount;
                }
                if (!string.IsNullOrEmpty(update.Text))
                {
                    answer.Append(update.Text);
                    yield return new ChatEvent("delta", new { text = update.Text });
                }
            }
            while (seenCalls < tools.Calls.Count) yield return new ChatEvent("tool", tools.Calls[seenCalls++]);
            if (answer.Length == 0)
            {
                // Some endpoints answer 200 with an empty body (wrong URL, proxy, blocked network). Say so instead of a blank bubble.
                const string empty = "The AI model returned an empty answer. Check `AI:Endpoint`, `AI:ApiKey` and `AI:ChatModel`, or set `AI:Provider` to `None` for offline mode.";
                log.LogWarning("Chat model {Model} returned no text", model);
                answer.Append(empty);
                yield return new ChatEvent("delta", new { text = empty });
            }
        }

        // Only show sources the answer actually cites (offline mode cites all it shows).
        var cited = CitationRef().Matches(answer.ToString()).Select(m => int.Parse(m.Groups[1].Value)).ToHashSet();
        var citations = tools.Citations.Where(c => cited.Contains(c.Ref)).ToList();
        if (citations.Count > 0) yield return new ChatEvent("citations", citations);
        foreach (var t in tools.Tables) yield return new ChatEvent("table", t);

        var meta = new { citations, tools = tools.Calls, tables = tools.Tables, model, ms = sw.ElapsedMilliseconds };
        var msg = new Message
        {
            ConversationId = convo.Id, Role = "assistant", Content = answer.ToString(), MetaJson = JsonSerializer.Serialize(meta, Json),
            InputTokens = (int?)inTokens, OutputTokens = (int?)outTokens,
        };
        db.Messages.Add(msg);
        await db.SaveChangesAsync(ct);
        log.LogInformation("Answered in {Ms} ms with {Tools} tool call(s), {In}/{Out} tokens", sw.ElapsedMilliseconds, tools.Calls.Count, inTokens, outTokens);
        yield return new ChatEvent("done", new { messageId = msg.Id, model, ms = sw.ElapsedMilliseconds, inputTokens = inTokens, outputTokens = outTokens });
    }

    /// <summary>
    /// Offline mode (no model configured): route the question with simple rules. Sales questions run the same
    /// read-only sales tools the model would call; everything else returns the best matching passages.
    /// </summary>
    internal static async Task<string> OfflineAnswer(AssistantTools tools, string question, DateTime? today = null)
    {
        var now = (today ?? DateTime.UtcNow).Date;
        var q = question.ToLowerInvariant();
        if (SalesIntent().IsMatch(q))
        {
            var (from, to, period) = PeriodFrom(q, now);
            if (TopProductsIntent().IsMatch(q))
            {
                var n = int.TryParse(Regex.Match(q, @"\b(\d{1,2})\b").Groups[1].Value, out var k) ? Math.Clamp(k, 1, 20) : 5;
                await tools.GetTopProductsAsync(from.ToString("yyyy-MM-dd"), to.ToString("yyyy-MM-dd"), n);
                var t = tools.Tables[^1];
                if (t.Rows.Count == 0) return $"There are no orders {period}.";
                var first = t.Rows[0];
                return $"Offline mode, so no AI wrote this: I ran `get_top_products` on the sales database for {period}.\n\n" +
                       $"**{first[0]}** earned the most, with {Usd(first[3])} from {first[2]:N0} units. The top {t.Rows.Count} are in the table below.";
            }
            var groupBy = q.Contains("region") ? "region" : q.Contains("categor") ? "category" : q.Contains("product") ? "product" : "month";
            await tools.GetSalesSummaryAsync(groupBy, from.ToString("yyyy-MM-dd"), to.ToString("yyyy-MM-dd"));
            var table = tools.Tables[^1];
            if (table.Rows.Count == 0) return $"There are no orders {period}.";
            var total = table.Rows.Sum(r => (decimal)r[3]!);
            var best = table.Rows.MaxBy(r => (decimal)r[3]!)!;
            var bestLabel = groupBy == "month" ? DateTime.ParseExact((string)best[0]!, "yyyy-MM", null).ToString("MMMM yyyy") : best[0];
            return $"Offline mode, so no AI wrote this: I ran `get_sales_summary` by {groupBy} on the sales database for {period}.\n\n" +
                   $"Revenue was **{Usd(total)}** in total. The highest {groupBy} was **{bestLabel}** with {Usd(best[3])}. The full breakdown is in the table below.";
        }

        var json = await tools.SearchDocumentsAsync(question, 3);
        if (tools.Citations.Count == 0)
            return "No AI model is configured, and no document passage matches that question. Try other words, or set `AI:Provider` to get generated answers.";
        // Quote the best passage in full, then point to at most one more from the same document.
        var hits = JsonDocument.Parse(json).RootElement.EnumerateArray().ToList();
        var top = hits[0];
        var doc = top.GetProperty("document").GetString();
        var sb = new StringBuilder("Offline mode, so no AI wrote this. The closest passage in your documents is:\n\n");
        sb.Append($"> {top.GetProperty("text").GetString()!.Trim()} [{top.GetProperty("ref").GetInt32()}]\n");
        var more = hits.Skip(1).FirstOrDefault(h => h.GetProperty("document").GetString() == doc);
        if (more.ValueKind == JsonValueKind.Object)
            sb.Append($"\nSee also {doc}, page {more.GetProperty("page").GetInt32()} [{more.GetProperty("ref").GetInt32()}].\n");
        return sb.ToString();
    }

    private static (DateTime From, DateTime To, string Period) PeriodFrom(string q, DateTime now)
    {
        var m = Regex.Match(q, @"last (\d{1,2}) months?");
        if (m.Success) { var n = int.Parse(m.Groups[1].Value); return (now.AddMonths(-n), now, $"the last {n} months"); }
        if (q.Contains("this year")) return (new DateTime(now.Year, 1, 1), now, $"{now.Year} so far");
        if (q.Contains("last year")) return (new DateTime(now.Year - 1, 1, 1), new DateTime(now.Year - 1, 12, 31), $"{now.Year - 1}");
        if (q.Contains("this month")) return (new DateTime(now.Year, now.Month, 1), now, "this month");
        return (now.AddMonths(-12), now, "the last 12 months");
    }

    private static string Usd(object? v) => Convert.ToDecimal(v).ToString("C0", System.Globalization.CultureInfo.GetCultureInfo("en-US"));

    [GeneratedRegex(@"\b(sales|revenue|orders?|sold|earned|earn|best[- ]?sell\w*|top \d* ?products?|regions?)\b")] private static partial Regex SalesIntent();
    [GeneratedRegex(@"\b(top|best|most)\b.*\bproducts?\b|\bproducts?\b.*\b(most|best)\b")] private static partial Regex TopProductsIntent();

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [GeneratedRegex(@"\[(\d{1,2})\]")] private static partial Regex CitationRef();
}
