using Damebooru.Core.Entities;
using Damebooru.Data;
using Damebooru.Processing.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Tests;

public sealed class FolderSuggestionServiceTests
{
    [Fact]
    public async Task Suggest_FolderNamedAfterCharacter_WinsAndReplacesItsSeriesFolder()
    {
        await using var s = await Scenario.CreateAsync();
        s.AddSorted("Genshin Impact/Raiden Shogun/a.png", ("1girl", TagCategoryKind.General));
        s.AddSorted("Genshin Impact/b.png", ("1girl", TagCategoryKind.General));
        s.AddSorted("Other/c.png", ("1girl", TagCategoryKind.General));
        var inboxPost = s.AddInbox(("1girl", TagCategoryKind.General));
        s.Predict(inboxPost, "raiden_shogun", TagCategoryKind.Character, 0.9m);
        s.Predict(inboxPost, "genshin_impact", TagCategoryKind.Copyright, 0.95m);
        await s.SaveAsync();

        var suggestions = await s.SuggestAsync(inboxPost);

        var top = suggestions[0];
        Assert.Equal("Genshin Impact/Raiden Shogun", top.Folder);
        Assert.True(top.Score > 0.85);
        Assert.DoesNotContain(suggestions, x => x.Folder == "Genshin Impact");
    }

    [Fact]
    public async Task Suggest_FolderNamedAfterAlias_MatchesTheTag()
    {
        await using var s = await Scenario.CreateAsync();
        s.AddSorted("Rem/a.png");
        var post = s.AddInbox(("rem_(re_zero)", TagCategoryKind.Character));
        s.Alias("rem", "rem_(re_zero)");
        await s.SaveAsync();

        Assert.Equal("Rem", Assert.Single(await s.SuggestAsync(post)).Folder);
    }

    [Fact]
    public async Task Suggest_PredictionSavedUnderAlias_MatchesTheTagsFolder()
    {
        await using var s = await Scenario.CreateAsync();
        s.AddSorted("rem_(re_zero)/a.png", ("rem_(re_zero)", TagCategoryKind.Character));
        var post = s.AddInbox();
        s.Predict(post, "rem", TagCategoryKind.Character, 0.9m);
        s.Predict(post, "rem_(re_zero)", TagCategoryKind.Character, 0.8m);
        s.Alias("rem", "rem_(re_zero)");
        await s.SaveAsync();

        var suggestion = Assert.Single(await s.SuggestAsync(post));
        Assert.Equal("rem_(re_zero)", suggestion.Folder);
        Assert.Single(suggestion.Reasons);
    }

    [Fact]
    public async Task Suggest_MatchesAncestorOnceAcrossNestedFolders()
    {
        await using var s = await Scenario.CreateAsync();
        s.AddSorted("Series/one/one.png");
        s.AddSorted("Series/two/二.png");
        s.AddSorted("root.png");
        var post = s.AddInbox(("series", TagCategoryKind.Copyright), ("root.png", TagCategoryKind.Artist));
        await s.SaveAsync();

        Assert.Equal("Series", Assert.Single(await s.SuggestAsync(post)).Folder);
    }

    [Fact]
    public async Task Suggest_GeneralTagsNeverPointAnywhere()
    {
        await using var s = await Scenario.CreateAsync();
        for (var i = 0; i < 4; i++)
        {
            s.AddSorted($"wallpapers/{i}.png", ("scenery", TagCategoryKind.General));
        }

        var inboxPost = s.AddInbox(("scenery", TagCategoryKind.General));
        await s.SaveAsync();

        Assert.Empty(await s.SuggestAsync(inboxPost));
    }

    [Fact]
    public async Task Suggest_FlagsImagesTheTaggerHasNotSeen()
    {
        await using var s = await Scenario.CreateAsync();
        var unseen = s.AddInbox();
        var seen = s.AddInbox();
        seen.AiPredictionDate = DateTime.UtcNow;
        var video = s.AddInbox();
        video.ContentType = "video/mp4";
        await s.SaveAsync();

        var results = await s.Service.SuggestAsync([unseen.Id, seen.Id, video.Id], CancellationToken.None);

        Assert.Equal([true, false, false], results.Select(r => r.NeedsPrediction));
    }

