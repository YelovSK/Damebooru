using System.Collections.Concurrent;
using Damebooru.Core.Entities;
using Damebooru.Core.Interfaces;
using Damebooru.Data;
using Damebooru.Processing.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Damebooru.Processing.Jobs;

internal static class PostEnrichmentBatches
{
    private const int BatchSize = 100;

    public static async Task<(int Total, int Processed, int Failed)> RunAsync<T>(
        DamebooruDbContext db, IQueryable<Post> query, JobContext context,
        ILogger logger, string activity, int parallelism,
        Func<PostEnrichmentTarget, CancellationToken, Task<T>> process,
        Action<Post, T> apply)
    {
        var ct = context.CancellationToken;
        var total = await query.CountAsync(ct);
        if (total == 0)
        {
            return (0, 0, 0);
        }

        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallelism), CancellationToken = ct };
        var completed = 0;
        var processed = 0;
        var failed = 0;
        var lastId = 0;

        while (true)
        {
            var targets = await PostEnrichmentTargets.LoadAsync(
                query.Where(p => p.Id > lastId).OrderBy(p => p.Id).Take(BatchSize), ct);
            if (targets.Count == 0)
            {
                break;
            }

            lastId = targets[^1].PostId;
            var results = new ConcurrentBag<(PostEnrichmentTarget Target, T Value)>();
            await Parallel.ForEachAsync(targets, options, async (target, token) =>
            {
                try
                {
                    var value = await process(target, token);
                    if (value != null)
                    {
                        results.Add((target, value));
                    }
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    Interlocked.Increment(ref failed);
                    logger.LogWarning(ex, "{Activity} failed for post {Id}: {Path}", activity, target.PostId, target.FullPath);
                }

                context.Reporter.Report(activity, Interlocked.Increment(ref completed), total);
            });

            if (results.IsEmpty)
            {
                continue;
            }

            var ids = results.Select(r => r.Target.PostId).ToArray();
            var posts = await db.Posts.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
            foreach (var (target, value) in results)
            {
                if (posts.TryGetValue(target.PostId, out var post) && post.ContentHash == target.ContentHash)
                {
                    apply(post, value);
                    processed++;
                }
            }

            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }

        return (total, processed, failed);
    }
}
