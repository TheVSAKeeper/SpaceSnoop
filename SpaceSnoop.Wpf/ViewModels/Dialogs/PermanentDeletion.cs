using System.IO;
using System.IO.Enumeration;

namespace SpaceSnoop.Wpf.ViewModels.Dialogs;

internal sealed class PermanentDeletion(int workers, Action<CancellationToken> wait, CancellationToken token)
{
    private static readonly EnumerationOptions Options = new() { AttributesToSkip = 0, IgnoreInaccessible = false };
    private int _files;
    private volatile string? _current;

    internal int Files => Volatile.Read(ref _files);

    internal string? Current => _current is { } path ? DiskSpaceCalculator.FromEnumerationPath(path) : null;

    internal void Delete(string path)
    {
        CheckStop();
        if (!Path.IsPathFullyQualified(path) || Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))) is null)
        {
            throw new IOException(Strings.Dialog_Delete_RootForbidden);
        }

        _current = null;
        var full = DiskSpaceCalculator.ToEnumerationPath(path);
        var attributes = File.GetAttributes(full);
        if ((attributes & FileAttributes.Directory) == 0)
        {
            File.Delete(full);
            return;
        }

        var directories = new Stack<string>();
        var files = Enumerate(full, directories);
        try
        {
            Parallel.ForEach(files, new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = workers }, DeleteFile);
        }
        catch (AggregateException exception)
        {
            throw exception.Flatten().InnerExceptions[0];
        }

        while (directories.TryPop(out var directory))
        {
            CheckStop();
            Directory.Delete(directory, false);
        }

        _current = null;
    }

    private IEnumerable<string> Enumerate(string root, Stack<string> directories)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out var directory))
        {
            CheckStop();
            directories.Push(directory);
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            var entries = new FileSystemEnumerable<(string Path, bool IsDirectory)>(
                directory, static (ref FileSystemEntry entry) => (entry.ToFullPath(), entry.IsDirectory), Options);
            foreach (var entry in entries)
            {
                token.ThrowIfCancellationRequested();
                if (entry.IsDirectory)
                {
                    pending.Push(entry.Path);
                }
                else
                {
                    yield return entry.Path;
                }
            }
        }
    }

    private void DeleteFile(string path)
    {
        CheckStop();
        File.Delete(path);
        _current = path;
        Interlocked.Increment(ref _files);
    }

    private void CheckStop()
    {
        wait(token);
        token.ThrowIfCancellationRequested();
    }
}
