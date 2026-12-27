using System.IO;
using System.IO.Enumeration;

namespace SpaceSnoop.Wpf.ViewModels.Dialogs;

internal sealed partial class PermanentDeletion(
    bool fast,
    Action<CancellationToken> wait,
    CancellationToken token,
    Func<string, StorageKind>? detectMedia = null)
{
    private const int FastWorkers = 8;
    private static readonly EnumerationOptions Options = new() { AttributesToSkip = 0, IgnoreInaccessible = false };
    private int _files;
    private volatile string? _current;

    internal int Files => Volatile.Read(ref _files);

    internal string? Current => _current is { } path ? DiskSpaceCalculator.FromEnumerationPath(path) : null;

    private int Workers => fast ? FastWorkers : 2;

    internal bool UseSharedQueue(DirectorySpace? scan)
    {
        if (scan is not { TotalDirectoryCount: > 0 })
        {
            return fast;
        }

        // С двумя потоками выигрыш от общего обхода пропадает уже при двух файлах на папку.
        // В быстром режиме делим обход, пока файлов на папку не хватает для всех потоков.
        // Оценка влияет только на порядок работы. Пути берём заново с диска.
        var directories = scan.TotalDirectoryCount + 1L;
        return fast ? scan.TotalFileCount < directories * FastWorkers : scan.TotalFileCount <= directories;
    }

    internal void Delete(string path, DirectorySpace? scan = null)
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

        try
        {
            if (UseSharedQueue(scan))
            {
                var directories = scan?.TotalDirectoryCount ?? 0;
                var adaptive = UseAdaptiveQueue(path, directories);
                new DeletionQueue(this, adaptive, scan?.TotalFileCount == 0 ? directories : 0).Run(full);
            }
            else
            {
                DeleteInOrder(full, Workers);
            }
        }
        catch (AggregateException exception)
        {
            throw exception.Flatten().InnerExceptions[0];
        }

        _current = null;
    }

    private void DeleteInOrder(string root, int workers)
    {
        var directories = new Stack<string>();
        var files = Enumerate(root, directories);
        Parallel.ForEach(files, new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = workers }, DeleteFile);
        while (directories.TryPop(out var directory))
        {
            DeleteDirectory(directory);
        }
    }

    private IEnumerable<string> Enumerate(string root, Stack<string> directories)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out var directory))
        {
            CheckStop();
            directories.Push(directory);
            foreach (var entry in Entries(directory))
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

    private static IEnumerable<(string Path, bool IsDirectory)> Entries(string directory)
    {
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
        {
            return [];
        }

        return new FileSystemEnumerable<(string Path, bool IsDirectory)>(
            directory, static (ref FileSystemEntry entry) => (entry.ToFullPath(), entry.IsDirectory), Options);
    }

    private void DeleteDirectory(string path)
    {
        CheckStop();
        Directory.Delete(path, false);
        _current = path;
    }

    private void DeleteFile(string path)
    {
        CheckStop();
        RemoveFile(path);
    }

    private void RemoveFile(string path)
    {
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
