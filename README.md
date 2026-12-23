# AskBase: AI assistant over your documents and SQL data

Staff ask questions in plain English. AskBase answers from the company's own documents (PDF, Word, text) and its sales database, cites the exact passage for every fact, and shows the numbers it pulled as a table and chart.

Built with **ASP.NET Core (.NET 10 LTS)**, **Microsoft.Extensions.AI** (tool calling, streaming), **OpenAI-compatible models** (GitHub Models, OpenAI, Azure OpenAI, Ollama), **Entity Framework Core**, **SQL Server** (or SQLite for a zero-setup demo), **Angular 22**, **Tailwind CSS**, **Chart.js**, **PdfPig**, **Open XML SDK** and **xUnit**.

![Answer with sources](docs/screenshots/01-answer-with-sources.png)

## What it does

- **Retrieval-augmented answers (RAG):** uploaded files are split into overlapping passages, embedded, and stored. Each question runs a hybrid search (vector similarity plus BM25 keyword score) and the model answers only from the passages it gets.
- **Citations you can check:** every fact carries a numbered source; clicking it opens the passage and page. Sources the answer didn't use are left out.
- **Questions about numbers go to the database, not the model's memory:** the model calls read-only tools (`get_sales_summary`, `get_top_products`) and the app shows the result as a table and chart. The model never writes SQL, so it can't reach other tables or change data.
- **Streaming:** answers arrive word by word over server-sent events, with the tool calls shown as they happen.
- **Any OpenAI-compatible model:** GitHub Models (free tier), OpenAI, Azure OpenAI or a local Ollama, chosen in `appsettings.json`. Without any model the app still runs in offline mode: sales questions run the same read-only sales tools by simple rules, and document questions return the best passage with its source.
- **Document management:** drag-and-drop upload of PDF, DOCX, TXT and MD (10 MB limit, type checks), view how each file was split, delete, and re-embed everything after changing the embedding model.
- **Usage tracking:** questions and token counts per answer, plus conversation history.

## Run it locally (2 minutes, no API key needed)

```bash
cd web && npm ci && npm run build:api && cd ..
cd src/AskBase.Api
dotnet run --urls http://localhost:5070
```

Open http://localhost:5070. On first start the app indexes the four sample documents in `samples/` (returns policy, employee handbook, shipping SLA, product care FAQ) and creates about 4,000 fake orders. Without a model it runs in offline mode.

### Turn on AI answers

With a free GitHub Models token (a GitHub personal access token with the `models: read` permission):

```bash
export AI__Provider=GitHubModels
export AI__ApiKey=<your token>                 # or set GITHUB_TOKEN
export AI__ChatModel=openai/gpt-4.1-mini
export AI__EmbeddingModel=openai/text-embedding-3-small
dotnet run --urls http://localhost:5070
```

Then call `POST /api/documents/reindex` (or delete `askbase.db`) so the documents are embedded with the new model.

Other providers: set `AI__Provider=OpenAI` with an OpenAI key, or `AI__Provider=Ollama` (`ollama serve`, model names like `llama3.1` and `nomic-embed-text`). Any OpenAI-compatible endpoint works through `AI__Endpoint`.

For Angular hot reload, run the API as above and `cd web && npm start`, then open http://localhost:4200.

## Run with SQL Server

Set `Database__Provider=SqlServer` and `ConnectionStrings__SqlServer`. The schema is created on first start.

## Tests

```bash
dotnet test
```

13 tests, no API key needed. A scripted chat client plays the model, so the real tool-calling pipeline, streaming and citation logic run end to end:

- PDF text keeps page numbers and drops running footers; DOCX text is extracted
- chunks respect the size limit and overlap their neighbours
- uploading a file makes it searchable; unsupported files are rejected; hybrid search ranks the right policy passage first
- an answer streams with its tool call and shows only the source it cited
- sales questions use the data tool, and the table's total matches the database
- conversations are saved with their sources and can continue; empty questions are rejected
- offline mode returns the best passages with sources
- offline mode answers sales questions with the sales tools (by region, top N products)

## How it works

```
Upload ─▶ TextExtractor (PdfPig / Open XML) ─▶ Chunker (700 chars, 120 overlap) ─▶ embeddings ─▶ Chunks table
Question ─▶ IChatClient + function invocation ─▶ search_documents / get_sales_summary / get_top_products
        ─▶ streamed answer with [n] citations ─▶ SSE to Angular (text, tools, sources, tables)
```

```
src/AskBase.Api
  Ai/          AssistantService (streaming, history, citations), AssistantTools, DocumentIndex (hybrid search), local embeddings
  Ingestion/   Text extraction and chunking
  Data/        EF Core model, demo sales data and sample documents seeding
  Endpoints/   Chat (SSE), documents, search, status, sales overview
web/           Angular 22 app: chat with sources and charts, documents, data and usage
tests/         xUnit tests with WebApplicationFactory and a scripted chat client
samples/       Sample company documents (fictional company)
```

Vector search is brute force over the stored vectors, which is fast for thousands of passages. For millions, the same `DocumentIndex.SearchAsync` can call SQL Server 2025 `VECTOR_DISTANCE` or a vector index such as Azure AI Search.

## Screenshots

Screenshots were taken in offline mode (no AI key set), so answers are the rules-based ones described above. With a model configured, the same screens show a generated answer that cites the passages as [1], [2].

| | |
| --- | --- |
| ![01-answer-with-sources.png](docs/screenshots/01-answer-with-sources.png) Answer from the returns policy, with numbered sources | ![02-source-viewer.png](docs/screenshots/02-source-viewer.png) Clicking a source opens the exact passage and page |
| ![03-sales-by-region.png](docs/screenshots/03-sales-by-region.png) Sales question answered from SQL through a read-only tool, with chart and table | ![04-documents.png](docs/screenshots/04-documents.png) Documents: upload PDF, Word, text or Markdown; see each passage |
| ![05-data-and-usage.png](docs/screenshots/05-data-and-usage.png) Data and usage: revenue, orders, questions and token use | ![06-swagger.png](docs/screenshots/06-swagger.png) REST API documented in Swagger |

All documents and data are fictional. No real customer data is used.

See also: [OpsDesk](https://github.com/Teeefa7/opsdesk), an ASP.NET Core + Angular admin portal, and [SQL Server Tuning Lab](https://github.com/Teeefa7/sql-tuning-lab).
