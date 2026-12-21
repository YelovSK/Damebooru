using Damebooru.Core.Entities;

namespace Damebooru.Processing.Services.Duplicates;

internal sealed record SuggestedPairGroup(List<int> PostIds, List<PostPair> Pairs)
{
    /// <summary>The weakest pair's, since a group can be a chain of similar pairs.</summary>
    public int? SimilarityPercent => Pairs.Min(pair => pair.SimilarityPercent);
}

internal static class SuggestedPairGroups
{
    /// <summary>Puts posts connected by pairs, directly or through other posts, into one group.</summary>
    internal static List<SuggestedPairGroup> Build(IReadOnlyCollection<PostPair> pairs)
    {
        var parent = new Dictionary<int, int>();
        foreach (var pair in pairs)
        {
            parent.TryAdd(pair.PostAId, pair.PostAId);
            parent.TryAdd(pair.PostBId, pair.PostBId);
            parent[FindRoot(parent, pair.PostAId)] = FindRoot(parent, pair.PostBId);
        }

        var pairsByRoot = pairs.ToLookup(pair => FindRoot(parent, pair.PostAId));

        return parent.Keys
            .GroupBy(postId => FindRoot(parent, postId))
            .Select(group => new SuggestedPairGroup(group.Order().ToList(), pairsByRoot[group.Key].ToList()))
            .ToList();
    }

    private static int FindRoot(Dictionary<int, int> parent, int postId)
    {
        while (parent[postId] != postId)
        {
            parent[postId] = parent[parent[postId]];
            postId = parent[postId];
        }

        return postId;
    }
}
