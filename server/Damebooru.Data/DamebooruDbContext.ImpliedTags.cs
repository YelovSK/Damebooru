using Damebooru.Core.Entities;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Data;

// Implied links are derived from a post's other links, so every save that changes those or an implication recomputes them.
public partial class DamebooruDbContext
{
    private const int ImpliedTagSyncBatchSize = 500;
    private const long LinkKeyMultiplier = 1L << 32;

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var changedLinks = ChangeTracker.Entries<PostTag>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Deleted
                && entry.Entity.Source != PostTagSource.Implication)
            .Select(entry => entry.Entity)
            .ToList();
        var changedImplications = ChangeTracker.Entries<TagImplication>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Deleted)
            .ToList();
        // A new implication reaches posts with its tag; a removed one, posts that got its implied tag through implications.
        var addedImplicationTagIds = changedImplications
            .Where(entry => entry.State == EntityState.Added)
            .Select(entry => entry.Entity.TagId)
            .Distinct()
            .ToList();
        var removedImpliedTagIds = changedImplications
            .Where(entry => entry.State == EntityState.Deleted)
            .Select(entry => entry.Entity.ImpliedTagId)
            .Distinct()
            .ToList();
        if (changedLinks.Count == 0 && changedImplications.Count == 0)
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        await using var transaction = Database.CurrentTransaction == null
            ? await Database.BeginTransactionAsync(cancellationToken)
            : null;

        var saved = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);

        // Read after saving, when added links have their real post ids.
        var postIds = changedLinks.Select(link => link.PostId).ToHashSet();
        if (changedImplications.Count > 0)
        {
            postIds.UnionWith(await PostTags
                .Where(pt => addedImplicationTagIds.Contains(pt.TagId)
                    || (removedImpliedTagIds.Contains(pt.TagId) && pt.Source == PostTagSource.Implication))
                .Select(pt => pt.PostId)
                .Distinct()
                .ToListAsync(cancellationToken));
        }

        await SyncImpliedTagsCoreAsync(postIds, cancellationToken);

        if (transaction != null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return saved;
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
        => SaveChangesAsync(acceptAllChangesOnSuccess).GetAwaiter().GetResult();

    /// <summary>For changes that bypass the change tracker, such as ExecuteDelete.</summary>
    public async Task SyncImpliedTagsAsync(IReadOnlyCollection<int> postIds, CancellationToken cancellationToken = default)
    {
        await using var transaction = Database.CurrentTransaction == null
            ? await Database.BeginTransactionAsync(cancellationToken)
            : null;

        await SyncImpliedTagsCoreAsync(postIds, cancellationToken);

        if (transaction != null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    private async Task SyncImpliedTagsCoreAsync(IReadOnlyCollection<int> postIds, CancellationToken cancellationToken)
    {
        if (postIds.Count == 0)
        {
            return;
        }

        var impliedByTag = (await TagImplications
                .AsNoTracking()
                .Select(i => new { i.TagId, i.ImpliedTagId })
                .ToListAsync(cancellationToken))
            .ToLookup(i => i.TagId, i => i.ImpliedTagId);
        var antecedentIds = impliedByTag.Select(group => group.Key).ToList();
        var closures = new Dictionary<int, List<int>>();

        foreach (var batch in postIds.Chunk(ImpliedTagSyncBatchSize))
        {
            // One query for both kinds of links; with the tag filter alone SQLite probes every (tag, post) pair through the tag index.
            var links = await PostTags
                .AsNoTracking()
                .Where(pt => batch.Contains(pt.PostId)
                    && (pt.Source == PostTagSource.Implication || antecedentIds.Contains(pt.TagId)))
                .Select(pt => ValueTuple.Create(pt.PostId, pt.TagId, pt.Source))
                .ToListAsync(cancellationToken);
            var desired = links
                .Where(link => link.Item3 != PostTagSource.Implication)
                .SelectMany(link => Closure(link.Item2).Select(tagId => (PostId: link.Item1, TagId: tagId)))
                .ToHashSet();
            var current = links
                .Where(link => link.Item3 == PostTagSource.Implication)
                .Select(link => (PostId: link.Item1, TagId: link.Item2))
                .ToHashSet();

            // SQLite gets no insert batching from EF, so tracked entities would cost one command per implied link.
            var stale = current.Where(key => !desired.Contains(key)).ToHashSet();
            if (stale.Count > 0)
            {
                var staleKeys = stale.Select(key => (long)key.PostId * LinkKeyMultiplier + key.TagId).ToList();
                await PostTags
                    .Where(pt => batch.Contains(pt.PostId)
                        && pt.Source == PostTagSource.Implication
                        && staleKeys.Contains(pt.PostId * LinkKeyMultiplier + pt.TagId))
                    .ExecuteDeleteAsync(cancellationToken);

                foreach (var entry in ChangeTracker.Entries<PostTag>()
                    .Where(entry => entry.Entity.Source == PostTagSource.Implication
                        && stale.Contains((entry.Entity.PostId, entry.Entity.TagId)))
                    .ToList())
                {
                    entry.State = EntityState.Detached;
                }
            }

            var missing = desired.Where(key => !current.Contains(key)).Select(key => new[] { key.PostId, key.TagId }).ToList();
            if (missing.Count > 0)
            {
                var rows = JsonSerializer.Serialize(missing);
                var source = (int)PostTagSource.Implication;
                await Database.ExecuteSqlAsync(
                    $"""
                    INSERT INTO PostTags (PostId, TagId, Source)
                    SELECT json_extract(value, '$[0]'), json_extract(value, '$[1]'), {source} FROM json_each({rows})
                    """,
                    cancellationToken);
            }
        }

        List<int> Closure(int tagId)
        {
            if (closures.TryGetValue(tagId, out var cached))
            {
                return cached;
            }

            var seen = new HashSet<int> { tagId };
            var pending = new Stack<int>(impliedByTag[tagId]);
            var result = new List<int>();
            while (pending.TryPop(out var next))
            {
                if (!seen.Add(next))
                {
                    continue;
                }

                result.Add(next);
                foreach (var implied in impliedByTag[next])
                {
                    pending.Push(implied);
                }
            }

            closures[tagId] = result;
            return result;
        }
    }
}
