namespace Damebooru.Core.Interfaces;

public static class JobKeys
{
    public static readonly JobKey ScanAllLibraries = JobKey.Parse("scan-all-libraries");
    public static readonly JobKey ExtractMetadata = JobKey.Parse("extract-metadata");
    public static readonly JobKey ComputeSimilarity = JobKey.Parse("compute-similarity");
    public static readonly JobKey FindDuplicates = JobKey.Parse("find-duplicates");
    public static readonly JobKey HardlinkExactDuplicateFiles = JobKey.Parse("hardlink-exact-duplicate-files");
    public static readonly JobKey GenerateThumbnails = JobKey.Parse("generate-thumbnails");
    public static readonly JobKey CleanupOrphanedThumbnails = JobKey.Parse("cleanup-orphaned-thumbnails");
    public static readonly JobKey CleanupInvalidExclusions = JobKey.Parse("cleanup-invalid-exclusions");
    public static readonly JobKey CleanupUnusedTags = JobKey.Parse("cleanup-unused-tags");
    public static readonly JobKey AutoTagPosts = JobKey.Parse("auto-tag-posts");
    public static readonly JobKey AiTagPosts = JobKey.Parse("ai-tag-posts");
    public static readonly JobKey ExportLibraryMetadata = JobKey.Parse("export-library-metadata");

    public static JobKey ScanLibrary(int libraryId) => JobKey.Parse($"scan-library-{libraryId}");
}
