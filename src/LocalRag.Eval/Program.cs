using LocalRag.Core;
using LocalRag.Core.Answering;
using LocalRag.Core.Chunking;
using LocalRag.Core.Documents;
using LocalRag.Core.Evaluation;
using LocalRag.Core.Search;
using LocalRag.Core.Ollama;
using LocalRag.Core.Storage;
using LocalRag.Eval;

const string IndexFilePath = "data/index.json";

// Commands:
//   dotnet run --project src/LocalRag.Eval -- smoke        Step 1: needs Ollama running.
//   dotnet run --project src/LocalRag.Eval -- load [dir]   Step 2: shows how each document is loaded. No Ollama needed.
//   dotnet run --project src/LocalRag.Eval -- chunks [dir] Step 3: shows the chunks of each document. No Ollama needed.
//   dotnet run --project src/LocalRag.Eval -- search "question" [topK]   Step 4: vector search. Needs Ollama running.
//   dotnet run --project src/LocalRag.Eval -- keyword "question" [topK]  Step 5: BM25 keyword search. No Ollama needed.
//   dotnet run --project src/LocalRag.Eval -- index               Step 7: loads the saved index, updates only the changed documents, or builds it. Needs Ollama only when it must embed.
//   dotnet run --project src/LocalRag.Eval -- hybrid "question" [topK]   Step 6: vector, keyword and hybrid side by side. Needs Ollama running.
//   dotnet run --project src/LocalRag.Eval -- ask "question"            Step 8: hybrid search, then an answer with [1] [2] citations. Needs Ollama running.
//   dotnet run --project src/LocalRag.Eval -- evaluate-search [--questions eval/questions.json]   Step 10: scores vector, keyword and hybrid search. Needs Ollama only to embed the questions. No chat model.
//   dotnet run --project src/LocalRag.Eval -- evaluate-answers [--only q01,q02] [--num-ctx 4096]   Step 10: runs the whole pipeline question by question. Heavy: it uses the chat model.

if (args.Length > 0 && args[0] == "load")
{
    var directory = args.Length > 1 ? args[1] : "documents";
    var documents = DocumentLoader.LoadDirectory(directory, message => Console.WriteLine(message));
    foreach (var document in documents)
    {
        Console.WriteLine($"=== {document.Path}  |  title: {document.Title}  |  {document.Text.Length} characters");
        foreach (var line in document.Text.Split('\n').Where(l => l.StartsWith('#')))
        {
            Console.WriteLine($"    {line}");
        }
    }
    Console.WriteLine($"Loaded {documents.Count} documents.");
    return;
}

if (args.Length > 0 && args[0] == "chunks")
{
    var directory = args.Length > 1 ? args[1] : "documents";
    var chunker = new Chunker();
    var total = 0;
    foreach (var document in DocumentLoader.LoadDirectory(directory, message => Console.WriteLine(message)))
    {
        var chunks = chunker.Chunk(document);
        total += chunks.Count;
        Console.WriteLine($"=== {document.Path}: {document.Text.Length} characters -> {chunks.Count} chunks");
        foreach (var chunk in chunks)
        {
            var preview = chunk.Text.ReplaceLineEndings(" ");
            if (preview.Length > 70)
            {
                preview = preview[..70] + "...";
            }
            Console.WriteLine($"  [{chunk.Index}] {chunk.Text.Length,4} chars | {chunk.HeadingPath} | {preview}");
        }
    }
    Console.WriteLine($"Total: {total} chunks.");
    return;
}

if (args.Length > 0 && args[0] == "index")
{
    var indexOptions = new OllamaOptions();
    using var indexHttp = indexOptions.CreateHttpClient();
    var indexEmbedder = new OllamaEmbeddingModel(indexHttp, indexOptions);

    try
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var refreshed = await RefreshSnapshotAsync(indexEmbedder, indexOptions);
        Console.WriteLine($"Index {refreshed.Source.ToString().ToLowerInvariant()}: {refreshed.Snapshot.Chunks.Count} chunks in {watch.Elapsed.TotalSeconds:F2} s ({refreshed.Reason}).");
        Console.WriteLine($"File: {IndexFilePath}");
    }
    catch (OllamaException ex)
    {
        Console.WriteLine($"Problem: {ex.Message}");
        Environment.ExitCode = 1;
    }
    return;
}

