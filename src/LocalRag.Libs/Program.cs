using LocalRag.Core.Answering;
using LocalRag.Core.Chunking;
using LocalRag.Core.Evaluation;
using LocalRag.Core.Ollama;
using LocalRag.Core.Search;
using LocalRag.Eval;
using LocalRag.Libs;
using OllamaSharp;

// Step 11: the same system, built on Microsoft libraries.
// Commands: index | ask "question" | evaluate-search | evaluate-answers [--only q01,q02] [--num-ctx N]

var command = args.Length > 0 ? args[0] : "";
if (command is not ("index" or "ask" or "evaluate-search" or "evaluate-answers"))
{
    Console.WriteLine("Usage: LocalRag.Libs index | ask \"question\" | evaluate-search | evaluate-answers [--only q01,q02] [--num-ctx N]");
    return 1;
}

var options = new OllamaOptions();
if (Option("--num-ctx") is { } numCtx)
{
    options.NumCtx = int.Parse(numCtx);
}
var root = AppRoot();
using var http = options.CreateHttpClient();
var embedder = new OllamaApiClient(http, options.EmbeddingModel);
var chatClient = new OllamaApiClient(http, options.ChatModel);

try
{
    var index = await LibraryIndex.BuildAsync(Path.Combine(root, "documents"), embedder);
    Console.WriteLine($"Library index: {index.Chunks.Count} chunks in {index.Chunks.Select(c => c.DocumentPath).Distinct().Count()} documents. " +
                      $"Load and chunk {index.LoadAndChunkTime.TotalSeconds:F2} s, embed and store {index.EmbedTime.TotalSeconds:F2} s.");

    if (command == "index")
    {
        foreach (var c in index.Chunks.Take(8))
        {
            Console.WriteLine($"  {c.Id}  [{c.HeadingPath}]  {c.Text.Length} chars  | {c.Text.ReplaceLineEndings(" ")[..Math.Min(70, c.Text.Length)]}");
        }
        return 0;
    }

    var generator = new AnswerGenerator(new LibraryChat(chatClient, options));

    if (command == "ask")
    {
        var question = args.Length > 1 ? args[1] : "";
        var hits = await index.HybridSearchAsync(question);
        var answer = await generator.AnswerAsync(question, hits);
        Console.WriteLine(answer.Text);
        Console.WriteLine($"Citation check: {answer.Citations.Status}");
        return 0;
    }

    var questions = QuestionFile.Load(Path.Combine(root, "eval", "questions.json"));
    var problems = QuestionFile.Validate(questions, index.Chunks);
    if (problems.Count > 0)
    {
        Console.WriteLine("The question file does not fit the library chunks, nothing was measured:");
        problems.ToList().ForEach(p => Console.WriteLine($"  - {p}"));
        return 1;
    }

    var resultsDir = Path.Combine(root, "eval", "results");
    var target = new LibraryTarget(index);
    if (command == "evaluate-search")
    {
        await Evaluator.RunSearchAsync(target, questions, new { Library = "Microsoft.Extensions.AI + DataIngestion + VectorData", options.EmbeddingModel, MaxTokens = 300, OverlapTokens = 40 }, resultsDir, "libs");
    }
    else
    {
        if (Option("--only") is { } only)
        {
            var wanted = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            questions = questions.Where(q => wanted.Contains(q.Id)).ToList();
        }
        await Evaluator.RunAnswersAsync(target, q => index.HybridSearchAsync(q), questions, generator, options, resultsDir, "libs");
    }
    return 0;
}
catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
{
    Console.WriteLine($"Problem talking to Ollama: {ex.Message}");
    return 1;
}

string? Option(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

static string AppRoot()
{
    for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
    {
        if (File.Exists(Path.Combine(dir.FullName, "LocalRag.slnx"))) return dir.FullName;
    }
    throw new FileNotFoundException("Run this from inside the repository (LocalRag.slnx was not found).");
}

sealed class LibraryTarget(LibraryIndex index) : ISearchTarget
{
    public IReadOnlyList<Chunk> Chunks => index.Chunks;
    public Task<IReadOnlyList<SearchHit>> VectorSearchAsync(string q, int top) => index.VectorSearchAsync(q, top);
    public IReadOnlyList<SearchHit> KeywordSearch(string q, int top) => index.Keyword.Search(q, top);
    public Task<IReadOnlyList<HybridHit>> HybridSearchAsync(string q, int topK, int c, int k) => index.HybridSearchAsync(q, topK, c, k);
}
