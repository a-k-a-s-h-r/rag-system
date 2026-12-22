namespace LocalRag.Core.Ollama;

/// <summary>Ollama could not be reached, or it refused the request. The message says what to do.</summary>
public sealed class OllamaException(string message, Exception? inner = null) : Exception(message, inner);
