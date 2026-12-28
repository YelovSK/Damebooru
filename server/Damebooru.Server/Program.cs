using Damebooru.Core.Config;
using Damebooru.Core.Interfaces;
using Damebooru.Core.Paths;
using Damebooru.Data;
using Damebooru.Processing;
using Damebooru.Processing.Services;
using Damebooru.Server.Endpoints;
using Damebooru.Server.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddKeyPerFile("/run/secrets", optional: true);
var damebooruConfig = builder.Configuration.GetSection(DamebooruConfig.SectionName).Get<DamebooruConfig>() ?? new DamebooruConfig();
TrimSecretLikeValues(damebooruConfig);
var authEnabled = damebooruConfig.Auth.Enabled;
var trustForwardedHeaders = damebooruConfig.Proxy.TrustForwardedHeaders;

builder.Services.Configure<DamebooruConfig>(builder.Configuration.GetSection(DamebooruConfig.SectionName));
builder.Services.PostConfigure<DamebooruConfig>(config => TrimSecretLikeValues(config));

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(StoragePathResolver.ResolvePath(
        builder.Environment.ContentRootPath,
        damebooruConfig.Storage.DataProtectionKeysPath,
        "data/keys")));

if (authEnabled)
{
    builder.Services
        .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie(options =>
        {
            options.Cookie.Name = "damebooru_auth";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.SlidingExpiration = true;
            options.ExpireTimeSpan = TimeSpan.FromDays(7);

            options.Events = new CookieAuthenticationEvents
            {
                OnRedirectToLogin = context =>
                {
                    if (IsApiOrGeneratedImagePath(context.Request.Path))
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return Task.CompletedTask;
                    }

                    context.Response.Redirect(context.RedirectUri);
                    return Task.CompletedTask;
                },
                OnRedirectToAccessDenied = context =>
                {
                    if (IsApiOrGeneratedImagePath(context.Request.Path))
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        return Task.CompletedTask;
                    }

                    context.Response.Redirect(context.RedirectUri);
                    return Task.CompletedTask;
                }
            };
        })
        .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, null);
}

builder.Services.AddResponseCompression(options => options.EnableForHttps = true);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth-login", context =>
    {
        var remoteIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: remoteIp,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true,
            });
    });
});

builder.Services.AddAuthorization(options =>
{
    if (authEnabled)
    {
        options.FallbackPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();

        options.AddPolicy(AuthPolicies.StatsRead, policy => policy
            .AddAuthenticationSchemes(CookieAuthenticationDefaults.AuthenticationScheme, ApiKeyAuthenticationHandler.SchemeName)
            .RequireAuthenticatedUser());
    }
    else
    {
        options.AddPolicy(AuthPolicies.StatsRead, policy => policy.RequireAssertion(_ => true));
    }
});

if (trustForwardedHeaders)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });
}


// Database
var resolvedConnectionString = StoragePathResolver.ResolveSqliteConnectionString(
    builder.Environment.ContentRootPath,
    builder.Configuration.GetConnectionString("DefaultConnection"),
    damebooruConfig.Storage.DatabasePath);

var sqlitePragmaInterceptor = new SqlitePragmaConnectionInterceptor();
builder.Services.AddDbContextFactory<DamebooruDbContext>(options =>
    options.UseSqlite(
            resolvedConnectionString,
            sqliteOptions => sqliteOptions.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
        .AddInterceptors(sqlitePragmaInterceptor));
builder.Services.AddScoped(sp =>
    sp.GetRequiredService<IDbContextFactory<DamebooruDbContext>>().CreateDbContext());

builder.Services.AddDamebooruProcessing(damebooruConfig);

var app = builder.Build();

// Auto-apply pending migrations on startup
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();
    var pendingMigrations = db.Database.GetPendingMigrations().ToList();
    if (pendingMigrations.Count > 0)
    {
        var sqliteDbPath = db.Database.GetDbConnection().DataSource;
        if (!string.IsNullOrWhiteSpace(sqliteDbPath) && File.Exists(sqliteDbPath))
        {
            var backupPath = SqliteDatabaseBackup.CreatePreMigrationBackup(db, sqliteDbPath);
            app.Logger.LogInformation("Backed up SQLite database before applying migrations: {BackupPath}", backupPath);
        }

        app.Logger.LogInformation("Applying {Count} pending migration(s): {Migrations}", pendingMigrations.Count, string.Join(", ", pendingMigrations));
    }

    db.Database.Migrate();

    // Reconcile stale "Running" executions left behind by shutdown/crash.
    var staleRunningExecutions = db.JobExecutions
        .Where(j => j.Status == JobStatus.Running && j.EndTime == null)
        .ToList();

    if (staleRunningExecutions.Count > 0)
    {
        var now = DateTime.UtcNow;
        foreach (var execution in staleRunningExecutions)
        {
            execution.Status = JobStatus.Cancelled;
            execution.EndTime = now;
            execution.Result = "Interrupted by a server restart.";
        }

        db.SaveChanges();
        app.Logger.LogWarning("Reconciled {Count} stale running job execution(s) on startup.", staleRunningExecutions.Count);
    }
}

