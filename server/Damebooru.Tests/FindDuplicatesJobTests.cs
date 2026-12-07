using Damebooru.Processing.Jobs;

namespace Damebooru.Tests;

public sealed class FindDuplicatesJobTests
{
    [Fact]
    public void BuildPerceptualGroups_ChainOfSimilarPairs_FormsOneGroupAtItsWeakestLink()
    {
        // 20 flipped bits between neighbours is 84% similar; A and C are 40 bits (69%) apart.
        var posts = new[]
        {
            Candidate(1, new string('0', 64)),
            Candidate(2, new string('f', 5) + new string('0', 59)),
            Candidate(3, new string('f', 10) + new string('0', 54)),
            Candidate(4, new string('f', 64)),
        };

        var groups = FindDuplicatesJob.BuildPerceptualGroups(
            posts,
            new HashSet<string>(),
            combinedSimilarityThresholdPercent: 80,
            DateTime.UtcNow,
            _ => { },
            CancellationToken.None);

        var group = Assert.Single(groups);
        Assert.Equal([1, 2, 3], group.Entries.Select(e => e.PostId));
        Assert.Equal(84, group.SimilarityPercent);
    }

    private static FindDuplicatesJob.DuplicatePostCandidate Candidate(int id, string pdqHash) =>
        new(id, pdqHash, "image/png");
}
