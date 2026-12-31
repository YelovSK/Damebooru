using Damebooru.Core.Entities;

namespace Damebooru.Core.External;

public static class BooruPostUrl
{
    public static string For(AutoTagProvider booru, long externalPostId)
        => booru switch
        {
            AutoTagProvider.Danbooru => $"https://danbooru.donmai.us/posts/{externalPostId}",
            AutoTagProvider.Gelbooru => $"https://gelbooru.com/index.php?page=post&s=view&id={externalPostId}",
            _ => throw new ArgumentOutOfRangeException(nameof(booru), booru, "Not a booru."),
        };
}
