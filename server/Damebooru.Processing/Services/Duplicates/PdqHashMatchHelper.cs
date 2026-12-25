using System.Buffers.Binary;
using System.Numerics;

namespace Damebooru.Processing.Services.Duplicates;

internal readonly record struct PdqHashWords(ulong W0, ulong W1, ulong W2, ulong W3)
{
    internal static PdqHashWords FromBytes(ReadOnlySpan<byte> hash)
        => new(
            BinaryPrimitives.ReadUInt64BigEndian(hash),
            BinaryPrimitives.ReadUInt64BigEndian(hash[8..]),
            BinaryPrimitives.ReadUInt64BigEndian(hash[16..]),
            BinaryPrimitives.ReadUInt64BigEndian(hash[24..]));
}

internal static class PdqHashMatchHelper
{
    /// <summary>Null if either post has no hash, like a video.</summary>
    internal static int? GetSimilarityPercent(byte[]? left, byte[]? right)
        => left != null && right != null
            ? ToSimilarityPercent(Distance(PdqHashWords.FromBytes(left), PdqHashWords.FromBytes(right)))
            : null;

    internal static bool TryComputeSimilarity(
        PdqHashWords left,
        PdqHashWords right,
        int similarityThresholdPercent,
        out int similarityPercent)
    {
        var distance = Distance(left, right);
        if (distance > MaxDistance(similarityThresholdPercent))
        {
            similarityPercent = 0;
            return false;
        }

        similarityPercent = ToSimilarityPercent(distance);
        return true;
    }

    // Unrelated images differ in about half of the 256 bits, so 128 differing bits maps to 0%, not 50%.
    internal static int ToSimilarityPercent(int distance)
        => (int)Math.Round(Math.Max(0, 1.0 - distance / 128.0) * 100);

    internal static int MaxDistance(int similarityThresholdPercent)
        => similarityThresholdPercent <= 0 ? int.MaxValue : 128 * (100 - similarityThresholdPercent) / 100;

    internal static int Distance(PdqHashWords left, PdqHashWords right)
        => BitOperations.PopCount(left.W0 ^ right.W0)
         + BitOperations.PopCount(left.W1 ^ right.W1)
         + BitOperations.PopCount(left.W2 ^ right.W2)
         + BitOperations.PopCount(left.W3 ^ right.W3);

    /// <summary>
    /// Orders items so the most similar pair comes first, followed by the rest by their closest match among the
    /// already placed items. Items without a hash go last. Ties keep the input order.
    /// </summary>
    internal static List<T> OrderBySimilarity<T>(IReadOnlyList<T> items, Func<T, byte[]?> getHash)
    {
        if (items.Count < 3)
        {
            return items.ToList();
        }

        var hashes = items
            .Select(item => getHash(item) is { } hash ? PdqHashWords.FromBytes(hash) : (PdqHashWords?)null)
            .ToArray();

        int GetDistance(int a, int b)
            => hashes[a] is { } left && hashes[b] is { } right ? Distance(left, right) : int.MaxValue;

        var (first, second) = (0, 1);
        var bestPairDistance = int.MaxValue;
        for (var i = 0; i < items.Count; i++)
        {
            for (var j = i + 1; j < items.Count; j++)
            {
                var distance = GetDistance(i, j);
                if (distance < bestPairDistance)
                {
                    bestPairDistance = distance;
                    (first, second) = (i, j);
                }
            }
        }

        var ordered = new List<T> { items[first], items[second] };
        var remaining = Enumerable.Range(0, items.Count).Where(i => i != first && i != second).ToList();
        var closest = remaining.ToDictionary(i => i, i => Math.Min(GetDistance(i, first), GetDistance(i, second)));

        while (remaining.Count > 0)
        {
            var next = remaining.MinBy(i => closest[i]);
            remaining.Remove(next);
            ordered.Add(items[next]);

            foreach (var i in remaining)
            {
                closest[i] = Math.Min(closest[i], GetDistance(i, next));
            }
        }

        return ordered;
    }
}
