using LocalRag.Core;

namespace LocalRag.Tests;

/// <summary>A pretend chat model. It returns a fixed reply and remembers the messages it was asked.</summary>
internal sealed class FakeChatModel(string reply) : IChatModel
{
    public List<IReadOnlyList<ChatMessage>> Calls { get; } = [];

    /// <summary>If true, streaming throws after the last piece, like Ollama stopping half way.</summary>
    public bool FailAfterPieces { get; init; }

    public Task<string> AskAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
    {
        Calls.Add(messages);
        return Task.FromResult(reply);
    }

    public async IAsyncEnumerable<string> StreamAsync(
        IReadOnlyList<ChatMessage> messages,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Calls.Add(messages);
        await Task.CompletedTask;
        // Hand out the reply in pieces of 5 characters, like a model that writes a little at a time.
        for (var i = 0; i < reply.Length; i += 5)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return reply.Substring(i, Math.Min(5, reply.Length - i));
        }
        if (FailAfterPieces)
        {
            throw new LocalRag.Core.Ollama.OllamaException("The model stopped.");
        }
    }
}