if (args.Length > 1 && args[0] == "keyword")
{
    var keywordQuestion = args[1];
    var keywordTopK = args.Length > 2 ? int.Parse(args[2]) : 5;
    var keywordChunker = new Chunker();
    var keywordChunks = DocumentLoader.LoadDirectory("documents").SelectMany(keywordChunker.Chunk).ToList();

    var keywordWatch = System.Diagnostics.Stopwatch.StartNew();
    var keywordIndex = new Bm25Index(keywordChunks);
    Console.WriteLine($"Counted words in {keywordIndex.Count} chunks in {keywordWatch.ElapsedMilliseconds} ms.");

    keywordWatch.Restart();
    var keywordHits = keywordIndex.Search(keywordQuestion, keywordTopK);
    Console.WriteLine($"Question: {keywordQuestion}  ({keywordWatch.Elapsed.TotalMilliseconds:F2} ms)  words: {string.Join(", ", Tokenizer.Tokenize(keywordQuestion))}");
    if (keywordHits.Count == 0)
    {
        Console.WriteLine("  No chunk contains any of these words.");
    }
    foreach (var hit in keywordHits)
    {
        var preview = hit.Chunk.Text.ReplaceLineEndings(" ");
        if (preview.Length > 80)
        {
            preview = preview[..80] + "...";
        }
        Console.WriteLine($"  #{hit.Rank}  {hit.Score:F3}  {hit.Chunk.DocumentPath}  |  {hit.Chunk.HeadingPath}  |  {preview}");
    }
    return;
}

if (args.Length > 1 && args[0] == "hybrid")
{
    var hybridQuestion = args[1];
    var hybridTopK = args.Length > 2 ? int.Parse(args[2]) : 5;
    var hybridOptions = new OllamaOptions();
    using var hybridHttp = hybridOptions.CreateHttpClient();
    var hybridEmbedder = new OllamaEmbeddingModel(hybridHttp, hybridOptions);

    static string Describe(Chunk chunk)
    {
        var preview = chunk.Text.ReplaceLineEndings(" ");
        if (preview.Length > 60)
        {
            preview = preview[..60] + "...";
        }
        return $"{chunk.DocumentPath}  |  {chunk.HeadingPath}  |  {preview}";
    }

    try
    {
        var refreshed = await RefreshSnapshotAsync(hybridEmbedder, hybridOptions);
        var snapshot = refreshed.Snapshot; // one snapshot for the whole question
        var vectorIndex = snapshot.Vector;
        var keywordIndex = snapshot.Keyword;
        var searcher = snapshot.Searcher;
        Console.WriteLine($"Index {refreshed.Source.ToString().ToLowerInvariant()}: {snapshot.Chunks.Count} chunks ({refreshed.Reason}).");

        Console.WriteLine($"Question: {hybridQuestion}");

        Console.WriteLine("Vector search (meaning):");
        foreach (var hit in await vectorIndex.SearchAsync(hybridQuestion, hybridTopK))
        {
            Console.WriteLine($"  #{hit.Rank}  {hit.Score:F3}  {Describe(hit.Chunk)}");
        }

        Console.WriteLine("Keyword search (exact words):");
        var keywordHits = keywordIndex.Search(hybridQuestion, hybridTopK);
        if (keywordHits.Count == 0)
        {
            Console.WriteLine("  No chunk contains any of these words.");
        }
        foreach (var hit in keywordHits)
        {
            Console.WriteLine($"  #{hit.Rank}  {hit.Score:F3}  {Describe(hit.Chunk)}");
        }

        Console.WriteLine("Hybrid (RRF, vector rank and keyword rank shown as v and k):");
        foreach (var hit in await searcher.SearchAsync(hybridQuestion, hybridTopK))
        {
            var v = hit.VectorRank?.ToString() ?? "-";
            var k = hit.KeywordRank?.ToString() ?? "-";
            Console.WriteLine($"  #{hit.Rank}  {hit.Score:F4}  v={v} k={k}  {Describe(hit.Chunk)}");
        }
    }
    catch (OllamaException ex)
    {
        Console.WriteLine($"Problem: {ex.Message}");
        Environment.ExitCode = 1;
    }
    return;
}

