namespace SpaceSnoop.Core.Export;

internal static class ExportFile
{
    internal static void Save(
        string destination,
        Action<Stream> write,
        CancellationToken cancel,
        Action<Exception, string>? reportCleanupFailure)
    {
        cancel.ThrowIfCancellationRequested();
        var path = Path.GetFullPath(destination);
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $"spacesnoop-{Guid.NewGuid():N}.tmp");
        var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.SequentialScan);
        try
        {
            using (output)
            {
                write(output);
            }

            cancel.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                reportCleanupFailure?.Invoke(exception, temporary);
            }

            throw;
        }
    }
}
