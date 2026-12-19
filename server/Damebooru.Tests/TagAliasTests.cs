using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Core.Results;
using Damebooru.Data;
using Damebooru.Processing.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Tests;

public sealed class TagAliasTests : IAsyncLifetime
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
    public async Task Merge_RecordsAlias_SoTheOldNameLandsOnTheTargetLater()
    {
        var post = await AddPostAsync("a.png");
        var source = await AddTagAsync("miku");
        var target = await AddTagAsync("hatsune_miku");
        await LinkAsync(post, source, PostTagSource.Ai);

        ResultAssert.Success(await new TagService(_db).MergeTagAsync(source.Id, target.Id));
        _db.ChangeTracker.Clear();

        await ReconcileAsync(post.Id, PostTagSource.Danbooru, "miku");

        Assert.False(await _db.Tags.AnyAsync(t => t.Name == "miku"));
        Assert.Equal(
            [("hatsune_miku", PostTagSource.Ai), ("hatsune_miku", PostTagSource.Danbooru)],
            await TagLinksAsync(post.Id));
    }

    [Fact]
    public async Task Merge_MovesTheSourceAliasesToTheTarget()
    {
        var source = await AddTagAsync("miku");
        var target = await AddTagAsync("hatsune_miku");
        var service = new TagService(_db);
        ResultAssert.Success(await service.AddAliasAsync(source.Id, "mikusan"));

        ResultAssert.Success(await service.MergeTagAsync(source.Id, target.Id));

        Assert.Equal(["miku", "mikusan"], ResultAssert.Success(await service.GetAliasesAsync(target.Id)));
    }

    [Fact]
    public async Task Rename_LeavesTheOldNameAsAlias_AndRenamingBackDropsIt()
    {
        var tag = await AddTagAsync("old");
        var service = new TagService(_db);

        ResultAssert.Success(await service.UpdateTagAsync(tag.Id, new UpdateTagDto { Name = "new" }));
        Assert.Equal(["old"], ResultAssert.Success(await service.GetAliasesAsync(tag.Id)));

        ResultAssert.Success(await service.UpdateTagAsync(tag.Id, new UpdateTagDto { Name = "old" }));
        Assert.Equal(["new"], ResultAssert.Success(await service.GetAliasesAsync(tag.Id)));
    }

    [Fact]
    public async Task AliasNames_CannotBeUsedForTags()
    {
        var tag = await AddTagAsync("rem");
        var other = await AddTagAsync("emilia");
        var service = new TagService(_db);
        ResultAssert.Success(await service.AddAliasAsync(tag.Id, "rem_(re:zero)"));

        ResultAssert.Failure(await service.CreateTagAsync(new CreateTagDto { Name = "rem_(re:zero)" }));
        ResultAssert.Failure(await service.UpdateTagAsync(other.Id, new UpdateTagDto { Name = "rem_(re:zero)" }));
        Assert.True(await service.AddAliasAsync(tag.Id, "emilia") is Error);
    }

    [Fact]
    public async Task FolderSync_LinksTheAliasTarget_AndSettles()
    {
        var post = await AddPostAsync("re zero rem/a.png");
        var rem = await AddTagAsync("rem");
        ResultAssert.Success(await new TagService(_db).AddAliasAsync(rem.Id, "re_zero_rem"));
        var folderTagging = new FolderTaggingService();

        await folderTagging.SyncPostFolderTagsAsync(_db, [post.Id]);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        await folderTagging.SyncPostFolderTagsAsync(_db, [post.Id]);
        Assert.False(_db.ChangeTracker.HasChanges());
        Assert.Equal([("rem", PostTagSource.Folder)], await TagLinksAsync(post.Id));
        Assert.False(await _db.Tags.AnyAsync(t => t.Name == "re_zero_rem"));
    }

    [Fact]
    public async Task Reconcile_LinksOnce_WhenTwoNamesResolveToOneTag()
    {
        var post = await AddPostAsync("a.png");
        var rem = await AddTagAsync("rem");
        ResultAssert.Success(await new TagService(_db).AddAliasAsync(rem.Id, "rem_(re:zero)"));
        _db.ChangeTracker.Clear();

        await ReconcileAsync(post.Id, PostTagSource.Ai, "rem", "rem_(re:zero)");

        Assert.Equal([("rem", PostTagSource.Ai)], await TagLinksAsync(post.Id));
    }

    [Fact]
    public async Task ManualTagging_UsesTheAliasTarget()
    {
        var post = await AddPostAsync("a.png");
        var rem = await AddTagAsync("rem");
        ResultAssert.Success(await new TagService(_db).AddAliasAsync(rem.Id, "rem_(re:zero)"));
        var service = new PostWriteService(_db);

        ResultAssert.Success(await service.AddTagAsync(post.Id, "rem_(re:zero)"));
        Assert.True(await service.AddTagAsync(post.Id, "rem") is Error);

        Assert.Equal([("rem", PostTagSource.Manual)], await TagLinksAsync(post.Id));
    }

    [Fact]
    public async Task Search_ByAliasName_FindsTheTargetTagsPosts()
    {
        var post = await AddPostAsync("a.png");
        var rem = await AddTagAsync("rem");
        await LinkAsync(post, rem, PostTagSource.Manual);
        ResultAssert.Success(await new TagService(_db).AddAliasAsync(rem.Id, "rem_(re:zero)"));

        var found = ResultAssert.Success(await new PostReadService(_db).GetPostsAsync("rem_(re:zero)", 0, 10, CancellationToken.None));

        Assert.Equal([post.Id], found.Items.Select(p => p.Id));
    }

    [Fact]
    public async Task TagSearch_SaysWhichAliasMatched()
    {
        var tag = await AddTagAsync("hatsune_miku");
        var service = new TagService(_db);
        ResultAssert.Success(await service.AddAliasAsync(tag.Id, "vocaloid_miku"));

        var byAlias = Assert.Single((await service.GetTagsAsync("vocaloid")).Items);
        var byName = Assert.Single((await service.GetTagsAsync("hatsune")).Items);

        Assert.Equal(("hatsune_miku", "vocaloid_miku"), (byAlias.Name, byAlias.MatchedAlias));
        Assert.Null(byName.MatchedAlias);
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

    private async Task<Tag> AddTagAsync(string name)
    {
        var tag = new Tag { Name = name };
        _db.Tags.Add(tag);
        await _db.SaveChangesAsync();
        return tag;
    }

    private async Task LinkAsync(Post post, Tag tag, PostTagSource source)
    {
        _db.PostTags.Add(new PostTag { PostId = post.Id, TagId = tag.Id, Source = source });
        await _db.SaveChangesAsync();
    }

    private async Task ReconcileAsync(int postId, PostTagSource source, params string[] names)
    {
        var post = await _db.Posts.Include(p => p.PostTags).ThenInclude(pt => pt.Tag).SingleAsync(p => p.Id == postId);
        await PostTagReconciler.ReconcileAsync(
            _db, post, source, names.Select(name => new PostTagReconciliationTarget(name, TagCategoryKind.General)), CancellationToken.None);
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
