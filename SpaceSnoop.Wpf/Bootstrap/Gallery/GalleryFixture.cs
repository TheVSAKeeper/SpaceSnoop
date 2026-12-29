using System.Diagnostics;
using System.IO;

namespace SpaceSnoop.Wpf.Bootstrap.Gallery;

public sealed class GalleryFixture : IDisposable
{
    private FileStream? _lease;

    public string Root { get; }

    public string Left { get; }

    public string Right { get; }

    internal GalleryFixture(string? temporaryDirectory = null)
    {
        var parent = Directory.CreateDirectory(Path.Combine(temporaryDirectory ?? Path.GetTempPath(), GalleryFixtures.FolderName));
        CheckPath(parent);
        foreach (var run in parent.EnumerateDirectories("run-*"))
        {
            Recover(run);
        }

        var id = Guid.NewGuid();
        var directory = parent.CreateSubdirectory($"run-{id:N}");
        CheckPath(directory);
        Root = Path.Combine(directory.FullName, "data");
        Left = Path.Combine(Root, "project");
        Right = Path.Combine(Root, "backup");
        _lease = File.Open(Path.Combine(directory.FullName, ".lease"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            _lease.Write(id.ToByteArray());
            _lease.Flush();
            CheckPath(Directory.CreateDirectory(Root));
        }
        catch
        {
            _lease.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        var lease = Interlocked.Exchange(ref _lease, null);
        if (lease is not null)
        {
            Remove(lease);
        }
    }

    private static void Recover(DirectoryInfo run)
    {
        if (!Guid.TryParseExact(run.Name.AsSpan(4), "N", out var id))
        {
            return;
        }

        try
        {
            CheckPath(run);
            var marker = new FileInfo(Path.Combine(run.FullName, ".lease"));
            if (!marker.Exists || marker.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return;
            }

            using var lease = marker.Open(FileMode.Open, FileAccess.Read, FileShare.None);
            Span<byte> bytes = stackalloc byte[16];
            if (lease.Length == bytes.Length)
            {
                lease.ReadExactly(bytes);
                if (new Guid(bytes) == id)
                {
                    Remove(lease);
                }
            }
        }
        catch (IOException)
        {
            // Другой запуск удерживает маркер или уже убрал его.
        }
        catch (UnauthorizedAccessException)
        {
            // Чужой маркер.
        }
    }

    private static void Remove(FileStream lease)
    {
        var run = Directory.GetParent(lease.Name)!;
        try
        {
            using (lease)
            {
                CheckPath(run);
                var directory = new DirectoryInfo(Path.Combine(run.FullName, "data"));
                if (directory.Exists)
                {
                    CheckPath(directory);
                    CheckContents(directory);
                    directory.Delete(recursive: true);
                }
            }

            File.Delete(lease.Name);
            run.Delete();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning(Strings.Format_Gallery_CleanupFailed(run.FullName, exception.Message));
        }
    }

    private static void CheckPath(DirectoryInfo item)
    {
        for (var current = item; current != null; current = current.Parent)
        {
            if (current.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException(current.FullName);
            }
        }
    }

    private static void CheckContents(DirectoryInfo directory)
    {
        foreach (var item in directory.EnumerateFileSystemInfos())
        {
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException(item.FullName);
            }

            if (item is DirectoryInfo child)
            {
                CheckContents(child);
            }
            else
            {
                using var probe = File.Open(item.FullName, FileMode.Open, FileAccess.Read, FileShare.None);
            }
        }
    }
}
