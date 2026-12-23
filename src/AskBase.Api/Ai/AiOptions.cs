namespace AskBase.Api.Ai;

public class AiOptions
{
    /// <summary>None (offline, no model), GitHubModels, OpenAI, or Ollama. Any OpenAI-compatible endpoint works.</summary>
    public string Provider { get; set; } = "None";
    public string? Endpoint { get; set; }
    public string? ApiKey { get; set; }
    public string ChatModel { get; set; } = "openai/gpt-4.1-mini";
    /// <summary>Leave empty to use the built-in local embeddings (no API calls, works offline).</summary>
    public string? EmbeddingModel { get; set; }

    public bool ChatEnabled => !Provider.Equals("None", StringComparison.OrdinalIgnoreCase);

    public string ResolvedEndpoint => Endpoint ?? Provider switch
    {
        "GitHubModels" => "https://models.github.ai/inference",
        "Ollama" => "http://localhost:11434/v1",
        _ => "https://api.openai.com/v1",
    };

    public string? ResolvedApiKey => !string.IsNullOrEmpty(ApiKey) ? ApiKey : Provider switch
    {
        "GitHubModels" => Environment.GetEnvironmentVariable("GITHUB_TOKEN"),
        "Ollama" => "ollama",
        _ => Environment.GetEnvironmentVariable("OPENAI_API_KEY"),
    };
}
