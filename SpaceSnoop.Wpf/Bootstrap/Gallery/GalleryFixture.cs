using System.Diagnostics;
using System.IO;

namespace SpaceSnoop.Wpf.Bootstrap.Gallery;

public sealed class GalleryFixture : IDisposable
{
    private bool _disposed;

    public string Root { get; }

    public string Left { get; }

    public string Right { get; }

    internal GalleryFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), GalleryFixtures.FolderName, Guid.NewGuid().ToString("N"));
        Left = Path.Combine(Root, "project");
        Right = Path.Combine(Root, "backup");
        Directory.CreateDirectory(Root);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
            // Каталог уже удалён.
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning(Strings.Format_Gallery_CleanupFailed(Root, exception.Message));
        }
    }
}
