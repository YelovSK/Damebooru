using Damebooru.Core.DTOs;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Server.Endpoints;

public static class LogsEndpoints
{
    private static readonly string[] LogLevelOrder = ["trace", "debug", "information", "warning", "error", "critical"];

    public static RouteGroupBuilder MapLogsEndpoints(this IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/logs");

        group.MapGet("/", async (
            DamebooruDbContext context,
            string? level = null,
            string? category = null,
            string? contains = null,
            DateTime? fromUtc = null,
            DateTime? toUtc = null,
            long? beforeId = null,
            int take = 200,
            CancellationToken ct = default) =>
        {
            take = Math.Clamp(take, 1, 500);

            var query = context.AppLogEntries.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(level))
            {
                var normalizedLevel = level.Trim().ToLower();
                var minimumLevelIndex = Array.IndexOf(LogLevelOrder, normalizedLevel);

                if (minimumLevelIndex >= 0)
                {
                    var allowedLevels = LogLevelOrder[minimumLevelIndex..];
                    query = query.Where(e => allowedLevels.Contains(e.Level.ToLower()));
                }
                else
                {
                    query = query.Where(e => e.Level.ToLower() == normalizedLevel);
                }
            }

            if (!string.IsNullOrWhiteSpace(category))
            {
                var normalizedCategory = category.Trim().ToLower();
                query = query.Where(e => e.Category.ToLower().Contains(normalizedCategory));
            }

            if (!string.IsNullOrWhiteSpace(contains))
            {
                var term = contains.Trim().ToLower();
                query = query.Where(e => e.Message.ToLower().Contains(term)
                    || (e.Exception != null && e.Exception.ToLower().Contains(term))
                    || (e.PropertiesJson != null && e.PropertiesJson.ToLower().Contains(term)));
            }

            if (fromUtc.HasValue)
            {
                query = query.Where(e => e.TimestampUtc >= fromUtc.Value);
            }

            if (toUtc.HasValue)
            {
                query = query.Where(e => e.TimestampUtc <= toUtc.Value);
            }

            if (beforeId.HasValue)
            {
                query = query.Where(e => e.Id < beforeId.Value);
            }

            var entries = await query
                .OrderByDescending(e => e.Id)
                .Take(take + 1)
                .Select(e => new AppLogEntryDto
                {
                    Id = e.Id,
                    TimestampUtc = e.TimestampUtc,
                    Level = e.Level,
                    Category = e.Category,
                    Message = e.Message,
                    Exception = e.Exception,
                    MessageTemplate = e.MessageTemplate,
                    PropertiesJson = e.PropertiesJson,
                })
                .ToListAsync(ct);

            var hasMore = entries.Count > take;
            if (hasMore)
            {
                entries.RemoveAt(entries.Count - 1);
            }

            return Results.Ok(new AppLogListDto
            {
                Items = entries,
                HasMore = hasMore,
            });
        });

        return group;
    }
}
