using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Core.Results;
using Damebooru.Data;
using Damebooru.Processing.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Tests;

public sealed class TagImplicationTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private DamebooruDbContext _db = null!;
    private Library _library = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new DamebooruDbContext(new DbContextOptionsBuilder<DamebooruDbContext>().UseSqlite(_connection).Options);
        await _db.Database.MigrateAsync();
        _library = new Library { Name = "Lib", Path = "/lib" };
        _db.Libraries.Add(_library);
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task TagWrites_KeepImpliedTagsInSync()
    {
        var post = await AddPostAsync("a.png");
        var emilia = await AddTagAsync("emilia");
        var reZero = await AddTagAsync("re_zero");
        ResultAssert.Success(await new TagImplicationService(_db).AddAsync(emilia.Id, reZero.Id));
        var posts = new PostWriteService(_db);

        ResultAssert.Success(await posts.AddTagAsync(post.Id, "emilia"));
        Assert.Equal([("emilia", PostTagSource.Manual), ("re_zero", PostTagSource.Implication)], await TagLinksAsync(post.Id));

        ResultAssert.Success(await posts.RemoveTagAsync(post.Id, "emilia"));
        Assert.Empty(await TagLinksAsync(post.Id));
    }

    [Fact]
    public async Task AddingAndRemovingImplications_UpdatesExistingPosts_ThroughChains()
    {
        var post = await AddPostAsync("a.png");
        var cat = await AddTagAsync("cat_ears");
        var animal = await AddTagAsync("animal_ears");
        var ears = await AddTagAsync("ears");
        await LinkAsync(post, cat, PostTagSource.Ai);
        var service = new TagImplicationService(_db);

        ResultAssert.Success(await service.AddAsync(animal.Id, ears.Id));
        ResultAssert.Success(await service.AddAsync(cat.Id, animal.Id));
        Assert.Equal(
            [("animal_ears", PostTagSource.Implication), ("cat_ears", PostTagSource.Ai), ("ears", PostTagSource.Implication)],
            await TagLinksAsync(post.Id));

        ResultAssert.Success(await service.RemoveAsync(cat.Id, animal.Id));
        Assert.Equal([("cat_ears", PostTagSource.Ai)], await TagLinksAsync(post.Id));
    }

    [Fact]
    public async Task ImpliedTag_StaysNextToTheSameTagFromAnotherSource()
    {
        var post = await AddPostAsync("a.png");
        var emilia = await AddTagAsync("emilia");
        var reZero = await AddTagAsync("re_zero");
        await LinkAsync(post, emilia, PostTagSource.Folder);
        await LinkAsync(post, reZero, PostTagSource.Danbooru);

        ResultAssert.Success(await new TagImplicationService(_db).AddAsync(emilia.Id, reZero.Id));

        Assert.Equal(
            [("emilia", PostTagSource.Folder), ("re_zero", PostTagSource.Danbooru), ("re_zero", PostTagSource.Implication)],
            await TagLinksAsync(post.Id));
        Assert.Equal(1, await _db.Tags.Where(t => t.Id == reZero.Id).Select(t => t.PostCount).SingleAsync());
    }

    [Fact]
    public async Task Add_RejectsCycles()
    {
        var a = await AddTagAsync("a");
        var b = await AddTagAsync("b");
        var c = await AddTagAsync("c");
        var service = new TagImplicationService(_db);
        ResultAssert.Success(await service.AddAsync(a.Id, b.Id));
        ResultAssert.Success(await service.AddAsync(b.Id, c.Id));

        Assert.Equal(Error.Conflict("\"a\" already implies \"c\"."), Assert.IsType<Error>((await service.AddAsync(c.Id, a.Id)).Value));
        Assert.Equal(OperationError.InvalidInput, Assert.IsType<Error>((await service.AddAsync(a.Id, a.Id)).Value).Kind);
    }

    [Fact]
    public async Task UpdateMetadata_LeavesImpliedTagsToTheirAntecedents()
    {
        var post = await AddPostAsync("a.png");
        var emilia = await AddTagAsync("emilia");
        var reZero = await AddTagAsync("re_zero");
        ResultAssert.Success(await new TagImplicationService(_db).AddAsync(emilia.Id, reZero.Id));
        await LinkAsync(post, emilia, PostTagSource.Manual);

        // A client that drops the implied tag and the antecedent alike only removes the antecedent's link.
        ResultAssert.Success(await new PostWriteService(_db).UpdateMetadataAsync(post.Id, new UpdatePostMetadataDto
        {
            TagsWithSources = [new UpdatePostTagDto { Name = "smile", Source = PostTagSource.Manual }],
        }));

        Assert.Equal([("smile", PostTagSource.Manual)], await TagLinksAsync(post.Id));
    }

    [Fact]
    public async Task Merge_MovesImplicationsToTheTarget()
    {
        var post = await AddPostAsync("a.png");
        var miku = await AddTagAsync("miku");
        var hatsuneMiku = await AddTagAsync("hatsune_miku");
        var vocaloid = await AddTagAsync("vocaloid");
        await LinkAsync(post, hatsuneMiku, PostTagSource.Manual);
        ResultAssert.Success(await new TagImplicationService(_db).AddAsync(miku.Id, vocaloid.Id));

        ResultAssert.Success(await new TagService(_db).MergeTagAsync(miku.Id, hatsuneMiku.Id));

        Assert.True(await _db.TagImplications.AnyAsync(i => i.TagId == hatsuneMiku.Id && i.ImpliedTagId == vocaloid.Id));
        Assert.Equal([("hatsune_miku", PostTagSource.Manual), ("vocaloid", PostTagSource.Implication)], await TagLinksAsync(post.Id));
    }

    [Fact]
    public async Task DeletingAnAntecedent_RemovesWhatItImplied()
    {
        var post = await AddPostAsync("a.png");
        var emilia = await AddTagAsync("emilia");
        var reZero = await AddTagAsync("re_zero");
        await LinkAsync(post, emilia, PostTagSource.Manual);
        ResultAssert.Success(await new TagImplicationService(_db).AddAsync(emilia.Id, reZero.Id));

        ResultAssert.Success(await new TagService(_db).DeleteTagAsync(emilia.Id));

        Assert.Empty(await TagLinksAsync(post.Id));
    }

    [Fact]
    public async Task Suggestions_PairNamedTagsThatAlmostAlwaysCoOccur()
    {
        var emilia = await AddTagAsync("emilia", TagCategoryKind.Character);
        var reZero = await AddTagAsync("re_zero", TagCategoryKind.Copyright);
        var smile = await AddTagAsync("smile");
        for (var i = 0; i < 10; i++)
        {
            var post = await AddPostAsync($"{i}.png");
            await LinkAsync(post, emilia, PostTagSource.Ai);
            await LinkAsync(post, smile, PostTagSource.Ai);
            if (i < 9)
            {
                await LinkAsync(post, reZero, PostTagSource.Danbooru);
            }
        }

        var service = new TagImplicationService(_db);
        var characterToCopyright = new TagImplicationSuggestionFilter(90, 5, [TagCategoryKind.Character], [TagCategoryKind.Copyright]);
        Assert.Contains((await service.GetSuggestionsAsync(characterToCopyright with { TagCategories = null })).Items, s => s.Tag.Name == "smile");
        var suggestion = Assert.Single((await service.GetSuggestionsAsync(characterToCopyright)).Items);
        Assert.Equal(("emilia", "re_zero", 10, 9), (suggestion.Tag.Name, suggestion.ImpliedTag.Name, suggestion.PostCount, suggestion.SharedPostCount));
        Assert.Empty((await service.GetSuggestionsAsync(characterToCopyright with { MinSharePercent = 95 })).Items);

        await service.DismissSuggestionsAsync([new TagImplicationPairDto { TagId = emilia.Id, ImpliedTagId = reZero.Id }]);
        Assert.Empty((await service.GetSuggestionsAsync(characterToCopyright)).Items);

        ResultAssert.Success(await service.AddAsync(emilia.Id, reZero.Id));
        Assert.Empty((await service.GetSuggestionsAsync(characterToCopyright)).Items);
        Assert.Equal(10, await _db.PostTags.CountAsync(pt => pt.TagId == reZero.Id && pt.Source == PostTagSource.Implication));
    }

    [Fact]
    public async Task Suggestions_OfferOnlyTheNarrowerDirection_WhenBothQualify()
    {
        var holo = await AddTagAsync("holo", TagCategoryKind.Character);
        var spiceAndWolf = await AddTagAsync("spice_and_wolf", TagCategoryKind.Copyright);
        for (var i = 0; i < 6; i++)
        {
            var post = await AddPostAsync($"{i}.png");
            await LinkAsync(post, spiceAndWolf, PostTagSource.Ai);
            if (i < 5)
            {
                await LinkAsync(post, holo, PostTagSource.Ai);
            }
        }

        var suggestions = await new TagImplicationService(_db).GetSuggestionsAsync(new TagImplicationSuggestionFilter(80, 5, null, null));

        var suggestion = Assert.Single(suggestions.Items);
        Assert.Equal(("holo", "spice_and_wolf"), (suggestion.Tag.Name, suggestion.ImpliedTag.Name));
    }

    [Fact]
    public async Task AddMany_SkipsLoopsAndExistingImplications_AndBackfillsOnce()
    {
        var post = await AddPostAsync("a.png");
        var a = await AddTagAsync("a");
        var b = await AddTagAsync("b");
        var c = await AddTagAsync("c");
        await LinkAsync(post, a, PostTagSource.Manual);
        var service = new TagImplicationService(_db);
        await service.DismissSuggestionsAsync([new TagImplicationPairDto { TagId = a.Id, ImpliedTagId = b.Id }]);

        var result = await service.AddManyAsync([
            new TagImplicationPairDto { TagId = a.Id, ImpliedTagId = b.Id },
            new TagImplicationPairDto { TagId = b.Id, ImpliedTagId = c.Id },
            new TagImplicationPairDto { TagId = c.Id, ImpliedTagId = a.Id },
            new TagImplicationPairDto { TagId = a.Id, ImpliedTagId = c.Id },
        ]);

        Assert.Equal((2, 2), (result.Added, result.Skipped));
        Assert.Empty(await _db.TagImplicationDismissals.ToListAsync());
        Assert.Equal(
            [("a", PostTagSource.Manual), ("b", PostTagSource.Implication), ("c", PostTagSource.Implication)],
            await TagLinksAsync(post.Id));
    }

    [Fact]
    public async Task List_SearchesBothSides_AndRemoveMany_TakesImpliedTagsOff()
    {
        var post = await AddPostAsync("a.png");
        var emilia = await AddTagAsync("emilia");
        var rem = await AddTagAsync("rem");
        var reZero = await AddTagAsync("re_zero");
        var smile = await AddTagAsync("smile");
        var happy = await AddTagAsync("happy");
        await LinkAsync(post, emilia, PostTagSource.Manual);
        var service = new TagImplicationService(_db);
        await service.AddManyAsync([
            new TagImplicationPairDto { TagId = emilia.Id, ImpliedTagId = reZero.Id },
            new TagImplicationPairDto { TagId = rem.Id, ImpliedTagId = reZero.Id },
            new TagImplicationPairDto { TagId = smile.Id, ImpliedTagId = happy.Id },
        ]);

        var byImplied = await service.ListAsync("re_zero");
        Assert.Equal(["emilia", "rem"], byImplied.Items.Select(i => i.Tag.Name));
        Assert.Equal(3, (await service.ListAsync(null)).TotalCount);

        await service.RemoveManyAsync([
            new TagImplicationPairDto { TagId = emilia.Id, ImpliedTagId = reZero.Id },
            new TagImplicationPairDto { TagId = rem.Id, ImpliedTagId = reZero.Id },
        ]);

        Assert.Equal(["smile"], (await service.ListAsync(null)).Items.Select(i => i.Tag.Name));
        Assert.Equal([("emilia", PostTagSource.Manual)], await TagLinksAsync(post.Id));
    }

    private async Task<Post> AddPostAsync(string relativePath)
    {
        var now = DateTime.UtcNow;
        var post = new Post
        {
            ContentHash = relativePath,
            ContentType = "image/png",
            ImportDate = now,
            FileModifiedDate = now,
            PostFiles = [new PostFile { LibraryId = _library.Id, RelativePath = relativePath, FileModifiedDate = now }],
        };
        _db.Posts.Add(post);
        await _db.SaveChangesAsync();
        return post;
    }

    private async Task<Tag> AddTagAsync(string name, TagCategoryKind category = TagCategoryKind.General)
    {
        var tag = new Tag { Name = name, Category = category };
        _db.Tags.Add(tag);
        await _db.SaveChangesAsync();
        return tag;
    }

    private async Task LinkAsync(Post post, Tag tag, PostTagSource source)
    {
        _db.PostTags.Add(new PostTag { PostId = post.Id, TagId = tag.Id, Source = source });
        await _db.SaveChangesAsync();
    }

    private Task<List<(string, PostTagSource)>> TagLinksAsync(int postId)
        => _db.PostTags
            .AsNoTracking()
            .Where(pt => pt.PostId == postId)
            .OrderBy(pt => pt.Tag.Name).ThenBy(pt => pt.Source)
            .Select(pt => ValueTuple.Create(pt.Tag.Name, pt.Source))
            .ToListAsync();
}
