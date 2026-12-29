using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Damebooru.Processing.Services.Files;

/// <summary>
/// Copies only a file's content, so the copy gets the permissions any new file in its folder would get.
/// <see cref="File.Copy(string, string)"/> also applies the source's Unix mode, which discards inherited ACLs on some
/// file systems and can leave the copy unreadable.
/// </summary>
internal static partial class FileContentCopier
{
    private const uint FiClone = 0x40049409;

    public static void Copy(string sourcePath, string destinationPath)
    {
        using var source = File.OpenRead(sourcePath);
        using var destination = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write);

        // Cloning shares the data blocks instead of copying them. It fails on file systems without support for it.
        if (OperatingSystem.IsLinux() && LinuxIoctl(destination.SafeFileHandle, FiClone, source.SafeFileHandle) == 0)
        {
            return;
        }

        source.CopyTo(destination);
    }

    [LibraryImport("libc", EntryPoint = "ioctl")]
    private static partial int LinuxIoctl(SafeFileHandle destination, nuint request, SafeFileHandle source);
}
