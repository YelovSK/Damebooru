namespace Damebooru.Core.Entities;

public interface ILibraryPathPrefix
{
    int Id { get; set; }
    int LibraryId { get; set; }
    string RelativePathPrefix { get; set; }
    DateTime CreatedDate { get; set; }
}
