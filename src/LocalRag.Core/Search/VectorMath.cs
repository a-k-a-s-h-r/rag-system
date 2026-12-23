namespace LocalRag.Core.Search;

public static class VectorMath
{
    /// <summary>
    /// Returns a copy of the vector scaled to length 1. After this, the dot product of two vectors is their cosine similarity.
    /// A vector of only zeros has no direction, so it is returned unchanged (all its scores will be 0).
    /// </summary>
    public static float[] Normalize(float[] vector)
    {
        double sumOfSquares = 0;
        foreach (var x in vector)
        {
            sumOfSquares += (double)x * x;
        }

        var length = Math.Sqrt(sumOfSquares);
        var result = new float[vector.Length];
        if (length == 0)
        {
            return result;
        }
        for (var i = 0; i < vector.Length; i++)
        {
            result[i] = (float)(vector[i] / length);
        }
        return result;
    }

    /// <summary>Multiplies the two vectors number by number and adds everything up.</summary>
    public static float Dot(float[] a, float[] b)
    {
        if (a.Length != b.Length)
        {
            throw new ArgumentException($"Vectors must have the same length, but got {a.Length} and {b.Length}.");
        }

        double sum = 0;
        for (var i = 0; i < a.Length; i++)
        {
            sum += (double)a[i] * b[i];
        }
        return (float)sum;
    }
}
