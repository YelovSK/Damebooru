using Damebooru.Core.Config;
using Damebooru.Core.Interfaces;
using Damebooru.Processing.Infrastructure.External.AiTagging;
using Damebooru.Processing.Infrastructure.External.Danbooru;
using Damebooru.Processing.Infrastructure.External.Gelbooru;
using Damebooru.Processing.Infrastructure.External.Iqdb;
using Damebooru.Processing.Infrastructure.External.SauceNao;
using Damebooru.Processing.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PhotoSauce.MagicScaler;
using PhotoSauce.NativeCodecs.Giflib;
using PhotoSauce.NativeCodecs.Libjpeg;
using PhotoSauce.NativeCodecs.Libjxl;
using PhotoSauce.NativeCodecs.Libpng;
using PhotoSauce.NativeCodecs.Libwebp;

using Damebooru.Processing.Logging;
using Damebooru.Processing.Scanning;
using Damebooru.Processing.Services;
using Damebooru.Processing.Services.AiTagging;
using Damebooru.Processing.Services.AutoTagging;
using Damebooru.Processing.Services.Duplicates;
using Damebooru.Processing.Services.Scanning;

namespace Damebooru.Processing;

public static class ServiceCollectionExtensions
{
    private static readonly object CodecRegistrationLock = new();
    private static bool _codecsRegistered;

    public sealed class ProcessingOptions
    {
        public bool EnableScheduler { get; set; } = true;
    }

