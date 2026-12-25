using System.Diagnostics;
using System.Text.Json;
using LocalRag.Core.Answering;
using LocalRag.Core.Chunking;
using LocalRag.Core.Evaluation;
using LocalRag.Core.Ollama;
using LocalRag.Core.Search;
using LocalRag.Core.Storage;

namespace LocalRag.Eval;

// ---- what is written to eval/results/*.json ----

public sealed record MethodScores(double HitAt1, double HitAt5, double Mrr);

public sealed record SearchRow(
    string Id, string Type, string Question, int RightChunks,
    int? Vector, int? Keyword, int? Hybrid20, int? Hybrid60, int? Hybrid100);

public sealed record SearchRun(
    DateTime TimestampUtc,
    object Settings,
    int Chunks,
    int Documents,
    int AnswerableQuestions,
    bool HybridK60MatchesTheApp,
    IReadOnlyDictionary<string, MethodScores> Overall,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, MethodScores>> ByType,
    IReadOnlyList<SearchRow> Questions);

public sealed record AnswerRow(
    string Id, string Type, string Question,
    bool? RightChunkInTop5, string? Answer, string? CitationStatus,
    IReadOnlyList<int> ValidCitations, IReadOnlyList<int> InvalidCitations,
    bool? ContainsExpected, double Seconds, string? Error);

public sealed record AnswerRun(
    DateTime TimestampUtc,
    string ChatModel,
    int NumCtx,
    double Temperature,
    int Chunks,
    bool Finished,
    IReadOnlyList<AnswerRow> Questions);

/// <summary>
/// Step 10. Two measurements. <see cref="RunSearchAsync"/> scores the three searches and does not use the chat model.
/// <see cref="RunAnswersAsync"/> runs the whole pipeline, one question at a time, and checks refusals and citations.
/// </summary>
public static class Evaluator
{
    private const int Candidates = 20;
    private static readonly int[] Ks = [20, 60, 100];

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    // ------------------------------------------------------------------ search

    public static async Task RunSearchAsync(
        ISearchTarget snapshot, IReadOnlyList<EvalQuestion> questions, object settings, string resultsDirectory, string label = "")
    {
        var answerable = questions.Where(q => q.Answerable).ToList();
        var rows = new List<SearchRow>();
        var appMatches = true;

        foreach (var q in answerable)
        {
            bool IsRight(Chunk c) => EvidenceMatcher.Matches(c, q.Evidence!);
            var vectorHits = await snapshot.VectorSearchAsync(q.Question, Candidates);
            var keywordHits = snapshot.KeywordSearch(q.Question, Candidates);

            int? RankIn(IReadOnlyList<Chunk> list) => RankMetrics.RankOf(list, IsRight);
            var fused = Ks.ToDictionary(k => k, k => RankFusion.Fuse(vectorHits, keywordHits, Candidates, k));

            // The numbers must describe the real app, so check that its own searcher gives the same order as k = 60 here.
            var app = await snapshot.HybridSearchAsync(q.Question, Candidates, Candidates, RankFusion.DefaultK);
            appMatches &= app.Select(h => h.Chunk.Id).SequenceEqual(fused[60].Select(h => h.Chunk.Id));

            rows.Add(new SearchRow(
                q.Id, q.Type, q.Question, snapshot.Chunks.Count(IsRight),
                RankIn(vectorHits.Select(h => h.Chunk).ToList()),
                RankIn(keywordHits.Select(h => h.Chunk).ToList()),
                RankIn(fused[20].Select(h => h.Chunk).ToList()),
                RankIn(fused[60].Select(h => h.Chunk).ToList()),
                RankIn(fused[100].Select(h => h.Chunk).ToList())));
        }

        var methods = new (string Name, Func<SearchRow, int?> Rank)[]
        {
            ("vector", r => r.Vector),
            ("keyword", r => r.Keyword),
            ("hybrid k=20", r => r.Hybrid20),
            ("hybrid k=60 (app)", r => r.Hybrid60),
            ("hybrid k=100", r => r.Hybrid100),
        };

        MethodScores Score(IReadOnlyList<SearchRow> subset, Func<SearchRow, int?> rank)
        {
            var ranks = subset.Select(rank).ToList();
            return new MethodScores(RankMetrics.HitRate(ranks, 1), RankMetrics.HitRate(ranks, 5), RankMetrics.MeanReciprocalRank(ranks, Candidates));
        }

        var overall = methods.ToDictionary(m => m.Name, m => Score(rows, m.Rank));
        var types = rows.Select(r => r.Type).Distinct().ToList();
        var byType = types.ToDictionary(
            t => t,
            t => (IReadOnlyDictionary<string, MethodScores>)methods.ToDictionary(m => m.Name, m => Score(rows.Where(r => r.Type == t).ToList(), m.Rank)));

        // ---- print ----
        Console.WriteLine();
        Console.WriteLine($"Search quality on {answerable.Count} answerable questions, {snapshot.Chunks.Count} chunks. Ranks look at the top {Candidates} of each list.");
        Console.WriteLine();
        Console.WriteLine($"{"method",-20}{"hit@1",8}{"hit@5",8}{"MRR",8}");
        foreach (var (name, _) in methods)
        {
            var s = overall[name];
            Console.WriteLine($"{name,-20}{s.HitAt1,8:F3}{s.HitAt5,8:F3}{s.Mrr,8:F3}");
        }

        Console.WriteLine();
        Console.WriteLine("By question type (hit@5 / MRR):");
        Console.WriteLine($"{"type (n)",-22}" + string.Join("", methods.Select(m => $"{m.Name,-20}")));
        foreach (var type in types)
        {
            var n = rows.Count(r => r.Type == type);
            Console.WriteLine($"{$"{type} ({n})",-22}" + string.Join("", methods.Select(m =>
                $"{$"{byType[type][m.Name].HitAt5:F2} / {byType[type][m.Name].Mrr:F2}",-20}")));
        }

        Console.WriteLine();
        Console.WriteLine("Rank of the right chunk per question (- means not in the top 20):");
        Console.WriteLine($"{"id",-5}{"type",-13}{"vector",8}{"keyword",9}{"k=20",6}{"k=60",6}{"k=100",7}  question");
        foreach (var r in rows)
        {
            Console.WriteLine($"{r.Id,-5}{r.Type,-13}{Fmt(r.Vector),8}{Fmt(r.Keyword),9}{Fmt(r.Hybrid20),6}{Fmt(r.Hybrid60),6}{Fmt(r.Hybrid100),7}  {Short(r.Question, 60)}");
        }

        var misses = rows.Where(r => r.Hybrid60 is null or > 5).ToList();
        Console.WriteLine();
        if (misses.Count == 0)
        {
            Console.WriteLine("Every right chunk is in the top 5 of the app's hybrid search.");
        }
        else
        {
            Console.WriteLine($"The app's hybrid search (k=60) misses the top 5 for: {string.Join(", ", misses.Select(m => m.Id))}");
        }
        var undecided = new[] { "vector", "keyword", "hybrid k=60 (app)" }.All(n => overall[n].HitAt5 >= 1.0);
        if (undecided)
        {
            Console.WriteLine("NOTE: all three searches have hit@5 = 1.0. This test cannot tell them apart. Compare the MRR column, and add harder questions before claiming that one is better.");
        }
        Console.WriteLine(appMatches
            ? "Check passed: the hybrid k=60 numbers match what the app's own searcher returns."
            : "WARNING: the hybrid k=60 order here differs from the app's own searcher. Do not trust the hybrid numbers until this is explained.");

        var run = new SearchRun(
            DateTime.UtcNow, settings, snapshot.Chunks.Count, snapshot.Chunks.Select(c => c.DocumentPath).Distinct().Count(),
            answerable.Count, appMatches, overall, byType, rows);
        Console.WriteLine($"Saved {Save(resultsDirectory, Kind("search", label), run)}");
    }