if (args.Length > 0 && (args[0] == "evaluate-search" || args[0] == "evaluate-answers"))
{
    var answersMode = args[0] == "evaluate-answers";
    var evalOptions = new OllamaOptions();
    if (Option(args, "--num-ctx") is { } numCtx)
    {
        evalOptions.NumCtx = int.Parse(numCtx);
    }
    using var evalHttp = evalOptions.CreateHttpClient();
    var evalEmbedder = new OllamaEmbeddingModel(evalHttp, evalOptions);

    try
    {
        var allQuestions = QuestionFile.Load(Option(args, "--questions") ?? "eval/questions.json");
        var refreshed = await RefreshSnapshotAsync(evalEmbedder, evalOptions);
        var snapshot = refreshed.Snapshot;
        Console.WriteLine($"Index {refreshed.Source.ToString().ToLowerInvariant()}: {snapshot.Chunks.Count} chunks ({refreshed.Reason}).");

        var problems = QuestionFile.Validate(allQuestions, snapshot.Chunks);
        if (problems.Count > 0)
        {
            Console.WriteLine("The question file has problems, so nothing was measured:");
            foreach (var problem in problems)
            {
                Console.WriteLine($"  - {problem}");
            }
            Environment.ExitCode = 1;
            return;
        }
        Console.WriteLine($"Question file is sound: {allQuestions.Count} questions, every evidence text is in a chunk.");

        var settings = IndexSettings.From(evalOptions, new ChunkerOptions());
        if (answersMode)
        {
            var questions = allQuestions;
            if (Option(args, "--only") is { } only)
            {
                var wanted = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var unknown = wanted.Except(allQuestions.Select(q => q.Id)).ToList();
                if (unknown.Count > 0)
                {
                    Console.WriteLine($"Unknown question id(s): {string.Join(", ", unknown)}");
                    Environment.ExitCode = 1;
                    return;
                }
                questions = allQuestions.Where(q => wanted.Contains(q.Id)).ToList();
            }
            var generator = new AnswerGenerator(new OllamaChatModel(evalHttp, evalOptions));
            await Evaluator.RunAnswersAsync(new SnapshotTarget(snapshot), q => snapshot.SearchAsync(q), questions, generator, evalOptions, "eval/results");
        }
        else
        {
            await Evaluator.RunSearchAsync(new SnapshotTarget(snapshot), allQuestions, settings, "eval/results");
        }
    }
    catch (OllamaException ex)
    {
        Console.WriteLine($"Problem: {ex.Message}");
        Environment.ExitCode = 1;
    }
    catch (Exception ex) when (ex is FileNotFoundException or InvalidDataException or FormatException)
    {
        Console.WriteLine($"Problem: {ex.Message}");
        Environment.ExitCode = 1;
    }
    return;
}

if (args.Length > 1 && args[0] == "ask")
{
    var askQuestion = args[1];
    var askOptions = new OllamaOptions();
    using var askHttp = askOptions.CreateHttpClient();
    var askEmbedder = new OllamaEmbeddingModel(askHttp, askOptions);
    var askChat = new OllamaChatModel(askHttp, askOptions);

    try
    {
        var refreshed = await RefreshSnapshotAsync(askEmbedder, askOptions);
        var snapshot = refreshed.Snapshot; // one snapshot for the whole question
        Console.WriteLine($"Index {refreshed.Source.ToString().ToLowerInvariant()}: {snapshot.Chunks.Count} chunks ({refreshed.Reason}).");

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var hits = await snapshot.SearchAsync(askQuestion);
        Console.WriteLine($"Search took {watch.ElapsedMilliseconds} ms.");

        watch.Restart();
        var answer = await new AnswerGenerator(askChat).AnswerAsync(askQuestion, hits);
        Console.WriteLine($"Question: {askQuestion}  (answer took {watch.Elapsed.TotalSeconds:F1} s)");
        Console.WriteLine();
        Console.WriteLine(answer.Text);
        Console.WriteLine();
        Console.WriteLine("Sources:");
        for (var i = 0; i < answer.Sources.Count; i++)
        {
            var hit = answer.Sources[i];
            Console.WriteLine($"  [{i + 1}] {hit.Chunk.DocumentPath}  |  {hit.Chunk.HeadingPath}  (v={hit.VectorRank?.ToString() ?? "-"} k={hit.KeywordRank?.ToString() ?? "-"})");
        }
        var check = answer.Citations;
        Console.WriteLine($"Citation check: {check.Status}  valid=[{string.Join(", ", check.Valid)}]  invalid=[{string.Join(", ", check.Invalid)}]");
    }
    catch (OllamaException ex)
    {
        Console.WriteLine($"Problem: {ex.Message}");
        Environment.ExitCode = 1;
    }
    return;
}

