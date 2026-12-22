using System.Net;
using System.Text.Json;
using LocalRag.Core;
using LocalRag.Core.Ollama;

namespace LocalRag.Tests;

public class OllamaClientTests
{
    private static readonly OllamaOptions Options = new() { BaseUrl = "http://fake-ollama" };

    private static HttpClient ClientFor(FakeHttpHandler handler) =>
        new(handler) { BaseAddress = new Uri(Options.BaseUrl) };

    [Fact]
    public async Task Embed_returns_one_vector_per_text_and_sends_model_and_input()
    {
        var handler = new FakeHttpHandler((_, _) =>
            FakeHttpHandler.Json("""{"model":"nomic-embed-text","embeddings":[[0.1,0.2],[0.3,0.4]]}"""));
        var model = new OllamaEmbeddingModel(ClientFor(handler), Options);

        var vectors = await model.EmbedAsync(["a", "b"]);

        Assert.Equal(2, vectors.Count);
        Assert.Equal([0.3f, 0.4f], vectors[1]);
        Assert.Equal("/api/embed", handler.LastPath);
        using var sent = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.Equal("nomic-embed-text", sent.RootElement.GetProperty("model").GetString());
        Assert.Equal(2, sent.RootElement.GetProperty("input").GetArrayLength());
    }

    [Fact]
    public async Task Embed_single_text_helper_returns_one_vector()
    {
        var handler = new FakeHttpHandler((_, _) =>
            FakeHttpHandler.Json("""{"embeddings":[[1,2,3]]}"""));
        var model = new OllamaEmbeddingModel(ClientFor(handler), Options);

        var vector = await model.EmbedAsync("hello");

        Assert.Equal([1f, 2f, 3f], vector);
    }

    [Fact]
    public async Task Embed_throws_when_vector_count_does_not_match()
    {
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json("""{"embeddings":[[1]]}"""));
        var model = new OllamaEmbeddingModel(ClientFor(handler), Options);

        await Assert.ThrowsAsync<OllamaException>(() => model.EmbedAsync(["a", "b"]));
    }

    [Fact]
    public async Task Chat_streams_pieces_in_order()
    {
        const string lines =
            """
            {"message":{"role":"assistant","content":"Hel"},"done":false}
            {"message":{"role":"assistant","content":"lo"},"done":false}
            {"message":{"role":"assistant","content":""},"done":true}
            """;
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(lines));
        var model = new OllamaChatModel(ClientFor(handler), Options);

        var pieces = new List<string>();
        await foreach (var piece in model.StreamAsync([ChatMessage.User("hi")]))
        {
            pieces.Add(piece);
        }

        Assert.Equal(["Hel", "lo"], pieces);
    }

    [Fact]
    public async Task AskAsync_sends_stream_false_and_returns_the_whole_reply()
    {
        var handler = new FakeHttpHandler((_, _) =>
            FakeHttpHandler.Json("""{"message":{"role":"assistant","content":"Hello"},"done":true}"""));
        var model = new OllamaChatModel(ClientFor(handler), Options);

        var reply = await model.AskAsync([ChatMessage.User("hi")]);

        Assert.Equal("Hello", reply);
        using var sent = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.False(sent.RootElement.GetProperty("stream").GetBoolean());
    }

    [Fact]
    public async Task Chat_sends_num_ctx_and_temperature()
    {
        var handler = new FakeHttpHandler((_, _) =>
            FakeHttpHandler.Json("""{"message":{"role":"assistant","content":"x"},"done":true}"""));
        var model = new OllamaChatModel(ClientFor(handler), Options);

        await model.AskAsync([ChatMessage.System("be brief"), ChatMessage.User("hi")]);

        Assert.Equal("/api/chat", handler.LastPath);
        using var sent = JsonDocument.Parse(handler.LastRequestBody!);
        var root = sent.RootElement;
        Assert.Equal("llama3.2:3b", root.GetProperty("model").GetString());
        Assert.Equal(8192, root.GetProperty("options").GetProperty("num_ctx").GetInt32());
        Assert.Equal(0, root.GetProperty("options").GetProperty("temperature").GetDouble());
        Assert.Equal("system", root.GetProperty("messages")[0].GetProperty("role").GetString());
    }

    [Fact]
    public async Task Missing_model_gives_a_pull_hint()
    {
        var handler = new FakeHttpHandler((_, _) =>
            FakeHttpHandler.Json("""{"error":"model not found"}""", HttpStatusCode.NotFound));
        var model = new OllamaChatModel(ClientFor(handler), Options);

        var ex = await Assert.ThrowsAsync<OllamaException>(() => model.AskAsync([ChatMessage.User("hi")]));

        Assert.Contains("ollama pull llama3.2:3b", ex.Message);
    }

    [Fact]
    public async Task Ollama_being_off_gives_a_helpful_message()
    {
        var handler = new FakeHttpHandler((_, _) => throw new HttpRequestException("connection refused"));
        var model = new OllamaEmbeddingModel(ClientFor(handler), Options);

        var ex = await Assert.ThrowsAsync<OllamaException>(() => model.EmbedAsync("hi"));

        Assert.Contains("Is the Ollama app running", ex.Message);
    }
}