    // ----------------------------------------------------------------- answers

    public static async Task RunAnswersAsync(
        ISearchTarget snapshot, Func<string, Task<IReadOnlyList<HybridHit>>> search, IReadOnlyList<EvalQuestion> questions, AnswerGenerator generator,
        OllamaOptions options, string resultsDirectory, string label = "")
    {
        var rows = new List<AnswerRow>();
        var file = ResultPath(resultsDirectory, Kind("answers", label));
        Console.WriteLine();
        Console.WriteLine($"Answering {questions.Count} questions one at a time with {options.ChatModel} (num_ctx {options.NumCtx}). The first one can be slow while the model loads.");

        foreach (var q in questions)
        {
            var watch = Stopwatch.StartNew();
            AnswerRow row;
            try
            {
                var hits = await search(q.Question);
                var answer = await generator.AnswerAsync(q.Question, hits);
                var rightInTop5 = q.Answerable ? hits.Any(h => EvidenceMatcher.Matches(h.Chunk, q.Evidence!)) : (bool?)null;
                bool? contains = q.AnswerContains is { Count: > 0 } ? AnswerChecks.ContainsAll(answer.Text, q.AnswerContains) : null;
                row = new AnswerRow(q.Id, q.Type, q.Question, rightInTop5, answer.Text, answer.Citations.Status.ToString(),
                    answer.Citations.Valid, answer.Citations.Invalid, contains, watch.Elapsed.TotalSeconds, null);
            }
            catch (OllamaException ex)
            {
                row = new AnswerRow(q.Id, q.Type, q.Question, null, null, null, [], [], null, watch.Elapsed.TotalSeconds, ex.Message);
            }
            rows.Add(row);

            var line = row.Error is not null
                ? $"ERROR {row.Error}"
                : $"{row.CitationStatus,-16} cited=[{string.Join(",", row.ValidCitations)}]" +
                  (row.InvalidCitations.Count > 0 ? $" INVALID=[{string.Join(",", row.InvalidCitations)}]" : "") +
                  $"  right-chunk-in-top5={YesNo(row.RightChunkInTop5)}  contains-expected={YesNo(row.ContainsExpected)}";
            Console.WriteLine($"{row.Id} {row.Type,-12} {row.Seconds,5:F1} s  {line}");
            if (row.Answer is not null)
            {
                Console.WriteLine($"      -> {Short(row.Answer.ReplaceLineEndings(" "), 200)}");
            }

            // Written after every question, so a stuck or closed run still leaves what it measured.
            WriteFile(file, new AnswerRun(DateTime.UtcNow, options.ChatModel, options.NumCtx, options.Temperature, snapshot.Chunks.Count, false, rows));
        }

        Summarize(rows);
        WriteFile(file, new AnswerRun(DateTime.UtcNow, options.ChatModel, options.NumCtx, options.Temperature, snapshot.Chunks.Count, true, rows));
        Console.WriteLine($"Saved {file}");
    }

