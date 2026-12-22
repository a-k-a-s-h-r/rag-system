namespace LocalRag.Core;

/// <summary>One message in a chat. Role is "system", "user" or "assistant".</summary>
public sealed record ChatMessage(string Role, string Content)
{
    public static ChatMessage System(string content) => new("system", content);
    public static ChatMessage User(string content) => new("user", content);
    public static ChatMessage Assistant(string content) => new("assistant", content);
}

/// <summary>A chat model that writes a reply, either all at once or piece by piece.</summary>
public interface IChatModel
{
    /// <summary>Waits until the model has finished, then returns the whole reply.</summary>
    Task<string> AskAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default);

    /// <summary>Returns the reply in small pieces, as the model writes it.</summary>
    IAsyncEnumerable<string> StreamAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default);
}
