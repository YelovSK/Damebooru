using Damebooru.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Data;

public partial class DamebooruDbContext : DbContext
{
    public DamebooruDbContext(DbContextOptions<DamebooruDbContext> options) : base(options)
    {
    }

    public DbSet<Library> Libraries { get; set; } = null!;
    public DbSet<Post> Posts { get; set; } = null!;
    public DbSet<PostFile> PostFiles { get; set; } = null!;
    public DbSet<Tag> Tags { get; set; } = null!;
    public DbSet<PostTag> PostTags { get; set; } = null!;
    public DbSet<TagAlias> TagAliases { get; set; } = null!;
    public DbSet<TagImplication> TagImplications { get; set; } = null!;
    public DbSet<TagImplicationDismissal> TagImplicationDismissals { get; set; } = null!;
    public DbSet<PostAiPrediction> PostAiPredictions { get; set; } = null!;
    public DbSet<PostSource> PostSources { get; set; } = null!;
    public DbSet<PostAutoTagScan> PostAutoTagScans { get; set; } = null!;
    public DbSet<PostAutoTagScanStep> PostAutoTagScanSteps { get; set; } = null!;
    public DbSet<PostAutoTagScanCandidate> PostAutoTagScanCandidates { get; set; } = null!;
    public DbSet<PostAutoTagScanSource> PostAutoTagScanSources { get; set; } = null!;
    public DbSet<PostAutoTagScanTag> PostAutoTagScanTags { get; set; } = null!;
    public DbSet<PostAuditEntry> PostAuditEntries { get; set; } = null!;

    public DbSet<JobExecution> JobExecutions { get; set; } = null!;
    public DbSet<ScheduledJob> ScheduledJobs { get; set; } = null!;

    public DbSet<ExcludedFile> ExcludedFiles { get; set; } = null!;
    public DbSet<LibraryIgnoredPath> LibraryIgnoredPaths { get; set; } = null!;
    public DbSet<LibraryAutoTagExcludedPath> LibraryAutoTagExcludedPaths { get; set; } = null!;
    public DbSet<VariantGroup> VariantGroups { get; set; } = null!;
    public DbSet<PostPair> PostPairs { get; set; } = null!;
    public DbSet<AppLogEntry> AppLogEntries { get; set; } = null!;
    public DbSet<AutoTagDiscoverySettings> AutoTagDiscoverySettings { get; set; } = null!;
    public DbSet<DuplicateDetectionSettings> DuplicateDetectionSettings { get; set; } = null!;
    public DbSet<AiTaggingSettings> AiTaggingSettings { get; set; } = null!;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>()
            .HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>()
            .HaveConversion<NullableUtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Configure PostTag composite key
        modelBuilder.Entity<PostTag>()
            .HasKey(pt => new { pt.PostId, pt.TagId, pt.Source });

        modelBuilder.Entity<PostTag>()
            .HasOne(pt => pt.Post)
            .WithMany(p => p.PostTags)
            .HasForeignKey(pt => pt.PostId);

        modelBuilder.Entity<PostTag>()
            .HasOne(pt => pt.Tag)
            .WithMany(t => t.PostTags)
            .HasForeignKey(pt => pt.TagId);

        modelBuilder.Entity<PostAiPrediction>()
            .HasKey(p => new { p.PostId, p.TagName });

