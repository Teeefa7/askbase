using AskBase.Api.Ai;
using Microsoft.EntityFrameworkCore;

namespace AskBase.Api.Data;

/// <summary>Demo data: 24 products, about 3,000 orders over 18 months, and the sample company documents.</summary>
public static class Seeder
{
    public static async Task SeedSalesAsync(AppDbContext db)
    {
        if (await db.Products.AnyAsync()) return;
        var rnd = new Random(7);
        (string Name, string Cat, decimal Price)[] catalog =
        [
            ("Ridgeline 2P Tent", "Tents", 349), ("Summit 4P Tent", "Tents", 529), ("UltraLite 1P Tent", "Tents", 419), ("Basecamp Tarp", "Tents", 89),
            ("Trailhead 30L Pack", "Backpacks", 129), ("Expedition 65L Pack", "Backpacks", 279), ("Daytripper 18L Pack", "Backpacks", 79), ("Hydration Vest 10L", "Backpacks", 119),
            ("Granite Hiking Boot", "Footwear", 189), ("Swift Trail Runner", "Footwear", 139), ("Alpine Mountaineering Boot", "Footwear", 329), ("Camp Sandal", "Footwear", 59),
            ("Storm Shell Jacket", "Apparel", 249), ("Down Puffer Jacket", "Apparel", 219), ("Merino Base Layer", "Apparel", 89), ("Trek Pants", "Apparel", 99), ("Fleece Midlayer", "Apparel", 109),
            ("Headlamp 400", "Accessories", 49), ("Trekking Poles (pair)", "Accessories", 119), ("Water Filter Pro", "Accessories", 69), ("Camp Stove Mini", "Accessories", 79),
            ("Down Sleeping Bag -5°C", "Sleeping", 299), ("Insulated Sleeping Pad", "Sleeping", 149), ("Camp Pillow", "Sleeping", 35),
        ];
        var products = catalog.Select(c => new Product { Name = c.Name, Category = c.Cat, Price = c.Price }).ToList();
        db.Products.AddRange(products);
        await db.SaveChangesAsync();

        string[] regions = ["North America", "Europe", "Middle East", "Asia Pacific"];
        double[] regionWeight = [0.45, 0.3, 0.1, 0.15];
        string[] first = ["Alex", "Sam", "Jordan", "Taylor", "Morgan", "Casey", "Riley", "Jamie", "Avery", "Quinn", "Noah", "Lea", "Omar", "Mia", "Yuki", "Lucas"];
        string[] last = ["Smith", "Garcia", "Müller", "Kim", "Haddad", "Rossi", "Silva", "Nguyen", "Brown", "Novak", "Tanaka", "Dubois"];
        var start = DateTime.UtcNow.Date.AddMonths(-18);
        var orders = new List<SalesOrder>();
        for (var day = start; day <= DateTime.UtcNow.Date; day = day.AddDays(1))
        {
            // Busier in spring/summer and before the holidays, slow growth over time.
            var season = day.Month is >= 4 and <= 8 ? 1.5 : day.Month is 11 or 12 ? 1.35 : 0.85;
            var trend = 1 + (day - start).TotalDays / 900;
            var n = (int)Math.Round(rnd.Next(3, 7) * season * trend);
            for (var i = 0; i < n; i++)
            {
                var p = products[rnd.Next(products.Count)];
                if (p.Category == "Apparel" && day.Month is >= 10 or <= 2 && rnd.Next(3) == 0) p = products.First(x => x.Name == "Down Puffer Jacket");
                var r = rnd.NextDouble(); var region = regions[r < regionWeight[0] ? 0 : r < 0.75 ? 1 : r < 0.85 ? 2 : 3];
                var qty = rnd.Next(10) < 8 ? 1 : rnd.Next(2, 4);
                orders.Add(new SalesOrder
                {
                    OrderDate = day.AddMinutes(rnd.Next(8 * 60, 22 * 60)), Region = region, Customer = $"{first[rnd.Next(first.Length)]} {last[rnd.Next(last.Length)]}",
                    ProductId = p.Id, Quantity = qty, Amount = p.Price * qty * (rnd.Next(10) == 0 ? 0.8m : 1m), Returned = rnd.Next(100) < 4,
                });
            }
        }
        db.SalesOrders.AddRange(orders);
        await db.SaveChangesAsync();
    }

    public static async Task SeedDocumentsAsync(AppDbContext db, DocumentIndex index, string folder)
    {
        if (await db.Documents.AnyAsync() || !Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder).Where(f => Ingestion.TextExtractor.Supported.Contains(Path.GetExtension(f).ToLowerInvariant())).Order())
        {
            await using var s = File.OpenRead(file);
            await index.IngestAsync(s, Path.GetFileName(file));
        }
    }
}