if (args.Length > 1 && args[0] == "search")
{
    var question = args[1];
    var topK = args.Length > 2 ? int.Parse(args[2]) : 5;
    var searchOptions = new OllamaOptions();
    using var searchHttp = searchOptions.CreateHttpClient();
    var searchEmbedder = new OllamaEmbeddingModel(searchHttp, searchOptions);

    try
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var refreshed = await RefreshSnapshotAsync(searchEmbedder, searchOptions);
        var index = refreshed.Snapshot.Vector;
        Console.WriteLine($"Index {refreshed.Source.ToString().ToLowerInvariant()}: {index.Count} chunks in {watch.Elapsed.TotalSeconds:F1} s ({refreshed.Reason}).");

        watch.Restart();
        var hits = await index.SearchAsync(question, topK);
        Console.WriteLine($"Question: {question}  ({watch.ElapsedMilliseconds} ms, includes embedding the question)");
        foreach (var hit in hits)
        {
            var preview = hit.Chunk.Text.ReplaceLineEndings(" ");
            if (preview.Length > 80)
            {
                preview = preview[..80] + "...";
            }
            Console.WriteLine($"  #{hit.Rank}  {hit.Score:F3}  {hit.Chunk.DocumentPath}  |  {hit.Chunk.HeadingPath}  |  {preview}");
        }
    }
    catch (OllamaException ex)
    {
        Console.WriteLine($"Problem: {ex.Message}");
        Environment.ExitCode = 1;
    }
    return;
}

if (args.Length == 0 || args[0] != "smoke")
{
    Console.WriteLine("Usage: dotnet run --project src/LocalRag.Eval -- smoke | load [dir] | chunks [dir] | search <question> [topK] | keyword <question> [topK] | index | hybrid <question> [topK] | ask <question> | evaluate-search | evaluate-answers");
    return;
}

var options = new OllamaOptions();
using var http = options.CreateHttpClient();
var embedder = new OllamaEmbeddingModel(http, options);
var chat = new OllamaChatModel(http, options);

try
{
    Console.WriteLine($"Embedding with {options.EmbeddingModel}...");
    var vector = await embedder.EmbedAsync("search_query: How many vacation days do I get?");
    Console.WriteLine($"Vector has {vector.Length} numbers. First five: {string.Join(", ", vector.Take(5).Select(v => v.ToString("F4")))}");

    Console.WriteLine();
    Console.WriteLine($"Chatting with {options.ChatModel} (whole reply):");
    Console.WriteLine(await chat.AskAsync([ChatMessage.User("Say hello in five words.")]));

    Console.WriteLine();
    Console.WriteLine($"Chatting with {options.ChatModel} (streamed):");
    await foreach (var piece in chat.StreamAsync([ChatMessage.User("In one short sentence, what is an embedding?")]))
    {
        Console.Write(piece);
    }
    Console.WriteLine();
}
catch (OllamaException ex)
{
    Console.WriteLine($"Problem: {ex.Message}");
    Environment.ExitCode = 1;
}

// ---- helpers ----

static async Task<RefreshResult> RefreshSnapshotAsync(OllamaEmbeddingModel embedder, OllamaOptions options)
{
    var chunkerOptions = new ChunkerOptions();
    var builder = new IndexBuilder(
        embedder,
        IndexSettings.From(options, chunkerOptions),
        new IndexStore(IndexFilePath),
        new Chunker(chunkerOptions));
    return await new SnapshotHolder(builder, "documents").RefreshAsync(Console.WriteLine);
}

static string? Option(string[] arguments, string name)
{
    var position = Array.IndexOf(arguments, name);
    return position >= 0 && position + 1 < arguments.Length ? arguments[position + 1] : null;
}
