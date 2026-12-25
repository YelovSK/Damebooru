namespace Damebooru.Core.Interfaces;

public static class JobKeys
{
    public static readonly JobKey ScanAllLibraries = JobKey.Parse("scan-all-libraries");

    public static JobKey ScanLibrary(int libraryId) => JobKey.Parse($"scan-library-{libraryId}");
}
