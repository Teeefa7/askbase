using System.ClientModel;
using AskBase.Api.Ai;
using AskBase.Api.Data;
using AskBase.Api.Endpoints;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.OpenApi;
using OpenAI;

var builder = WebApplication.CreateBuilder(args);

var dbProvider = builder.Configuration["Database:Provider"] ?? "Sqlite";
builder.Services.AddDbContext<AppDbContext>(o =>
{
    if (dbProvider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase)) o.UseSqlServer(builder.Configuration.GetConnectionString("SqlServer"));
    else o.UseSqlite(builder.Configuration.GetConnectionString("Sqlite") ?? "Data Source=askbase.db");
});

// AI: any OpenAI-compatible endpoint (GitHub Models, OpenAI, Ollama). With Provider=None the app runs offline.
var ai = builder.Configuration.GetSection("AI").Get<AiOptions>() ?? new AiOptions();
builder.Services.Configure<AiOptions>(builder.Configuration.GetSection("AI"));
OpenAIClient? openAi = ai.ChatEnabled
    ? new OpenAIClient(new ApiKeyCredential(ai.ResolvedApiKey ?? throw new InvalidOperationException($"AI provider {ai.Provider} needs an API key (AI:ApiKey).")),
        new OpenAIClientOptions { Endpoint = new Uri(ai.ResolvedEndpoint) })
    : null;
if (openAi is not null)
{
    builder.Services.AddChatClient(openAi.GetChatClient(ai.ChatModel).AsIChatClient())
        .UseFunctionInvocation()
        .UseLogging();
}
if (openAi is not null && !string.IsNullOrEmpty(ai.EmbeddingModel))
    builder.Services.AddEmbeddingGenerator(openAi.GetEmbeddingClient(ai.EmbeddingModel).AsIEmbeddingGenerator());
else
    builder.Services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>, LocalEmbeddingGenerator>();

builder.Services.AddScoped<DocumentIndex>();
builder.Services.AddScoped<AssistantService>();
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins("http://localhost:4200").AllowAnyHeader().AllowAnyMethod()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c => c.SwaggerDoc("v1", new OpenApiInfo
{
    Title = "AskBase API", Version = "v1", Description = "Ask questions over company documents and sales data. Answers cite their sources.",
}));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.EnsureCreatedAsync();
    if (app.Configuration.GetValue("Database:Seed", true))
    {
        await Seeder.SeedSalesAsync(db);
        await Seeder.SeedDocumentsAsync(db, scope.ServiceProvider.GetRequiredService<DocumentIndex>(), Path.Combine(AppContext.BaseDirectory, "samples"));
    }
}

app.UseSwagger();
app.UseSwaggerUI(c => c.DocumentTitle = "AskBase API");
app.UseCors();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapAskBaseEndpoints();
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
