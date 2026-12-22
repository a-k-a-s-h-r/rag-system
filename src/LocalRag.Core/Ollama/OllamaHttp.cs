using System.Net;

namespace LocalRag.Core.Ollama;

/// <summary>Shared request code, so both clients give the same helpful errors.</summary>
internal static class OllamaHttp
{
    public static async Task<HttpResponseMessage> PostAsync(
        HttpClient http, string path, HttpContent content, string model, bool streaming, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = content };
            var completion = streaming ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead;
            response = await http.SendAsync(request, completion, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new OllamaException(
                $"Could not reach Ollama at {http.BaseAddress}. Is the Ollama app running?", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new OllamaException(
                "Ollama did not answer in time. The model may still be loading; try again or raise the timeout.", ex);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        var body = await response.Content.ReadAsStringAsync(ct);
        response.Dispose();
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new OllamaException($"Ollama does not have the model '{model}'. Run: ollama pull {model}");
        }
        throw new OllamaException($"Ollama returned {(int)response.StatusCode}: {body}");
    }
}
