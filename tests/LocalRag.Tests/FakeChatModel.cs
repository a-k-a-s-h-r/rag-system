using LocalRag.Core;

namespace LocalRag.Tests;

/// <summary>A pretend chat model. It returns a fixed reply and remembers the messages it was asked.</summary>
internal sealed class FakeChatModel(string reply) : IChatModel
{
    public List<IReadOnlyList<ChatMessage>> Calls { get; } = [];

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
        yield return reply;
    }
}