if (trustForwardedHeaders)
{
    app.UseForwardedHeaders();
}

app.UseResponseCompression();
app.UseRateLimiter();

if (authEnabled)
{
    app.UseAuthentication();
}

var imagePaths = app.Services.GetRequiredService<GeneratedImagePaths>();
Directory.CreateDirectory(imagePaths.Previews);
Directory.CreateDirectory(imagePaths.Thumbnails);

GeneratedImageLayoutMigration.Run(imagePaths.Previews, imagePaths.Thumbnails, app.Logger);

app.Logger.LogInformation("Serving previews from: {Path}", imagePaths.Previews);
app.Logger.LogInformation("Serving thumbnails from: {Path}", imagePaths.Thumbnails);

if (authEnabled)
{
    app.Use(async (context, next) =>
    {
        if (IsGeneratedImagePath(context.Request.Path)
            && !(context.User.Identity?.IsAuthenticated ?? false))
        {
            await context.ChallengeAsync();
            return;
        }

        await next();
    });
}

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(imagePaths.Previews),
    RequestPath = MediaPaths.PreviewsRequestPath,
    OnPrepareResponse = SetGeneratedImageCacheHeaders
});

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(imagePaths.Thumbnails),
    RequestPath = MediaPaths.ThumbnailsRequestPath,
    OnPrepareResponse = SetGeneratedImageCacheHeaders
});

app.UseAuthorization();

var api = app.MapGroup("/api");
api.MapAdminEndpoints();
api.MapAuthEndpoints();
api.MapDuplicatesEndpoints();
api.MapInboxEndpoints();
api.MapJobsEndpoints();
api.MapLibrariesEndpoints();
api.MapLogsEndpoints();
api.MapPostsEndpoints();
api.MapSettingsEndpoints();
api.MapStatsEndpoints();
api.MapTagsEndpoints();

// Keeps unknown API routes from falling through to the client's index.html.
api.MapFallback(() => Results.NotFound());

// The client is only in wwwroot in the Docker image; locally the Angular dev server serves it.
app.MapStaticAssets().AllowAnonymous().Add(CacheHashedAssetForever);
app.MapFallbackToFile("index.html", new StaticFileOptions
{
    OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-cache"
}).AllowAnonymous();

app.Run();

static void TrimSecretLikeValues(DamebooruConfig config)
{
    config.Auth.Username = config.Auth.Username?.Trim() ?? string.Empty;
    config.Auth.Password = config.Auth.Password?.Trim() ?? string.Empty;
    config.Auth.ApiKey = config.Auth.ApiKey?.Trim() ?? string.Empty;

    config.ExternalApis.SauceNao.ApiKey = config.ExternalApis.SauceNao.ApiKey?.Trim() ?? string.Empty;
    config.ExternalApis.Danbooru.Username = config.ExternalApis.Danbooru.Username?.Trim() ?? string.Empty;
    config.ExternalApis.Danbooru.ApiKey = config.ExternalApis.Danbooru.ApiKey?.Trim() ?? string.Empty;
    config.ExternalApis.Gelbooru.UserId = config.ExternalApis.Gelbooru.UserId?.Trim() ?? string.Empty;
    config.ExternalApis.Gelbooru.ApiKey = config.ExternalApis.Gelbooru.ApiKey?.Trim() ?? string.Empty;
}

// Keyed by content hash, but not immutable: regenerating thumbnails rewrites files under the same URL.
// Private because they sit behind auth.
static void SetGeneratedImageCacheHeaders(Microsoft.AspNetCore.StaticFiles.StaticFileResponseContext context)
    => context.Context.Response.Headers.CacheControl = "private, max-age=604800";

// Angular puts a content hash in the name of every script and stylesheet, so a given URL never changes.
static void CacheHashedAssetForever(EndpointBuilder endpoint)
{
    if (endpoint is not RouteEndpointBuilder { RoutePattern.RawText: { } route }
        || !(route.EndsWith(".js") || route.EndsWith(".css")))
    {
        return;
    }

    var serveAsset = endpoint.RequestDelegate!;
    endpoint.RequestDelegate = context =>
    {
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return Task.CompletedTask;
        });
        return serveAsset(context);
    };
}

static bool IsApiOrGeneratedImagePath(PathString path)
    => path.StartsWithSegments("/api") || IsGeneratedImagePath(path);

static bool IsGeneratedImagePath(PathString path)
    => path.StartsWithSegments(MediaPaths.PreviewsRequestPath)
        || path.StartsWithSegments(MediaPaths.ThumbnailsRequestPath);
