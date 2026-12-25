using System.Runtime.CompilerServices;
using System.Text;
using LocalRag.Core.Search;

namespace LocalRag.Core.Answering;

/// <param name="Text">What the model wrote (or the fixed sentence if there were no sources). Never changed after the model returned it.</param>
/// <param name="Sources">The hits given to the model. Source [n] in the text is <c>Sources[n - 1]</c>.</param>
/// <param name="Citations">The result of the citation check.</param>
public sealed record Answer(string Text, IReadOnlyList<HybridHit> Sources, CitationCheck Citations);

/// <summary>
/// Turns search hits into an answer with citations: builds the prompt, asks the chat model,
/// then checks the citations. It does not search. The caller gives it the hits.
/// <see cref="AnswerAsync"/> waits for the whole reply. <see cref="StreamAsync"/> hands out the pieces as they come.
/// </summary>
public sealed class AnswerGenerator(IChatModel chat)
{
    public async Task<Answer> AnswerAsync(
        string question,
        IReadOnlyList<HybridHit> sources,
        CancellationToken cancellationToken = default)
    {
        Validate(question, sources);

        if (sources.Count == 0)
        {
            return NoSources(sources);
        }

        var messages = PromptBuilder.Build(question, sources.Select(s => s.Chunk).ToList());
        var text = (await chat.AskAsync(messages, cancellationToken)).Trim();
        return new Answer(text, sources, CitationChecker.Check(text, sources.Count));
    }

    /// <summary>
    /// The same answer, piece by piece: one <see cref="SourcesEvent"/>, then a <see cref="TokenEvent"/> for every piece
    /// the model writes, then one <see cref="DoneEvent"/> with the trimmed text and the citation check.
    /// The check can only run at the end, because a citation may be written at any point.
    /// If the model fails half way, the exception comes out of the enumeration after the pieces that were already sent.
    /// </summary>
    public async IAsyncEnumerable<AnswerEvent> StreamAsync(
        string question,
        IReadOnlyList<HybridHit> sources,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Validate(question, sources);

        yield return new SourcesEvent(sources);

        if (sources.Count == 0)
        {
            yield return new TokenEvent(PromptBuilder.NotFoundSentence);
            yield return new DoneEvent(NoSources(sources));
            yield break;
        }

        var messages = PromptBuilder.Build(question, sources.Select(s => s.Chunk).ToList());
        var all = new StringBuilder();
        await foreach (var piece in chat.StreamAsync(messages, cancellationToken))
        {
            all.Append(piece);
            yield return new TokenEvent(piece);
        }

        var text = all.ToString().Trim();
        yield return new DoneEvent(new Answer(text, sources, CitationChecker.Check(text, sources.Count)));
    }

    private static void Validate(string question, IReadOnlyList<HybridHit> sources)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        ArgumentNullException.ThrowIfNull(sources);
    }

    // With no sources there is nothing the model could use, so there is no point in asking it.
    private static Answer NoSources(IReadOnlyList<HybridHit> sources) =>
        new(PromptBuilder.NotFoundSentence, sources, CitationChecker.Check(PromptBuilder.NotFoundSentence, 0));
}
