using System.ComponentModel.DataAnnotations;
using Damebooru.Core.Entities;

namespace Damebooru.Core.DTOs;

public class CreateLibraryDto
{
    public string? Name { get; set; }

    [Required]
    public string Path { get; set; } = string.Empty;

    public LibraryKind Kind { get; set; } = LibraryKind.Library;
}

public class RenameLibraryDto
{
    [Required]
    [MinLength(1)]
    public string Name { get; set; } = string.Empty;
}

public class SetLibraryKindDto
{
    [EnumDataType(typeof(LibraryKind))]
    public LibraryKind Kind { get; set; }
}

public class AddLibraryPathPrefixDto
{
    [Required]
    [MinLength(1)]
    public string Path { get; set; } = string.Empty;
}

public class LibraryPathPrefixDto
{
    public int Id { get; set; }
    public string Path { get; set; } = string.Empty;
    public DateTime CreatedDate { get; set; }
}

public class AddLibraryIgnoredPathResultDto
{
    public LibraryPathPrefixDto IgnoredPath { get; set; } = new();
    public int RemovedPostCount { get; set; }
}

public class AddLibraryAutoTagExcludedPathResultDto
{
    public LibraryPathPrefixDto ExcludedPath { get; set; } = new();
}

public class LibraryDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public LibraryKind Kind { get; set; }
    public double ScanIntervalHours { get; set; }
    public int PostCount { get; set; }
    public long TotalSizeBytes { get; set; }
    public DateTime? LastImportDate { get; set; }
    public List<LibraryPathPrefixDto> IgnoredPaths { get; set; } = [];
    public List<LibraryPathPrefixDto> AutoTagExcludedPaths { get; set; } = [];
}
