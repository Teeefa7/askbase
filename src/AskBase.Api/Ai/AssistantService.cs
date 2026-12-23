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
            var text = await ExtractiveAnswer(tools, question);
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

    private static async Task<string> ExtractiveAnswer(AssistantTools tools, string question)
    {
        await tools.SearchDocumentsAsync(question, 3);
        if (tools.Citations.Count == 0)
            return "No AI model is configured, and no document passage matches that question. Set `AI:Provider` to get generated answers.";
        var sb = new StringBuilder("No AI model is configured, so here are the most relevant passages from your documents:\n\n");
        foreach (var c in tools.Citations)
            sb.Append($"- **{c.Document}, page {c.Page}:** {c.Snippet} [{c.Ref}]\n");
        return sb.ToString();
    }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [GeneratedRegex(@"\[(\d{1,2})\]")] private static partial Regex CitationRef();
}