    private static void Summarize(IReadOnlyList<AnswerRow> rows)
    {
        var good = rows.Where(r => r.Error is null).ToList();
        var answerable = good.Where(r => r.Type != QuestionTypes.Unanswerable).ToList();
        var unanswerable = good.Where(r => r.Type == QuestionTypes.Unanswerable).ToList();

        Console.WriteLine();
        Console.WriteLine("Summary");
        if (rows.Count != good.Count)
        {
            Console.WriteLine($"  {rows.Count - good.Count} question(s) failed with an Ollama error and are not counted: {string.Join(", ", rows.Where(r => r.Error is not null).Select(r => r.Id))}");
        }

        var refusedWrongly = answerable.Where(r => r.CitationStatus == nameof(CitationStatus.Refused)).ToList();
        var withExpected = answerable.Where(r => r.ContainsExpected is not null).ToList();
        var rightFound = answerable.Where(r => r.RightChunkInTop5 == true).ToList();
        Console.WriteLine($"  Answerable questions ({answerable.Count}):");
        Console.WriteLine($"    right chunk was in the top 5 sent to the model: {rightFound.Count}/{answerable.Count}");
        Console.WriteLine($"    refused although the answer exists:            {refusedWrongly.Count}" + Ids(refusedWrongly));
        Console.WriteLine($"    citations all valid (Cited):                    {answerable.Count(r => r.CitationStatus == nameof(CitationStatus.Cited))}/{answerable.Count}");
        var invalid = answerable.Where(r => r.CitationStatus == nameof(CitationStatus.InvalidCitations)).ToList();
        var none = answerable.Where(r => r.CitationStatus == nameof(CitationStatus.NoCitations)).ToList();
        Console.WriteLine($"    cited a source that does not exist:             {invalid.Count}" + Ids(invalid));
        Console.WriteLine($"    gave no citation:                               {none.Count}" + Ids(none));
        Console.WriteLine($"    answer contains the expected words:             {withExpected.Count(r => r.ContainsExpected == true)}/{withExpected.Count}");
        var rightAndChecked = withExpected.Where(r => r.RightChunkInTop5 == true).ToList();
        Console.WriteLine($"      only where the right chunk was sent:          {rightAndChecked.Count(r => r.ContainsExpected == true)}/{rightAndChecked.Count}  (a miss here is the model's fault, not the search's)");

        var refused = unanswerable.Where(r => r.CitationStatus == nameof(CitationStatus.Refused)).ToList();
        Console.WriteLine($"  Unanswerable questions ({unanswerable.Count}):");
        Console.WriteLine($"    refused correctly:                              {refused.Count}/{unanswerable.Count}");
        foreach (var r in unanswerable.Except(refused))
        {
            Console.WriteLine($"    DID NOT REFUSE {r.Id}: {Short((r.Answer ?? "").ReplaceLineEndings(" "), 160)}");
        }

        if (good.Count > 0)
        {
            Console.WriteLine($"  Time per answer: mean {good.Average(r => r.Seconds):F1} s, slowest {good.Max(r => r.Seconds):F1} s (the first includes loading the model)");
        }
        Console.WriteLine("  This is ONE run of a small model. Run it again before you trust a single refusal or a single miss.");
    }

    // ----------------------------------------------------------------- helpers

    private static string Kind(string kind, string label) => label.Length == 0 ? kind : $"{kind}-{label}";

    private static string Fmt(int? rank) => rank?.ToString() ?? "-";

    private static string YesNo(bool? value) => value is null ? "n/a" : value.Value ? "yes" : "NO";

    private static string Ids(IReadOnlyList<AnswerRow> rows) => rows.Count == 0 ? "" : $"  ({string.Join(", ", rows.Select(r => r.Id))})";

    private static string Short(string text, int max) => text.Length <= max ? text : text[..max] + "...";

    private static string ResultPath(string directory, string kind) =>
        Path.Combine(directory, $"{kind}-{DateTime.Now:yyyyMMdd-HHmmss}.json");

    private static string Save<T>(string directory, string kind, T run)
    {
        var path = ResultPath(directory, kind);
        WriteFile(path, run);
        return path;
    }

    private static void WriteFile<T>(string path, T run)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(run, JsonOptions));
    }
}