    public static IServiceCollection AddDamebooruProcessing(
        this IServiceCollection services,
        DamebooruConfig config,
        Action<ProcessingOptions>? configure = null)
    {
        var options = new ProcessingOptions
        {
            EnableScheduler = config.Processing.RunScheduler
        };
        configure?.Invoke(options);

        RegisterImageCodecs();
        services.AddSingleton(config);

        // Infrastructure
        services.AddSingleton<IHasherService, ContentHasher>();
        services.AddSingleton<IMediaFileProcessor, MediaProcessor>();
        services.AddSingleton<ISimilarityService, ImageHashService>();
        services.AddSingleton<GeneratedImagePaths>();
        services.AddSingleton<MediaEnrichmentService>();
        services.AddSingleton<LibraryWatchTrackedStateReader>();
        services.AddSingleton<LibraryWatchSessionFactory>();
        services.AddSingleton<IFileIdentityResolver, PlatformFileIdentityResolver>();
        services.AddHttpClient<IAiTaggingClient, AiTaggingClient>((_, client) => ConfigureExternalClient(client, config.AiTagging));
        services.AddSingleton<SauceNaoRateCoordinator>();
        services.AddHttpClient<ISauceNaoClient, SauceNaoClient>((_, client) => ConfigureExternalClient(client, config.ExternalApis.SauceNao));
        services.AddScoped<IExternalPostDiscoveryClient, SauceNaoDiscoveryClient>();
        services.AddHttpClient<IExternalPostDiscoveryClient, IqdbClient>((_, client) => ConfigureExternalClient(client, config.ExternalApis.Iqdb));
        services.AddHttpClient<IDanbooruClient, DanbooruClient>((_, client) => ConfigureExternalClient(client, config.ExternalApis.Danbooru));
        services.AddHttpClient<IGelbooruClient, GelbooruClient>((_, client) => ConfigureExternalClient(client, config.ExternalApis.Gelbooru));
        services.AddScoped<IExternalPostMetadataClient>(sp => (IExternalPostMetadataClient)sp.GetRequiredService<IDanbooruClient>());
        services.AddScoped<IExternalPostMetadataClient>(sp => (IExternalPostMetadataClient)sp.GetRequiredService<IGelbooruClient>());
        services.AddScoped<IExternalPostDiscoveryClient>(sp => (IExternalPostDiscoveryClient)sp.GetRequiredService<IDanbooruClient>());
        services.AddScoped<IExternalPostDiscoveryClient>(sp => (IExternalPostDiscoveryClient)sp.GetRequiredService<IGelbooruClient>());

        // Core Pipeline Services
        services.AddSingleton<ILibrarySyncProcessor, LibrarySyncService>();

        services.AddSingleton<IJobService, JobService>();
        if (options.EnableScheduler)
        {
            services.AddHostedService<SchedulerService>();
        }

        if (config.Scanner.EnableWatcher)
        {
            services.AddHostedService<LibraryWatcherService>();
        }

        services.AddSingleton<IMediaSource, FileSystemMediaSource>();
        services.AddSingleton<IHardLinkService, Services.Files.PlatformHardLinkService>();
        services.AddSingleton<Services.Files.DirectorySuggestionService>();
        services.AddTransient<FolderTaggingService>();
        services.AddScoped<AutoTagConfigurationValidator>();
        services.AddScoped<AutoTagDiscoverySettingsService>();
        services.AddScoped<AutoTagScanService>();
        services.AddScoped<AutoTagApplyService>();
        services.AddScoped<DuplicateDetectionSettingsService>();

        // API-facing services
        services.AddScoped<PostReadService>();
        services.AddScoped<PostWriteService>();
        services.AddScoped<PostContentService>();
        services.AddScoped<BetterCopyService>();
        services.AddScoped<PostAutoTaggingService>();
        services.AddScoped<AiTaggingService>();
        services.AddScoped<AiTaggingSettingsService>();
        services.AddScoped<LibraryService>();
        services.AddScoped<LibraryBrowseService>();
        services.AddScoped<InboxSortService>();
        services.AddScoped<FolderSuggestionService>();
        services.AddScoped<TagService>();
        services.AddScoped<TagImplicationService>();
        services.AddScoped<PostRelationService>();
        services.AddScoped<DuplicateWriteService>();
        services.AddScoped<DuplicateReadService>();
        services.AddScoped<DuplicateLookupService>();
        services.AddScoped<JobScheduleService>();
        services.AddScoped<StatsReadService>();

        if (config.Logging.Db.Enabled)
        {
            services.AddSingleton(new AppLogChannel(config.Logging.Db.ChannelCapacity));
            services.AddSingleton<ILoggerProvider, DbLoggerProvider>();
            services.AddHostedService<AppLogWriterService>();
            services.AddHostedService<AppLogRetentionService>();
        }

        // Jobs
        services.AddTransient<IJob, Jobs.ScanAllLibrariesJob>();
        services.AddTransient<IJob, Jobs.FindDuplicatesJob>();
        services.AddTransient<IJob, Jobs.HardlinkExactDuplicateFilesJob>();
        services.AddTransient<IJob, Jobs.GenerateThumbnailsJob>();
        services.AddTransient<IJob, Jobs.CleanupOrphanedThumbnailsJob>();
        services.AddTransient<IJob, Jobs.CleanupInvalidExclusionsJob>();
        services.AddTransient<IJob, Jobs.CleanupUnusedTagsJob>();
        services.AddTransient<IJob, Jobs.ExtractMetadataJob>();
        services.AddTransient<IJob, Jobs.ComputeSimilarityJob>();
        services.AddTransient<IJob, Jobs.AutoTagPostsJob>();
        services.AddTransient<IJob, Jobs.AiTagPostsJob>();
        services.AddTransient<IJob, Jobs.ExportLibraryMetadataJob>();
        services.AddTransient<Jobs.ExtractMetadataJob>();
        services.AddTransient<Jobs.ComputeSimilarityJob>();
        services.AddTransient<Jobs.GenerateThumbnailsJob>();
        services.AddTransient<Jobs.PostEnrichmentPasses>();

        return services;
    }

    private static void RegisterImageCodecs()
    {
        lock (CodecRegistrationLock)
        {
            if (_codecsRegistered)
            {
                return;
            }

            CodecManager.Configure(codecs =>
            {
                codecs.UseLibjpeg();
                codecs.UseLibpng();
                codecs.UseGiflib();
                codecs.UseLibwebp();
                codecs.UseLibjxl();
            });

            _codecsRegistered = true;
        }
    }

    private static void ConfigureExternalClient(HttpClient client, ExternalApiClientConfig config)
    {
        client.BaseAddress = new Uri(config.BaseUrl, UriKind.Absolute);
        client.Timeout = TimeSpan.FromSeconds(Math.Max(1, config.TimeoutSeconds));

        client.DefaultRequestHeaders.UserAgent.Clear();
        if (!string.IsNullOrWhiteSpace(config.UserAgent))
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd(config.UserAgent);
        }

        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }
}
