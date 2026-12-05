namespace Damebooru.Core.Config;

public class DamebooruConfig
{
    public const string SectionName = "Damebooru";

    public StorageConfig Storage { get; set; } = new();
    public ScannerConfig Scanner { get; set; } = new();
    public ProcessingConfig Processing { get; set; } = new();
    public AuthConfig Auth { get; set; } = new();
    public ProxyConfig Proxy { get; set; } = new();
    public LoggingConfig Logging { get; set; } = new();
    public AiTaggingConfig AiTagging { get; set; } = new();
    public ExternalApisConfig ExternalApis { get; set; } = new();
}

public class StorageConfig
{
    /// <summary>
    /// Path where the SQLite database is stored.
    /// Default: ./data/damebooru.db
    /// </summary>
    public string DatabasePath { get; set; } = "data/damebooru.db";

    /// <summary>
    /// Path where larger preview images are stored.
    /// Default: ./data/previews
    /// </summary>
    public string PreviewPath { get; set; } = "data/previews";

    /// <summary>
    /// Path where small square thumbnails are stored.
    /// Default: ./data/thumbnails
    /// </summary>
    public string ThumbnailPath { get; set; } = "data/thumbnails";

    /// <summary>
    /// Path for temporary files during processing.
    /// Default: ./data/temp
    /// </summary>
    public string TempPath { get; set; } = "data/temp";

    /// <summary>
    /// Path for ASP.NET data protection keys, which encrypt the login cookie.
    /// Must be persistent, or every restart logs the user out.
    /// Default: ./data/keys
    /// </summary>
    public string DataProtectionKeysPath { get; set; } = "data/keys";
}

public class ScannerConfig
{
    public int BatchSize { get; set; } = 100;
    public int Parallelism { get; set; } = 2;
    public bool EnableWatcher { get; set; } = true;
    public int WatcherDebounceMs { get; set; } = 2000;
    public int WatcherReloadIntervalSeconds { get; set; } = 30;
}

public class ProcessingConfig
{
    public bool RunScheduler { get; set; } = true;
    public int MetadataParallelism { get; set; } = 2;
    public int SimilarityParallelism { get; set; } = 2;
    public int ThumbnailParallelism { get; set; } = 2;
}

public class AuthConfig
{
    public bool Enabled { get; set; } = true;
    public string Username { get; set; } = "admin";
    public string Password { get; set; } = "change-me";
    public string ApiKey { get; set; } = string.Empty;
}

public class ProxyConfig
{
    public bool TrustForwardedHeaders { get; set; } = false;
}

public class LoggingConfig
{
    public DbLoggingConfig Db { get; set; } = new();
}

public class DbLoggingConfig
{
    public bool Enabled { get; set; } = true;
    public string MinimumLevel { get; set; } = "Warning";
    public int BatchSize { get; set; } = 100;
    public int FlushIntervalMs { get; set; } = 1000;
    public int ChannelCapacity { get; set; } = 10000;
    public int RetentionDays { get; set; } = 7;
    public int MaxRows { get; set; } = 10000;
    public int RetentionCheckIntervalMinutes { get; set; } = 15;
}

public class ExternalApisConfig
{
    public SauceNaoApiConfig SauceNao { get; set; } = new();
    public DanbooruApiConfig Danbooru { get; set; } = new();
    public GelbooruApiConfig Gelbooru { get; set; } = new();
    public IqdbApiConfig Iqdb { get; set; } = new();
}

public class ExternalApiClientConfig
{
    public string BaseUrl { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 30;
    public string UserAgent { get; set; } = "Damebooru/1.0";
}

public sealed class AiTaggingConfig : ExternalApiClientConfig
{
    public AiTaggingConfig()
    {
        BaseUrl = "http://ai-tagging:8000";
        TimeoutSeconds = 300;
    }

    public bool Enabled { get; set; } = false;
    public decimal MinConfidence { get; set; } = 0.01m;
    public int TopK { get; set; } = 256;
}

public sealed class SauceNaoApiConfig : ExternalApiClientConfig
{
    public SauceNaoApiConfig()
    {
        BaseUrl = "https://saucenao.com";
    }

    public string ApiKey { get; set; } = string.Empty;
    public int ResultsCount { get; set; } = 10;
    public int Database { get; set; } = 999;
    public decimal MinimumSimilarity { get; set; } = 60m;
}

public sealed class DanbooruApiConfig : ExternalApiClientConfig
{
    public DanbooruApiConfig()
    {
        BaseUrl = "https://danbooru.donmai.us";
    }

    public string Username { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;

    // On Danbooru's scale, which squares IQDB's raw score: 70 here is about 84 raw.
    public decimal MinimumSimilarity { get; set; } = 70m;
}

public sealed class GelbooruApiConfig : ExternalApiClientConfig
{
    public GelbooruApiConfig()
    {
        BaseUrl = "https://gelbooru.com";
    }

    public string UserId { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
}

public sealed class IqdbApiConfig : ExternalApiClientConfig
{
    public IqdbApiConfig()
    {
        BaseUrl = "https://iqdb.org";
    }

    public decimal MinimumSimilarity { get; set; } = 75m;
}
