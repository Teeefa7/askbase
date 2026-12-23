using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AskBase.Api.Ai;
using AskBase.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AskBase.Tests;

public class ChatTests(ScriptedAiApp app) : IClassFixture<ScriptedAiApp>
{
    [Fact]
    public async Task Answer_streams_with_tool_call_and_only_the_cited_source()
    {
        var events = await Sse.PostAsync(app.CreateClient(), "Who approves a refund of $1,200?");

        Assert.Equal("conversation", events[0].Type);
        var tool = events.Single(e => e.Type == "tool");
        Assert.Equal("search_documents", tool.Data.GetProperty("name").GetString());
        var text = string.Concat(events.Where(e => e.Type == "delta").Select(e => e.Data.GetProperty("text").GetString()));
        Assert.Contains("[1]", text);

        var citations = events.Single(e => e.Type == "citations").Data.EnumerateArray().ToList();
        Assert.Single(citations); // three passages were found, but the answer cited only [1]
        Assert.Equal("Returns and Refunds Policy", citations[0].GetProperty("document").GetString());

        var done = events.Last();
        Assert.Equal("done", done.Type);
        Assert.Equal(120, done.Data.GetProperty("inputTokens").GetInt32());
    }

    [Fact]
    public async Task Sales_questions_use_the_data_tool_and_return_a_table_matching_the_database()
    {
        var events = await Sse.PostAsync(app.CreateClient(), "Show sales by region");

        Assert.Equal("get_sales_summary", events.Single(e => e.Type == "tool").Data.GetProperty("name").GetString());
        var table = events.Single(e => e.Type == "table").Data;
        var rows = table.GetProperty("rows").EnumerateArray().ToList();
        var tableTotal = rows.Sum(r => r[3].GetDecimal());

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var dbTotal = (await db.SalesOrders.Where(o => !o.Returned).Select(o => o.Amount).ToListAsync()).Sum();
        Assert.Equal(Math.Round(dbTotal, 2), tableTotal);
        Assert.Equal("North America", rows[0][0].GetString());
    }

    [Fact]
    public async Task Conversation_is_saved_with_sources_and_can_continue()
    {
        var c = app.CreateClient();
        var first = await Sse.PostAsync(c, "Who approves a refund of $1,200?");
        var id = first[0].Data.GetProperty("id").GetInt32();

        await c.PostAsync("/api/chat", Sse.JsonContent(new { question = "And over $2,000?", conversationId = id }));
        var convo = await c.GetFromJsonAsync<JsonElement>($"/api/conversations/{id}");

        var messages = convo.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(4, messages.Count);
        Assert.Equal("Returns and Refunds Policy", messages[1].GetProperty("meta").GetProperty("citations")[0].GetProperty("document").GetString());
    }

    [Fact]
    public async Task Empty_question_is_rejected()
    {
        var res = await app.CreateClient().PostAsync("/api/chat", Sse.JsonContent(new { question = " " }));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }
}

public class OfflineModeTests(OfflineApp app) : IClassFixture<OfflineApp>
{
    [Fact]
    public async Task Without_a_model_the_answer_is_the_best_passages_with_sources()
    {
        var events = await Sse.PostAsync(app.CreateClient(), "Who approves a refund over $500?");
        var text = string.Concat(events.Where(e => e.Type == "delta").Select(e => e.Data.GetProperty("text").GetString()));

        Assert.StartsWith("Offline mode", text);
        Assert.NotEmpty(events.Single(e => e.Type == "citations").Data.EnumerateArray());
        var status = await app.CreateClient().GetFromJsonAsync<JsonElement>("/api/status");
        Assert.Equal("offline", status.GetProperty("mode").GetString());
        Assert.Equal(LocalEmbeddingGenerator.ModelId, status.GetProperty("embeddingModel").GetString());
    }

    [Fact]
    public async Task Sales_questions_run_the_sales_tools_offline()
    {
        var events = await Sse.PostAsync(app.CreateClient(), "What were our sales by region over the last 6 months?");
        var text = string.Concat(events.Where(e => e.Type == "delta").Select(e => e.Data.GetProperty("text").GetString()));

        Assert.Contains("get_sales_summary", text);
        Assert.Equal("get_sales_summary", events.First(e => e.Type == "tool").Data.GetProperty("name").GetString());
        var table = events.Single(e => e.Type == "table").Data;
        Assert.Equal("Region", table.GetProperty("columns")[0].GetString());
        Assert.True(table.GetProperty("rows").GetArrayLength() > 1);
    }

    [Fact]
    public async Task Top_products_question_returns_the_requested_count()
    {
        var events = await Sse.PostAsync(app.CreateClient(), "Which 3 products earned the most this year?");
        var table = events.Single(e => e.Type == "table").Data;
        Assert.Equal("Product", table.GetProperty("columns")[0].GetString());
        Assert.Equal(3, table.GetProperty("rows").GetArrayLength());
    }
}
