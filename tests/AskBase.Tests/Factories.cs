using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace AskBase.Tests;

/// <summary>The real app on a temporary SQLite file, seeded with the sample documents and sales data, no AI model.</summary>
public class OfflineApp : WebApplicationFactory<Program>
{
    private readonly string _db = Path.Combine(Path.GetTempPath(), $"askbase-test-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Sqlite", $"Data Source={_db}");
        builder.UseSetting("AI:Provider", "None");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_db); } catch (IOException) { }
    }
}

/// <summary>Same app with a scripted chat model that calls tools, to test tool calling and citations without an API key.</summary>
public class ScriptedAiApp : OfflineApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(s => s.AddChatClient(new ScriptedChatClient()).UseFunctionInvocation());
    }
}

/// <summary>
/// Plays the model's part: first asks for a tool (documents or sales, by keyword), then answers from the tool result,
/// citing passage [1]. The real function-invocation pipeline runs the tools in between.
/// </summary>
public class ScriptedChatClient : IChatClient
{
    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var list = messages.ToList();
        var result = list.SelectMany(m => m.Contents).OfType<FunctionResultContent>().LastOrDefault();
        var question = list.Last(m => m.Role == ChatRole.User).Text;
        await Task.Yield();
        if (result is null)
        {
            var call = question.Contains("sales", StringComparison.OrdinalIgnoreCase)
                ? new FunctionCallContent("c1", "get_sales_summary", new Dictionary<string, object?> { ["groupBy"] = "region", ["from"] = "2000-01-01", ["to"] = "2100-01-01" })
                : new FunctionCallContent("c1", "search_documents", new Dictionary<string, object?> { ["query"] = question, ["top"] = 3 });
            yield return new ChatResponseUpdate(ChatRole.Assistant, [call]);
            yield break;
        }
        var text = result.Result?.ToString() ?? "";
        var answer = text.Contains("revenue_usd") ? "North America has the highest revenue." : "Team leads approve refunds between $500 and $2,000 [1].";
        foreach (var word in answer.Split(' ')) yield return new ChatResponseUpdate(ChatRole.Assistant, word + " ");
        yield return new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = 120, OutputTokenCount = 12 })]);
    }

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default) =>
        await GetStreamingResponseAsync(messages, options, ct).ToChatResponseAsync(ct);

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}

public static class Sse
{
    public record Event(string Type, JsonElement Data);

    public static async Task<List<Event>> PostAsync(HttpClient c, string question)
    {
        var res = await c.PostAsync("/api/chat", JsonContent(new { question }));
        res.EnsureSuccessStatusCode();
        Assert.Equal("text/event-stream", res.Content.Headers.ContentType?.MediaType);
        var events = new List<Event>();
        foreach (var block in (await res.Content.ReadAsStringAsync()).Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var lines = block.Split('\n');
            var type = lines.First(l => l.StartsWith("event: "))[7..];
            var data = JsonDocument.Parse(lines.First(l => l.StartsWith("data: "))[6..]).RootElement.Clone();
            events.Add(new Event(type, data));
        }
        return events;
    }

    public static StringContent JsonContent(object o) => new(JsonSerializer.Serialize(o), System.Text.Encoding.UTF8, "application/json");
}
