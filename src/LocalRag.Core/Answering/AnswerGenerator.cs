using LocalRag.Core.Search;

namespace LocalRag.Core.Answering;

/// <param name="Text">What the model wrote (or the fixed sentence if there were no sources). Never changed after the model returned it.</param>
/// <param name="Sources">The hits given to the model. Source [n] in the text is <c>Sources[n - 1]</c>.</param>
/// <param name="Citations">The result of the citation check.</param>
public sealed record Answer(string Text, IReadOnlyList<HybridHit> Sources, CitationCheck Citations);

/// <summary>
/// Turns search hits into an answer with citations: builds the prompt, asks the chat model once,
/// then checks the citations. It does not search. The caller gives it the hits.
/// </summary>
public sealed class AnswerGenerator(IChatModel chat)
{
    public async Task<Answer> AnswerAsync(
        string question,
        IReadOnlyList<HybridHit> sources,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        ArgumentNullException.ThrowIfNull(sources);

        // With no sources there is nothing the model could use, so there is no point in asking it.
        if (sources.Count == 0)
        {
            return new Answer(PromptBuilder.NotFoundSentence, sources, CitationChecker.Check(PromptBuilder.NotFoundSentence, 0));
        }

        var messages = PromptBuilder.Build(question, sources.Select(s => s.Chunk).ToList());
        var text = (await chat.AskAsync(messages, cancellationToken)).Trim();
        return new Answer(text, sources, CitationChecker.Check(text, sources.Count));
    }
}
