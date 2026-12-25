using System.Net.ServerSentEvents;
using LocalRag.Core;
using LocalRag.Core.Answering;
using LocalRag.Core.Documents;
using LocalRag.Core.Ollama;
using LocalRag.Core.Storage;
using LocalRag.Core.Web;

namespace LocalRag.Api;

public static class ApiEndpoints
{
    private const int MaxQuestionLength = 1000;

    public static void MapApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/status", Status);
        api.MapGet("/search", Search);
        api.MapPost("/ask", Ask);
        api.MapPost("/documents", Upload);
        api.MapPost("/ingest", Ingest);
    }

    // ---- GET /api/status ----

    private static async Task<IResult> Status(
        SnapshotHolder holder, HttpClient http, OllamaOptions options, AppPaths paths, CancellationToken ct)
    {
        var snapshot = holder.Current;
        var health = await OllamaHealth.CheckAsync(http, options, cancellationToken: ct);
        return TypedResults.Ok(new
        {
            ready = snapshot is not null,
            indexVersion = snapshot?.Version,
            chunks = snapshot?.Chunks.Count,
            documents = snapshot?.Chunks.Select(c => c.DocumentPath).Distinct().Count(),
            chatModel = options.ChatModel,
            embeddingModel = options.EmbeddingModel,
            ollama = new { ok = health.Ok, reachable = health.Reachable, missingModels = health.MissingModels, message = health.Message },
            upload = new { maxBytes = UploadValidator.MaxBytes, extensions = DocumentLoader.SupportedExtensions },
        });
    }

    // ---- GET /api/search?q=...&topK=5 ----

    private static async Task<IResult> Search(string? q, int? topK, SnapshotHolder holder, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Length > MaxQuestionLength)
        {
            return Error(400, $"Give a question in 'q', up to {MaxQuestionLength} characters.");
        }
        if (topK is < 1 or > 20)
        {
            return Error(400, "topK must be between 1 and 20.");
        }
        var snapshot = holder.Current;
        if (snapshot is null)
        {
            return NotReady();
        }

        try
        {
            var hits = await snapshot.SearchAsync(q, topK ?? 5, cancellationToken: ct);
            return TypedResults.Ok(new
            {
                question = q,
                indexVersion = snapshot.Version,
                hits = hits.Select((hit, i) => SourceDto.From(i + 1, hit)).ToList(),
            });
        }
        catch (OllamaException ex)
        {
            return Error(503, ex.Message);
        }
    }

    // ---- POST /api/ask  (answer as Server-Sent Events) ----

    private static async Task<IResult> Ask(
        AskRequest? request, SnapshotHolder holder, AnswerGenerator generator, CancellationToken ct)
    {
        var question = request?.Question?.Trim();
        if (string.IsNullOrEmpty(question) || question.Length > MaxQuestionLength)
        {
            return Error(400, $"Send {{\"question\": \"...\"}} with a question of up to {MaxQuestionLength} characters.");
        }
        var snapshot = holder.Current;
        if (snapshot is null)
        {
            return NotReady();
        }

        // The search runs BEFORE the stream starts, so a problem with Ollama is a normal error reply, not a broken stream.
        IReadOnlyList<LocalRag.Core.Search.HybridHit> hits;
        try
        {
            hits = await snapshot.SearchAsync(question, cancellationToken: ct);
        }
        catch (OllamaException ex)
        {
            return Error(503, ex.Message);
        }

        return TypedResults.ServerSentEvents(ToServerEvents(generator.StreamAsync(question, hits, ct), ct));
    }

    /// <summary>Turns answer events into SSE items: sources, token, done, or error.</summary>
    private static async IAsyncEnumerable<SseItem<object>> ToServerEvents(
        IAsyncEnumerable<AnswerEvent> events,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await using var enumerator = events.GetAsyncEnumerator(ct);
        while (true)
        {
            AnswerEvent? current = null;
            string? failure = null;
            try
            {
                if (!await enumerator.MoveNextAsync())
                {
                    yield break;
                }
                current = enumerator.Current;
            }
            catch (OperationCanceledException)
            {
                yield break; // the browser went away
            }
            catch (OllamaException ex)
            {
                failure = ex.Message;
            }

            if (failure is not null)
            {
                // The stream has already started, so the status code can no longer change. Say it as an event.
                yield return new SseItem<object>(new ErrorDto(failure), "error");
                yield break;
            }

            yield return current switch
            {
                SourcesEvent s => new SseItem<object>(s.Sources.Select((hit, i) => SourceDto.From(i + 1, hit)).ToList(), "sources"),
                TokenEvent t => new SseItem<object>(t.Text, "token"),
                DoneEvent d => new SseItem<object>(new DoneDto(d.Answer.Text, CitationDto.From(d.Answer.Citations)), "done"),
                _ => throw new InvalidOperationException($"Unknown event {current!.GetType().Name}."),
            };
        }
    }

    // ---- POST /api/documents  (multipart form with one file) ----

    private static async Task<IResult> Upload(HttpRequest request, AppPaths paths, ILogger<AppPaths> log, CancellationToken ct)
    {
        if (!request.HasFormContentType)
        {
            return Error(400, "Send a multipart form with one file in a field named 'file'.");
        }
        var form = await request.ReadFormAsync(ct);
        if (form.Files.Count != 1 || form.Files["file"] is not { } file)
        {
            return Error(400, "Send exactly one file, in a form field named 'file'.");
        }

        var start = new byte[UploadValidator.BytesNeeded];
        int read;
        await using (var peek = file.OpenReadStream())
        {
            read = await peek.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, ct);
        }
        var check = UploadValidator.Check(file.FileName, file.Length, start.AsSpan(0, read));
        if (!check.Ok)
        {
            return Error(400, check.Error!);
        }

        // Defence in depth: whatever the name rules say, the final path must be directly inside the documents folder.
        var directory = Path.GetFullPath(paths.DocumentsDirectory);
        var target = Path.GetFullPath(Path.Combine(directory, file.FileName));
        if (!string.Equals(Path.GetDirectoryName(target), directory.TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal))
        {
            return Error(400, "The file name is not allowed.");
        }

        // Write to a hidden temporary file first (the loader skips names that start with a dot), then move it into place.
        var temporary = Path.Combine(directory, $".upload-{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(directory);
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await using (var input = file.OpenReadStream())
            {
                await input.CopyToAsync(output, ct);
            }
            var replaced = File.Exists(target);
            File.Move(temporary, target, overwrite: true);
            log.LogInformation("Saved upload {Name} ({Bytes} bytes, replaced: {Replaced})", file.FileName, file.Length, replaced);
            return TypedResults.Json(
                new { name = file.FileName, bytes = file.Length, replaced, note = "Saved. Run the index update (POST /api/ingest) to make it searchable." },
                statusCode: 201);
        }
        catch (IOException ex)
        {
            log.LogWarning(ex, "Could not save upload {Name}", file.FileName);
            return Error(409, "The file could not be saved. It may be in use. Try again in a moment.");
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    // ---- POST /api/ingest ----

    private static async Task<IResult> Ingest(SnapshotHolder holder, ILogger<SnapshotHolder> log, IHostApplicationLifetime lifetime)
    {
        try
        {
            // Not tied to the browser request: an update that has started should finish even if the page is closed.
            var result = await holder.RefreshAsync(message => log.LogInformation("{Message}", message), lifetime.ApplicationStopping);
            return TypedResults.Ok(new
            {
                source = result.Source.ToString(),
                reason = result.Reason,
                replaced = result.Replaced,
                indexVersion = result.Snapshot.Version,
                chunks = result.Snapshot.Chunks.Count,
            });
        }
        catch (OllamaException ex)
        {
            return Error(503, ex.Message);
        }
        catch (DirectoryNotFoundException ex)
        {
            return Error(500, ex.Message);
        }
    }

    // ---- helpers ----

    private static IResult Error(int status, string message) => TypedResults.Json(new ErrorDto(message), statusCode: status);

    private static IResult NotReady() => Error(503,
        "The index is not ready yet. Check that Ollama is running, then call POST /api/ingest (or press 'Update index' on the page).");
}
