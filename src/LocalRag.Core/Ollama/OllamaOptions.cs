namespace LocalRag.Core.Ollama;

/// <summary>Settings for talking to Ollama. Can be changed in appsettings later.</summary>
public sealed class OllamaOptions
{
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string ChatModel { get; set; } = "llama3.2:3b";
    public string EmbeddingModel { get; set; } = "nomic-embed-text";

    /// <summary>How many tokens (word pieces) the model can read at once. Ollama's default is too small for our prompts.</summary>
    public int NumCtx { get; set; } = 8192;

    /// <summary>0 means steadier, less random answers.</summary>
    public double Temperature { get; set; } = 0;

    /// <summary>A first answer on a CPU can take minutes, so this is long.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Builds an HttpClient that is ready to call Ollama.</summary>
    public HttpClient CreateHttpClient() => new()
    {
        BaseAddress = new Uri(BaseUrl),
        Timeout = Timeout,
    };
}
