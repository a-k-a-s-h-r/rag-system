namespace LocalRag.Core;

/// <summary>
/// Turns text into a vector (a list of numbers). Texts with similar meaning get similar vectors.
/// </summary>
public interface IEmbeddingModel
{
    /// <summary>Embeds several texts in one request. The result has one vector per input, in the same order.</summary>
    Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default);
}

public static class EmbeddingModelExtensions
{
    /// <summary>Embeds one text.</summary>
    public static async Task<float[]> EmbedAsync(this IEmbeddingModel model, string text, CancellationToken cancellationToken = default)
    {
        var vectors = await model.EmbedAsync([text], cancellationToken);
        return vectors[0];
    }
}