        modelBuilder.Entity<PostAiPrediction>()
            .HasOne(p => p.Post)
            .WithMany()
            .HasForeignKey(p => p.PostId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PostSource>()
            .HasOne(ps => ps.Post)
            .WithMany(p => p.Sources)
            .HasForeignKey(ps => ps.PostId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PostAutoTagScan>()
            .HasOne(scan => scan.Post)
            .WithMany()
            .HasForeignKey(scan => scan.PostId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PostAutoTagScanStep>()
            .HasOne(step => step.Scan)
            .WithMany(scan => scan.Steps)
            .HasForeignKey(step => step.ScanId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PostAutoTagScanCandidate>()
            .HasOne(candidate => candidate.Scan)
            .WithMany(scan => scan.Candidates)
            .HasForeignKey(candidate => candidate.ScanId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PostAutoTagScanSource>()
            .HasOne(source => source.Scan)
            .WithMany(scan => scan.Sources)
            .HasForeignKey(source => source.ScanId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PostAutoTagScanTag>()
            .HasOne(tag => tag.Scan)
            .WithMany(scan => scan.Tags)
            .HasForeignKey(tag => tag.ScanId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PostAuditEntry>()
            .HasOne(e => e.Post)
            .WithMany()
            .HasForeignKey(e => e.PostId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PostFile>()
            .HasOne(pf => pf.Post)
            .WithMany(p => p.PostFiles)
            .HasForeignKey(pf => pf.PostId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PostFile>()
            .HasOne(pf => pf.Library)
            .WithMany()
            .HasForeignKey(pf => pf.LibraryId)
            .OnDelete(DeleteBehavior.Cascade);
            
        modelBuilder.Entity<JobExecution>()
            .HasIndex(j => j.JobName);

        modelBuilder.Entity<JobExecution>()
            .HasIndex(j => j.JobKey);
            
        modelBuilder.Entity<JobExecution>()
            .HasIndex(j => j.StartTime);

        // Indexes for performance
        modelBuilder.Entity<Post>()
            .HasIndex(p => new { p.ImportDate, p.Id });

        modelBuilder.Entity<Post>()
            .HasIndex(p => new { p.FileModifiedDate, p.Id });

        modelBuilder.Entity<Post>()
            .HasIndex(p => p.ContentHash)
            .IsUnique();

        modelBuilder.Entity<Post>()
            .HasIndex(p => p.IsFavorite);

        // Finding similar posts reads every hash, which is faster from this index than from the much wider rows.
        modelBuilder.Entity<Post>()
            .HasIndex(p => p.PdqHash256);

        modelBuilder.Entity<PostFile>()
            .HasIndex(pf => new { pf.LibraryId, pf.RelativePath })
            .IsUnique();

        modelBuilder.Entity<PostFile>()
            .HasIndex(pf => new { pf.LibraryId, pf.FileIdentityDevice, pf.FileIdentityValue });

        modelBuilder.Entity<PostFile>()
            .HasIndex(pf => new { pf.PostId, pf.Id });

        modelBuilder.Entity<PostTag>()
            .HasIndex(p => new { p.TagId, p.PostId, p.Source });

        modelBuilder.Entity<PostTag>()
            .HasIndex(p => new { p.PostId, p.Source });

        modelBuilder.Entity<PostSource>()
            .HasIndex(ps => new { ps.PostId, ps.Order })
            .IsUnique();

        modelBuilder.Entity<PostAutoTagScan>()
            .HasIndex(scan => scan.PostId)
            .IsUnique();

        modelBuilder.Entity<PostAutoTagScan>()
            .HasIndex(scan => new { scan.Status, scan.LastCompletedAtUtc });

        modelBuilder.Entity<PostAutoTagScanStep>()
            .HasIndex(step => new { step.ScanId, step.Provider, step.Kind })
            .IsUnique();

        modelBuilder.Entity<PostAutoTagScanStep>()
            .HasIndex(step => new { step.Provider, step.Status, step.NextRetryAtUtc });

        modelBuilder.Entity<PostAutoTagScanCandidate>()
            .HasIndex(candidate => new { candidate.ScanId, candidate.DiscoveryProvider, candidate.Provider, candidate.ExternalPostId })
            .IsUnique();

        modelBuilder.Entity<PostAutoTagScanSource>()
            .HasIndex(source => new { source.ScanId, source.Provider, source.Url })
            .IsUnique();

        modelBuilder.Entity<PostAutoTagScanTag>()
            .HasIndex(tag => new { tag.ScanId, tag.Provider, tag.ExternalPostId, tag.Name })
            .IsUnique();

        modelBuilder.Entity<PostAuditEntry>()
            .HasIndex(e => new { e.PostId, e.Id });

        modelBuilder.Entity<PostAuditEntry>()
            .HasIndex(e => e.OccurredAtUtc);

        modelBuilder.Entity<Tag>()
            .HasIndex(t => t.Name)
            .IsUnique();

        modelBuilder.Entity<TagAlias>()
            .HasKey(a => a.Name);

        modelBuilder.Entity<TagAlias>()
            .HasOne(a => a.TargetTag)
            .WithMany(t => t.Aliases)
            .HasForeignKey(a => a.TargetTagId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<TagImplication>(implication =>
        {
            implication.HasKey(i => new { i.TagId, i.ImpliedTagId });
            implication.HasOne(i => i.Tag).WithMany().HasForeignKey(i => i.TagId).OnDelete(DeleteBehavior.Cascade);
            implication.HasOne(i => i.ImpliedTag).WithMany().HasForeignKey(i => i.ImpliedTagId).OnDelete(DeleteBehavior.Cascade);
            implication.HasIndex(i => i.ImpliedTagId);
        });

        modelBuilder.Entity<TagImplicationDismissal>(dismissal =>
        {
            dismissal.HasKey(d => new { d.TagId, d.ImpliedTagId });
            dismissal.HasOne(d => d.Tag).WithMany().HasForeignKey(d => d.TagId).OnDelete(DeleteBehavior.Cascade);
            dismissal.HasOne(d => d.ImpliedTag).WithMany().HasForeignKey(d => d.ImpliedTagId).OnDelete(DeleteBehavior.Cascade);
            dismissal.HasIndex(d => d.ImpliedTagId);
        });

        modelBuilder.Entity<Post>()
            .HasOne(p => p.VariantGroup)
            .WithMany(g => g.Posts)
            .HasForeignKey(p => p.VariantGroupId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<PostPair>(pair =>
        {
            pair.HasKey(p => new { p.PostAId, p.PostBId });
            pair.HasOne(p => p.PostA).WithMany().HasForeignKey(p => p.PostAId).OnDelete(DeleteBehavior.Cascade);
            pair.HasOne(p => p.PostB).WithMany().HasForeignKey(p => p.PostBId).OnDelete(DeleteBehavior.Cascade);
            pair.HasIndex(p => p.PostBId);
        });

        // Exclusion list
        modelBuilder.Entity<ExcludedFile>()
            .HasOne(e => e.Library)
            .WithMany()
            .HasForeignKey(e => e.LibraryId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ExcludedFile>()
            .HasIndex(e => new { e.LibraryId, e.RelativePath })
            .IsUnique();

        modelBuilder.Entity<LibraryIgnoredPath>()
            .HasOne(p => p.Library)
            .WithMany()
            .HasForeignKey(p => p.LibraryId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<LibraryIgnoredPath>()
            .HasIndex(p => new { p.LibraryId, p.RelativePathPrefix })
            .IsUnique();

        modelBuilder.Entity<LibraryAutoTagExcludedPath>()
            .HasOne(p => p.Library)
            .WithMany()
            .HasForeignKey(p => p.LibraryId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<LibraryAutoTagExcludedPath>()
            .HasIndex(p => new { p.LibraryId, p.RelativePathPrefix })
            .IsUnique();

        modelBuilder.Entity<AppLogEntry>()
            .HasIndex(e => e.TimestampUtc);

        modelBuilder.Entity<AppLogEntry>()
            .HasIndex(e => new { e.Level, e.TimestampUtc });

        modelBuilder.Entity<AppLogEntry>()
            .HasIndex(e => new { e.Category, e.TimestampUtc });

        modelBuilder.Entity<AutoTagDiscoverySettings>()
            .HasData(new AutoTagDiscoverySettings
            {
                Id = 1,
                SauceNaoEnabled = true,
                SauceNaoPrivacyMode = false,
                IqdbEnabled = true,
                DanbooruEnabled = true,
                GelbooruEnabled = true
            });

        modelBuilder.Entity<DuplicateDetectionSettings>()
            .HasData(new DuplicateDetectionSettings
            {
                Id = 1,
                PerceptualSimilarityThresholdPercent = Core.Entities.DuplicateDetectionSettings.DefaultPerceptualSimilarityThresholdPercent
            });

        modelBuilder.Entity<AiTaggingSettings>()
            .HasData(new AiTaggingSettings
            {
                Id = 1,
                SuggestionThreshold = Core.Entities.AiTaggingSettings.DefaultSuggestionThreshold,
                ApplyThreshold = Core.Entities.AiTaggingSettings.DefaultApplyThreshold
            });
    }
}
