using LocalRag.Core;
using LocalRag.Core.Ollama;

// Step 1 smoke test: needs Ollama running.
//   dotnet run --project src/LocalRag.Eval -- smoke
// The quality measurements from Step 10 will be added to this program later.

if (args.Length == 0 || args[0] != "smoke")
{
    Console.WriteLine("Usage: dotnet run --project src/LocalRag.Eval -- smoke");
    return;
}

var options = new OllamaOptions();
using var http = options.CreateHttpClient();
var embedder = new OllamaEmbeddingModel(http, options);
var chat = new OllamaChatModel(http, options);

try
{
    Console.WriteLine($"Embedding with {options.EmbeddingModel}...");
    var vector = await embedder.EmbedAsync("search_query: How many vacation days do I get?");
    Console.WriteLine($"Vector has {vector.Length} numbers. First five: {string.Join(", ", vector.Take(5).Select(v => v.ToString("F4")))}");

    Console.WriteLine();
    Console.WriteLine($"Chatting with {options.ChatModel} (whole reply):");
    Console.WriteLine(await chat.AskAsync([ChatMessage.User("Say hello in five words.")]));

    Console.WriteLine();
    Console.WriteLine($"Chatting with {options.ChatModel} (streamed):");
    await foreach (var piece in chat.StreamAsync([ChatMessage.User("In one short sentence, what is an embedding?")]))
    {
        Console.Write(piece);
    }
    Console.WriteLine();
}
catch (OllamaException ex)
{
    Console.WriteLine($"Problem: {ex.Message}");
    Environment.ExitCode = 1;
}
