using System.Collections.Concurrent;
using System.IO;
using System.Security;

namespace SpaceSnoop.Wpf.ViewModels.Sync;

internal static partial class SyncPlanNarrative
{
    private const int RecycleProbeParallelism = 4;

    private static readonly Func<string, bool> DefaultSupportsRecycleBin = RecycleBin.SupportsRecycleBin;

    internal static string NetworkDeleteWarning => Strings.Sync_Plan_NetworkDeleteWarning;

    internal static Func<string, bool> SupportsRecycleBin { get; set; } = DefaultSupportsRecycleBin;

    internal static bool HasUncDeleteOrOverwrite(ComparisonResult result, bool recycleOverwritten)
    {
        var leftUnc = UncPath.IsUnc(result.LeftPath);
        var rightUnc = UncPath.IsUnc(result.RightPath);

        if (!leftUnc && !rightUnc)
        {
            return false;
        }

        return HasUncAction(result.Root, leftUnc, rightUnc, recycleOverwritten);
    }

    internal static bool HasNetworkDeleteOrOverwrite(
        ComparisonResult result,
        bool recycleOverwritten,
        CancellationToken cancellationToken = default,
        bool forHint = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var targets = RecycleTargets(result, recycleOverwritten, cancellationToken).GetEnumerator();

        if (!targets.MoveNext())
        {
            return false;
        }

        var probe = SupportsRecycleBin;
        var isDefaultProbe = ReferenceEquals(probe, DefaultSupportsRecycleBin);
        var cache = new ConcurrentDictionary<string, Lazy<bool>>(RecycleProbeParallelism, RecycleProbeParallelism, StringComparer.OrdinalIgnoreCase);

        bool Supported(string path)
        {
            return cache.GetOrAdd(path, static (key, read) => new(() => read(key)), probe).Value;
        }

        var leftNoBin = !Supported(result.LeftPath);
        cancellationToken.ThrowIfCancellationRequested();
        var rightNoBin = !Supported(result.RightPath);

        bool Permanent(RecycleTarget target)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if ((target.Left ? leftNoBin : rightNoBin) || !Supported(target.Directory))
            {
                return true;
            }

            return target.File is { } file && (!isDefaultProbe || IsReparsePoint(file)) && !Supported(file);
        }

        if (Permanent(targets.Current))
        {
            return true;
        }

        if (!targets.MoveNext())
        {
            return false;
        }

        IEnumerable<RecycleTarget> Remaining()
        {
            do
            {
                yield return targets.Current;
            } while (targets.MoveNext());
        }

        if (forHint || leftNoBin || rightNoBin)
        {
            return Remaining().Any(Permanent);
        }

