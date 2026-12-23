using System.ComponentModel;
using System.Text.Json;
using AskBase.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace AskBase.Api.Ai;

public record Citation(int Ref, int ChunkId, int DocumentId, string Document, int Page, string Snippet);
public record ToolCallInfo(string Name, string Arguments, int Rows);
public record DataTable(string Title, string[] Columns, List<object?[]> Rows, string? Chart);

/// <summary>
/// The functions the model may call. All are read-only and parameterized: the model never writes SQL,
/// so it can't reach tables or rows it shouldn't. Every call is logged for the UI.
/// </summary>
public class AssistantTools(DocumentIndex index, AppDbContext db)
{
    public List<Citation> Citations { get; } = [];
    public List<ToolCallInfo> Calls { get; } = [];
    public List<DataTable> Tables { get; } = [];

    public IList<AITool> AsAITools() =>
    [
        AIFunctionFactory.Create(SearchDocumentsAsync, "search_documents"),
        AIFunctionFactory.Create(GetSalesSummaryAsync, "get_sales_summary"),
        AIFunctionFactory.Create(GetTopProductsAsync, "get_top_products"),
    ];

    [Description("Search the company's uploaded documents (policies, handbooks, contracts, FAQs). Returns numbered passages; cite them as [n].")]
    public async Task<string> SearchDocumentsAsync([Description("What to look for, in plain words")] string query,
        [Description("How many passages to return, 1-8")] int top = 5)
    {
        var hits = await index.SearchAsync(query, Math.Clamp(top, 1, 8));
        var results = new List<object>();
        foreach (var h in hits)
        {
            var existing = Citations.FirstOrDefault(c => c.ChunkId == h.ChunkId);
            var n = existing?.Ref ?? Citations.Count + 1;
            if (existing is null) Citations.Add(new Citation(n, h.ChunkId, h.DocumentId, h.DocumentTitle, h.Page, h.Text.Length > 260 ? h.Text[..260] + "…" : h.Text));
            results.Add(new { @ref = n, document = h.DocumentTitle, page = h.Page, text = h.Text });
        }
        Calls.Add(new ToolCallInfo("search_documents", JsonSerializer.Serialize(new { query, top }), hits.Count));
        return results.Count == 0 ? "No matching passages." : JsonSerializer.Serialize(results);
    }

    [Description("Sales totals from the order database, grouped by month, region, category or product, for a date range. Excludes returned orders unless asked.")]
    public async Task<string> GetSalesSummaryAsync(
        [Description("Group by: month, region, category or product")] string groupBy,
        [Description("Start date, yyyy-MM-dd (inclusive)")] string from,
        [Description("End date, yyyy-MM-dd (inclusive)")] string to,
        [Description("Include returned orders")] bool includeReturns = false)
    {
        var (start, end) = Range(from, to);
        var q = db.SalesOrders.AsNoTracking().Where(o => o.OrderDate >= start && o.OrderDate < end && (includeReturns || !o.Returned));
        var data = await q.Select(o => new { o.OrderDate, o.Region, o.Product!.Category, Product = o.Product.Name, o.Amount, o.Quantity }).ToListAsync();

        var key = groupBy.ToLowerInvariant();
        var rows = data.GroupBy(o => key switch
            {
                "region" => o.Region,
                "category" => o.Category,
                "product" => o.Product,
                _ => o.OrderDate.ToString("yyyy-MM"),
            })
            .Select(g => new object?[] { g.Key, g.Count(), g.Sum(x => x.Quantity), Math.Round(g.Sum(x => x.Amount), 2) })
            .OrderBy(r => key == "month" ? r[0] : null).ThenByDescending(r => key == "month" ? 0 : (decimal)r[3]!)
            .ToList();

        var label = key is "region" or "category" or "product" ? char.ToUpper(key[0]) + key[1..] : "Month";
        Tables.Add(new DataTable($"Sales by {key}, {start:MMM d, yyyy} to {end.AddDays(-1):MMM d, yyyy}", [label, "Orders", "Units", "Revenue"], rows, key == "month" ? "line" : "bar"));
        Calls.Add(new ToolCallInfo("get_sales_summary", JsonSerializer.Serialize(new { groupBy = key, from, to, includeReturns }), rows.Count));
        return JsonSerializer.Serialize(new { columns = new[] { label, "orders", "units", "revenue_usd" }, rows, total_revenue_usd = rows.Sum(r => (decimal)r[3]!) });
    }

    [Description("Best-selling products by revenue for a date range.")]
    public async Task<string> GetTopProductsAsync(
        [Description("Start date, yyyy-MM-dd")] string from,
        [Description("End date, yyyy-MM-dd")] string to,
        [Description("How many products, 1-20")] int limit = 5)
    {
        var (start, end) = Range(from, to);
        var rows = await db.SalesOrders.AsNoTracking()
            .Where(o => o.OrderDate >= start && o.OrderDate < end && !o.Returned)
            .GroupBy(o => new { o.Product!.Name, o.Product.Category })
            .Select(g => new { g.Key.Name, g.Key.Category, Units = g.Sum(x => x.Quantity), Revenue = g.Sum(x => x.Amount) })
            .ToListAsync();
        var top = rows.OrderByDescending(r => r.Revenue).Take(Math.Clamp(limit, 1, 20))
            .Select(r => new object?[] { r.Name, r.Category, r.Units, Math.Round(r.Revenue, 2) }).ToList();
        Tables.Add(new DataTable($"Top products, {start:MMM d, yyyy} to {end.AddDays(-1):MMM d, yyyy}", ["Product", "Category", "Units", "Revenue"], top, "bar"));
        Calls.Add(new ToolCallInfo("get_top_products", JsonSerializer.Serialize(new { from, to, limit }), top.Count));
        return JsonSerializer.Serialize(new { columns = new[] { "product", "category", "units", "revenue_usd" }, rows = top });
    }

    private static (DateTime Start, DateTime End) Range(string from, string to)
    {
        var start = DateTime.TryParse(from, out var f) ? f.Date : DateTime.UtcNow.Date.AddYears(-1);
        var end = (DateTime.TryParse(to, out var t) ? t.Date : DateTime.UtcNow.Date).AddDays(1);
        return end > start ? (start, end) : (end.AddDays(-1), start.AddDays(1));
    }
}
