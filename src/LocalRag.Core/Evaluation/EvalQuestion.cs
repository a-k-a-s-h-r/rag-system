using System.Text.Json;
using System.Text.Json.Serialization;
using LocalRag.Core.Chunking;

namespace LocalRag.Core.Evaluation;

/// <summary>The kinds of test question. The kind shows which part of the search a question is hard for.</summary>
public static class QuestionTypes
{
    /// <summary>Uses the words of the document.</summary>
    public const string Exact = "exact";

    /// <summary>Says the same thing in other words, so keyword search has little to match.</summary>
    public const string Paraphrase = "paraphrase";

    /// <summary>About an error code or another exact name, where keyword search is expected to be strong.</summary>
    public const string Identifier = "identifier";

    /// <summary>The documents do not contain the answer. The right behaviour is to refuse.</summary>
    public const string Unanswerable = "unanswerable";

    public static readonly IReadOnlyList<string> All = [Exact, Paraphrase, Identifier, Unanswerable];
}

/// <param name="Id">A short unique name such as "q05".</param>
/// <param name="Type">One of <see cref="QuestionTypes"/>.</param>
/// <param name="Question">The question as a user would type it.</param>
/// <param name="Evidence">
/// A piece of text that the right chunk must contain. Case and spacing are ignored. Null for unanswerable questions.
/// </param>
/// <param name="AnswerContains">
/// Words that a correct answer must contain, for example "400". A weak check: it can catch a clearly wrong answer,
/// but it cannot prove that an answer is right. Optional.
/// </param>
public sealed record EvalQuestion(
    string Id,
    string Type,
    string Question,
    string? Evidence = null,
    IReadOnlyList<string>? AnswerContains = null)
{
    [JsonIgnore]
    public bool Answerable => Type != QuestionTypes.Unanswerable;
}

/// <summary>Reads the question file and checks that the test itself is sound.</summary>
public static class QuestionFile
{
    private sealed record Content(List<EvalQuestion>? Questions);

    public static IReadOnlyList<EvalQuestion> Load(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"The question file does not exist: {path}", path);
        }
        return Parse(File.ReadAllText(path));
    }

    public static IReadOnlyList<EvalQuestion> Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Content>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))?.Questions
                ?? throw new InvalidDataException("The question file has no \"questions\" list.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"The question file is not valid: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Looks for mistakes in the test, not in the search. An empty list means the test is sound.
    /// The most important check: every evidence text must be found in at least one chunk.
    /// Otherwise a changed document would make a question impossible, and the result would blame the search.
    /// </summary>
    public static IReadOnlyList<string> Validate(IReadOnlyList<EvalQuestion> questions, IReadOnlyList<Chunk> chunks)
    {
        var problems = new List<string>();
        if (questions.Count == 0)
        {
            problems.Add("There are no questions.");
        }
        if (questions.Count > 0 && !questions.Any(q => q.Answerable))
        {
            problems.Add("There is no answerable question, so search quality cannot be measured.");
        }

        foreach (var duplicate in questions.GroupBy(q => q.Id).Where(g => g.Count() > 1))
        {
            problems.Add($"The id '{duplicate.Key}' is used {duplicate.Count()} times.");
        }

        foreach (var q in questions)
        {
            var name = string.IsNullOrWhiteSpace(q.Id) ? "(no id)" : q.Id;
            if (string.IsNullOrWhiteSpace(q.Id))
            {
                problems.Add("A question has no id.");
            }
            if (string.IsNullOrWhiteSpace(q.Question))
            {
                problems.Add($"{name}: the question text is empty.");
            }
            if (!QuestionTypes.All.Contains(q.Type))
            {
                problems.Add($"{name}: the type '{q.Type}' is not one of {string.Join(", ", QuestionTypes.All)}.");
                continue;
            }
            if (q.Answerable && string.IsNullOrWhiteSpace(q.Evidence))
            {
                problems.Add($"{name}: an answerable question needs an evidence text.");
            }
            else if (!q.Answerable && !string.IsNullOrWhiteSpace(q.Evidence))
            {
                problems.Add($"{name}: an unanswerable question must not have an evidence text.");
            }
            else if (q.Answerable && !chunks.Any(c => EvidenceMatcher.Matches(c, q.Evidence!)))
            {
                problems.Add($"{name}: the evidence text \"{q.Evidence}\" is not in any chunk. The document may have changed.");
            }
        }
        return problems;
    }
}