    [Fact]
    public async Task Suggest_PostAlreadyInLibrary_ReportsWhereInsteadOfSuggesting()
    {
        await using var s = await Scenario.CreateAsync();
        s.AddSorted("rem/a.png", ("rem", TagCategoryKind.Character));
        var duplicate = s.AddSorted("rem/b.png", ("rem", TagCategoryKind.Character));
        s.AddInboxFile(duplicate);
        await s.SaveAsync();

        var result = (await s.Service.SuggestAsync([duplicate.Id], CancellationToken.None)).Single();

        Assert.Empty(result.Suggestions);
        Assert.False(result.NeedsPrediction);
        Assert.Equal("rem", Assert.Single(result.ExistingLocations).Folder);
    }

    [Fact]
    public async Task Suggest_IgnoresFolderTags()
    {
        await using var s = await Scenario.CreateAsync();
        s.AddSorted("rem/a.png", ("rem", TagCategoryKind.Character));
        var inboxPost = s.AddInbox();
        s.Tag(inboxPost, "rem", TagCategoryKind.Character, PostTagSource.Folder);
        await s.SaveAsync();

        Assert.Empty(await s.SuggestAsync(inboxPost));
    }

    [Fact]
    public async Task Evaluate_IgnoresFoldersOnlyTheEvaluatedPostLivesIn()
    {
        await using var s = await Scenario.CreateAsync();
        for (var i = 0; i < 3; i++)
        {
            s.AddSorted($"rem/{i}.png", ("rem", TagCategoryKind.Character));
        }

        s.AddSorted("ram/only.png", ("ram", TagCategoryKind.Character));
        await s.SaveAsync();

        var evaluation = await s.Service.EvaluateAsync(100, CancellationToken.None);

        Assert.Equal(4, evaluation.Sampled);
        Assert.Equal(3, evaluation.Top1Hits);
        Assert.Equal(1, evaluation.WithoutSuggestions);
        Assert.Single(evaluation.Misses);
    }

    private sealed class Scenario : IAsyncDisposable
    {
        private readonly DamebooruDbContext _db;
        private readonly Library _library = new() { Name = "Library", Path = "L:\\library" };
        private readonly Library _inbox = new() { Name = "Inbox", Path = "L:\\inbox", Kind = LibraryKind.Inbox };
        private readonly Dictionary<string, Tag> _tags = [];
        private int _hash;

        private Scenario(DamebooruDbContext db)
        {
            _db = db;
            Service = new FolderSuggestionService(db);
        }

        public FolderSuggestionService Service { get; }

        public static async Task<Scenario> CreateAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var db = new DamebooruDbContext(new DbContextOptionsBuilder<DamebooruDbContext>().UseSqlite(connection).Options);
            await db.Database.EnsureCreatedAsync();
            return new Scenario(db);
        }

        public Post AddSorted(string relativePath, params (string Name, TagCategoryKind Category)[] tags)
            => AddPost(_library, relativePath, tags);

        public Post AddInbox(params (string Name, TagCategoryKind Category)[] tags)
            => AddPost(_inbox, $"{_hash}.png", tags);

        public void AddInboxFile(Post post)
            => post.PostFiles.Add(new PostFile { Library = _inbox, RelativePath = $"copy-{post.ContentHash}.png" });

        public void Tag(Post post, string name, TagCategoryKind category, PostTagSource source)
        {
            var tag = _tags.TryGetValue(name, out var existing) ? existing : _tags[name] = new Tag { Name = name, Category = category };
            tag.PostCount++;
            post.PostTags.Add(new PostTag { Tag = tag, Source = source });
        }

        public void Predict(Post post, string name, TagCategoryKind category, decimal score)
            => _db.PostAiPredictions.Add(new PostAiPrediction { Post = post, TagName = name, Category = category, Score = score });

        public void Alias(string name, string target)
            => _db.TagAliases.Add(new TagAlias { Name = name, TargetTag = _tags[target] });

        public Task SaveAsync() => _db.SaveChangesAsync();

        public async Task<List<Core.DTOs.FolderSuggestionDto>> SuggestAsync(Post post)
            => (await Service.SuggestAsync([post.Id], CancellationToken.None)).Single().Suggestions;

        private Post AddPost(Library library, string relativePath, (string Name, TagCategoryKind Category)[] tags)
        {
            var post = new Post
            {
                ImportDate = DateTime.UtcNow,
                ContentHash = $"hash-{_hash++}",
                ContentType = "image/png",
                PostFiles = [new PostFile { Library = library, RelativePath = relativePath }],
            };
            foreach (var (name, category) in tags)
            {
                Tag(post, name, category, PostTagSource.Manual);
            }

            _db.Posts.Add(post);
            return post;
        }

        public ValueTask DisposeAsync() => _db.DisposeAsync();
    }
}
