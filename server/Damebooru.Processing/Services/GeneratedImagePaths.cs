using Damebooru.Core.Config;
using Damebooru.Core.Paths;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Damebooru.Processing.Services;

public sealed class GeneratedImagePaths(IHostEnvironment environment, IOptions<DamebooruConfig> options)
{
    public string Previews { get; } = MediaPaths.ResolvePreviewStoragePath(environment.ContentRootPath, options.Value.Storage.PreviewPath);
    public string Thumbnails { get; } = MediaPaths.ResolveThumbnailStoragePath(environment.ContentRootPath, options.Value.Storage.ThumbnailPath);
}
