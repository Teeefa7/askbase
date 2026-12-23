namespace AskBase.Api.Data;

public class Document
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public required string FileName { get; set; }
    public required string ContentType { get; set; }
    public long SizeBytes { get; set; }
    public int Pages { get; set; }
    public int ChunkCount { get; set; }
    public string EmbeddingModel { get; set; } = "";
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
    public List<Chunk> Chunks { get; set; } = [];
}

public class Chunk
{
    public int Id { get; set; }
    public int DocumentId { get; set; }
    public Document? Document { get; set; }
    public int Page { get; set; }
    public int Index { get; set; }
    public required string Text { get; set; }
    /// <summary>Unit-length float32 vector stored as bytes. Cosine similarity becomes a dot product.</summary>
    public byte[] Embedding { get; set; } = [];
}

public class Conversation
{
    public int Id { get; set; }
    public string Title { get; set; } = "New chat";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<Message> Messages { get; set; } = [];
}

public class Message
{
    public int Id { get; set; }
    public int ConversationId { get; set; }
    public required string Role { get; set; } // user | assistant
    public required string Content { get; set; }
    /// <summary>JSON: citations, tool calls and data tables shown under the answer.</summary>
    public string? MetaJson { get; set; }
    public int? InputTokens { get; set; }
    public int? OutputTokens { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Demo business data the assistant can query through tools (read-only).
public class Product
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public required string Category { get; set; }
    public decimal Price { get; set; }
}

public class SalesOrder
{
    public int Id { get; set; }
    public DateTime OrderDate { get; set; }
    public required string Region { get; set; }
    public required string Customer { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }
    public int Quantity { get; set; }
    public decimal Amount { get; set; }
    public bool Returned { get; set; }
}