        var options = new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, RecycleProbeParallelism),
        };

        var check = Parallel.ForEach(
            Remaining(),
            options,
            (target, loop) =>
            {
                if (Permanent(target))
                {
                    loop.Stop();
                }
            });

        return !check.IsCompleted;
    }

    internal static bool HasUnblockedNetworkDelete(ComparisonResult result)
    {
        var probe = SupportsRecycleBin;
        var isDefaultProbe = ReferenceEquals(probe, DefaultSupportsRecycleBin);
        var cache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var leftNoBin = !SupportsPath(result.LeftPath, cache, probe);
        var rightNoBin = !SupportsPath(result.RightPath, cache, probe);

        return SyncEngine.FindPermanentNetworkDeletePath(
            result,
            path =>
            {
                if (leftNoBin && IsUnderBase(path, result.LeftPath))
                {
                    return false;
                }

                if (rightNoBin && IsUnderBase(path, result.RightPath))
                {
                    return false;
                }

                if (cache.TryGetValue(path, out var cached))
                {
                    return cached;
                }

                var parent = Path.GetDirectoryName(path);

                if (!string.IsNullOrEmpty(parent) && !SupportsPath(parent, cache, probe))
                {
                    cache[path] = false;
                    return false;
                }

                if (!isDefaultProbe || string.IsNullOrEmpty(parent))
                {
                    var supported = probe(path);
                    cache[path] = supported;
                    return supported;
                }

                var fileSupported = !IsReparsePoint(path) || probe(path);
                cache[path] = fileSupported;
                return fileSupported;
            }) is not null;
    }

    internal static bool TargetsWithoutRecycleBin(
        string leftPath,
        string rightPath,
        SyncMode mode,
        bool mirror,
        bool recycleOverwritten)
    {
        if (!mirror && !recycleOverwritten)
        {
            return false;
        }

        return mode switch
        {
            SyncMode.LeftToRight => !string.IsNullOrWhiteSpace(rightPath) && !SupportsRecycleBin(rightPath),
            SyncMode.RightToLeft => !string.IsNullOrWhiteSpace(leftPath) && !SupportsRecycleBin(leftPath),
            _ => (!string.IsNullOrWhiteSpace(leftPath) && !SupportsRecycleBin(leftPath))
                || (!string.IsNullOrWhiteSpace(rightPath) && !SupportsRecycleBin(rightPath)),
        };
    }

    private static bool HasUncAction(DirectoryComparison dir, bool leftUnc, bool rightUnc, bool recycleOverwritten)
    {
        foreach (var file in dir.Files)
        {
            if (leftUnc && (file.Action == SyncAction.DeleteLeft || (recycleOverwritten && file.Action == SyncAction.CopyToLeft && file.Status == ComparisonStatus.Modified)))
            {
                return true;
            }

            if (rightUnc && (file.Action == SyncAction.DeleteRight || (recycleOverwritten && file.Action == SyncAction.CopyToRight && file.Status == ComparisonStatus.Modified)))
            {
                return true;
            }
        }

        foreach (var sub in dir.SubDirectories)
        {
            if ((leftUnc && sub.Action == SyncAction.DeleteLeft)
                || (rightUnc && sub.Action == SyncAction.DeleteRight)
                || HasUncAction(sub, leftUnc, rightUnc, recycleOverwritten))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<RecycleTarget> RecycleTargets(
        ComparisonResult result,
        bool recycleOverwritten,
        CancellationToken cancellationToken)
    {
        var pending = new Stack<DirectoryComparison>();
        pending.Push(result.Root);

        while (pending.TryPop(out var dir))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? left = null;
            string? right = null;

            if (!ReferenceEquals(dir, result.Root))
            {
                if (dir.Action == SyncAction.DeleteLeft)
                {
                    left = Path.Combine(result.LeftPath, dir.RelativePath);
                    yield return new(left, null, true);
                }
                else if (dir.Action == SyncAction.DeleteRight)
                {
                    right = Path.Combine(result.RightPath, dir.RelativePath);
                    yield return new(right, null, false);
                }
            }

            foreach (var file in dir.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (file.Action == SyncAction.DeleteLeft || (recycleOverwritten && file.Action == SyncAction.CopyToLeft && file.Status == ComparisonStatus.Modified))
                {
                    left ??= CombineBase(result.LeftPath, dir.RelativePath);
                    yield return new(left, Path.Combine(result.LeftPath, file.RelativePath), true);
                }
                else if (file.Action == SyncAction.DeleteRight || (recycleOverwritten && file.Action == SyncAction.CopyToRight && file.Status == ComparisonStatus.Modified))
                {
                    right ??= CombineBase(result.RightPath, dir.RelativePath);
                    yield return new(right, Path.Combine(result.RightPath, file.RelativePath), false);
                }
            }

            for (var index = dir.SubDirectories.Count - 1; index >= 0; index--)
            {
                pending.Push(dir.SubDirectories[index]);
            }
        }
    }

    private static string CombineBase(string basePath, string relativePath)
    {
        return string.IsNullOrEmpty(relativePath) ? basePath : Path.Combine(basePath, relativePath);
    }

    private static bool SupportsPath(string path, Dictionary<string, bool> cache, Func<string, bool> probe)
    {
        if (cache.TryGetValue(path, out var supported))
        {
            return supported;
        }

        supported = probe(path);
        cache[path] = supported;
        return supported;
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException
            or PathTooLongException)
        {
            return false;
        }
    }

    private static bool IsUnderBase(string path, string basePath)
    {
        var trimmed = basePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (trimmed.Length == 0)
        {
            return false;
        }

        return path.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase)
            && (path.Length == trimmed.Length
                || path[trimmed.Length] == Path.DirectorySeparatorChar
                || path[trimmed.Length] == Path.AltDirectorySeparatorChar);
    }

    private readonly record struct RecycleTarget(string Directory, string? File, bool Left);
}
