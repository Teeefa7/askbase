using Microsoft.EntityFrameworkCore;

namespace AskBase.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<Chunk> Chunks => Set<Chunk>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<SalesOrder> SalesOrders => Set<SalesOrder>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Document>().Property(d => d.Title).HasMaxLength(200);
        b.Entity<Chunk>().HasIndex(c => c.DocumentId);
        b.Entity<Message>().HasIndex(m => m.ConversationId);
        b.Entity<Product>().Property(p => p.Price).HasPrecision(10, 2);
        b.Entity<SalesOrder>().Property(o => o.Amount).HasPrecision(12, 2);
        b.Entity<SalesOrder>().HasIndex(o => o.OrderDate);
    }
}
