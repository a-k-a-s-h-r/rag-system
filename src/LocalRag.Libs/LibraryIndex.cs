using System.Text;
using LocalRag.Core.Chunking;
using LocalRag.Core.Documents;
using LocalRag.Core.Search;
using CommunityToolkit.VectorData.InMemory;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DataIngestion;
using Microsoft.Extensions.VectorData;
using Microsoft.ML.Tokenizers;

namespace LocalRag.Libs;

/// <summary>What is stored in the vector store. The vector property holds the text that gets embedded (with the nomic prefix).</summary>
public sealed class ChunkRecord
{
    [VectorStoreKey]
    public string Id { get; set; } = "";

    [VectorStoreData]
    public string Text { get; set; } = "";

    /// <summary>With a string here and an embedding generator on the collection, the library embeds this text for us.</summary>
    [VectorStoreVector(768, DistanceFunction = DistanceFunction.CosineSimilarity)]
    public string Embedding { get; set; } = "";
}

/// <summary>.docx is not read by any DataIngestion reader that works without an outside tool, so our own docx text is wrapped.</summary>
public sealed class DocxMarkdownReader : IngestionDocumentReader
{
    public override Task<IngestionDocument> ReadAsync(Stream source, string identifier, string mediaType, CancellationToken cancellationToken = default)
    {
        var markdown = DocxReader.ReadText(source);
        var stream = new MemoryStream(Encoding.UTF8.GetBytes(markdown));
        return new MarkdownReader().ReadAsync(stream, identifier, "text/markdown", cancellationToken);
    }
}

/// <summary>
/// Step 11: loading, chunking, embedding and vector search done by the libraries.
/// Everything lives in memory and is rebuilt on every run (no saved file, no snapshot).
/// </summary>
public sealed class LibraryIndex
{
    public const string DocumentPrefix = "search_document: ";
    public const string QueryPrefix = "search_query: ";

    private readonly VectorStoreCollection<string, ChunkRecord> _collection;
    private readonly Dictionary<string, Chunk> _byId;

    private LibraryIndex(VectorStoreCollection<string, ChunkRecord> collection, IReadOnlyList<Chunk> chunks)
    {
        _collection = collection;
        Chunks = chunks;
        _byId = chunks.ToDictionary(c => c.Id);
        Keyword = new Bm25Index(chunks);
    }

    public IReadOnlyList<Chunk> Chunks { get; }

    /// <summary>Hand-built BM25: no library covers it, and the in-memory store has no keyword search.</summary>
    public Bm25Index Keyword { get; }

    public TimeSpan LoadAndChunkTime { get; private set; }

    public TimeSpan EmbedTime { get; private set; }

    public static async Task<LibraryIndex> BuildAsync(
        string documentsFolder, IEmbeddingGenerator<string, Embedding<float>> embedder,
        int maxTokens = 300, int overlapTokens = 40, CancellationToken cancellationToken = default)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var tokenizer = TiktokenTokenizer.CreateForModel("gpt-4");
        var chunker = new HeaderChunker(new IngestionChunkerOptions(tokenizer) { MaxTokensPerChunk = maxTokens, OverlapTokens = overlapTokens });
        var markdown = new MarkdownReader();
        var docx = new DocxMarkdownReader();

        var chunks = new List<Chunk>();
        foreach (var path in Directory.EnumerateFiles(documentsFolder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            if (!DocumentLoader.IsSupported(path))
            {
                continue;
            }
            var relative = Path.GetRelativePath(documentsFolder, path).Replace('\\', '/');
            var reader = Path.GetExtension(path).Equals(".docx", StringComparison.OrdinalIgnoreCase) ? (IngestionDocumentReader)docx : markdown;
            var document = await reader.ReadAsync(new FileInfo(path), relative, cancellationToken: cancellationToken);

            var index = 0;
            await foreach (var piece in chunker.ProcessAsync(document, cancellationToken))
            {
                var headings = HeadingsOf(piece.Context);
                var title = headings.Count > 0 ? headings[0] : Path.GetFileNameWithoutExtension(path);
                chunks.Add(new Chunk(relative, title, headings, index++, WithoutLeadingHeadings(piece.Content)));
            }
        }
        var loadTime = watch.Elapsed;

        watch.Restart();
        var store = new InMemoryVectorStore(new InMemoryVectorStoreOptions { EmbeddingGenerator = embedder });
        var collection = store.GetCollection<string, ChunkRecord>("chunks");
        await collection.EnsureCollectionExistsAsync(cancellationToken);
        foreach (var batch in chunks.Chunk(16))
        {
            await collection.UpsertAsync(
                batch.Select(c => new ChunkRecord { Id = c.Id, Text = c.Text, Embedding = DocumentPrefix + c.SearchText }),
                cancellationToken);
        }

        return new LibraryIndex(collection, chunks) { LoadAndChunkTime = loadTime, EmbedTime = watch.Elapsed };
    }

    /// <summary>
    /// HeaderChunker repeats the heading lines at the top of every chunk. The Core <see cref="Chunk"/> keeps headings in
    /// its own field and adds them in SearchText, so the repeated lines are removed here to avoid saying them twice.
    /// </summary>
    private static string WithoutLeadingHeadings(string content)
    {
        var lines = content.Trim().Split('\n').SkipWhile(l => l.TrimStart().StartsWith('#') || string.IsNullOrWhiteSpace(l));
        return string.Join('\n', lines).Trim();
    }

    /// <summary>
    /// The library gives the heading path as one string such as "# Orbit API Guide ## Errors" (hash marks kept, one space between).
    /// Splitting it back into names is our own guess at its format: a heading that itself contains " # " would be cut wrongly.
    /// </summary>
    private static IReadOnlyList<string> HeadingsOf(string? context) =>
        string.IsNullOrWhiteSpace(context)
            ? []
            : System.Text.RegularExpressions.Regex.Split(context.Trim(), @"(?:^|\s)#{1,6}\s+")
                .Select(h => h.Trim()).Where(h => h.Length > 0).ToList();

    public async Task<IReadOnlyList<SearchHit>> VectorSearchAsync(string question, int top)
    {
        var hits = new List<SearchHit>();
        await foreach (var result in _collection.SearchAsync(QueryPrefix + question, top))
        {
            hits.Add(new SearchHit(_byId[result.Record.Id], (float)(result.Score ?? 0), hits.Count + 1));
        }
        return hits;
    }

    public async Task<IReadOnlyList<HybridHit>> HybridSearchAsync(string question, int topK = 5, int candidates = 20, int k = RankFusion.DefaultK) =>
        RankFusion.Fuse(await VectorSearchAsync(question, candidates), Keyword.Search(question, candidates), topK, k);
}
