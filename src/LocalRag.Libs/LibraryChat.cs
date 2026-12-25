using System.Runtime.CompilerServices;
using LocalRag.Core;
using LocalRag.Core.Ollama;
using Microsoft.Extensions.AI;
using OllamaSharp.Models;
using OllamaSharp.Models.Chat;
using AiChatMessage = Microsoft.Extensions.AI.ChatMessage;
using AiChatRole = Microsoft.Extensions.AI.ChatRole;

namespace LocalRag.Libs;

/// <summary>
/// Lets the hand-built answer code (prompt, citation check) talk to a Microsoft.Extensions.AI <see cref="IChatClient"/>.
/// The prompt and the citation check are reused unchanged, only the model call is the library's.
/// </summary>
/// <remarks>
/// <see cref="ChatOptions"/> has no field for the context size. Without it Ollama uses its own small default,
/// which can cut the prompt without any error. So num_ctx and temperature are passed as an OllamaSharp request.
/// </remarks>
public sealed class LibraryChat(IChatClient client, OllamaOptions options) : IChatModel
{
    private ChatOptions CreateOptions() => new()
    {
        ModelId = options.ChatModel,
        Temperature = (float)options.Temperature,
        RawRepresentationFactory = _ => new ChatRequest
        {
            Model = options.ChatModel,
            Options = new RequestOptions { NumCtx = options.NumCtx, Temperature = (float)options.Temperature },
        },
    };

    private static List<AiChatMessage> Convert(IReadOnlyList<LocalRag.Core.ChatMessage> messages) =>
        messages.Select(m => new AiChatMessage(new AiChatRole(m.Role), m.Content)).ToList();

    public async Task<string> AskAsync(IReadOnlyList<LocalRag.Core.ChatMessage> messages, CancellationToken cancellationToken = default)
    {
        var response = await client.GetResponseAsync(Convert(messages), CreateOptions(), cancellationToken);
        return response.Text;
    }

    public async IAsyncEnumerable<string> StreamAsync(
        IReadOnlyList<LocalRag.Core.ChatMessage> messages, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var update in client.GetStreamingResponseAsync(Convert(messages), CreateOptions(), cancellationToken))
        {
            if (!string.IsNullOrEmpty(update.Text))
            {
                yield return update.Text;
            }
        }
    }
}
