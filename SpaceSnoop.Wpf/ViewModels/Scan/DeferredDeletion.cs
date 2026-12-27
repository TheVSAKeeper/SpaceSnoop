using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SpaceSnoop.Wpf.ViewModels.Scan;

internal sealed record DeferredItem(string Path, bool IsDirectory, long Bytes, string Digest)
{
    internal SpaceBase ForReview()
    {
        var parent = new DirectorySpace(System.IO.Path.GetDirectoryName(Path)!, null, default, default);
        var name = System.IO.Path.GetFileName(Path);
        return IsDirectory ? new SavedDirectory(name, parent, Bytes) : new SavedFile(name, parent, Bytes);
    }

    private sealed class SavedDirectory(string name, DirectorySpace parent, long bytes)
        : DirectorySpace(name, parent, default, default)
    {
        public override long TotalSize => bytes;
    }

    private sealed class SavedFile(string name, DirectorySpace parent, long bytes) : SpaceBase(parent, default, default)
    {
        public override string Name => name;
        public override long TotalSize => bytes;
    }
}

internal sealed class DeferredDeletion(string file)
{
    private static readonly byte[] Purpose = "SpaceSnoop/deferred-deletion/v1"u8.ToArray();

    internal bool Exists => File.Exists(file);

    internal DeferredItem[] Read()
    {
        var data = ProtectedData.Unprotect(File.ReadAllBytes(file), Purpose, DataProtectionScope.CurrentUser);
        var items = JsonSerializer.Deserialize<DeferredItem[]>(data);
        if (items is not { Length: > 0 } || items.Any(item => item is null || item.Bytes < 0 || item.Digest is not { Length: 64 })
            || items.Select(item => item.Path).Distinct(StringComparer.Ordinal).Count() != items.Length)
        {
            throw new InvalidDataException();
        }

        foreach (var item in items)
        {
            ValidatePath(item.Path);
        }

        return items;
    }

    internal void Save(IReadOnlyList<DeleteRowViewModel> rows, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Exists || rows.Count == 0 || rows.Select(row => row.Path).Distinct(StringComparer.Ordinal).Count() != rows.Count)
        {
            throw new IOException(Strings.Dialog_Delete_SaveFailed);
        }

        var items = new List<DeferredItem>(rows.Count);
        foreach (var row in rows)
        {
            var item = Capture(row.Path, token);
            if (item.IsDirectory != row.IsDirectory || item.Bytes != row.SizeBytes)
            {
                throw new IOException(Strings.Dialog_Delete_Changed);
            }

            items.Add(item);
        }

        token.ThrowIfCancellationRequested();
        Write(items, false);
    }

    internal void RemoveDeleted(DeferredItem[] original, IReadOnlyList<SpaceBase> deleted)
    {
        if (deleted.Count == 0 || !Read().SequenceEqual(original))
        {
            return;
        }

        var paths = deleted.Select(item => item.AbsolutePath).ToHashSet(StringComparer.Ordinal);
        var remaining = original.Where(item => !paths.Contains(item.Path)).ToArray();
        if (remaining.Length == 0)
        {
            Forget();
        }
        else
        {
            Write(remaining, true);
        }
    }

    internal void Forget()
    {
        File.Delete(file);
    }

    internal static void Verify(DeferredItem item, CancellationToken token, Action<CancellationToken>? wait = null)
    {
        if (Capture(item.Path, token, wait) != item)
        {
            throw new IOException(Strings.Dialog_Delete_Changed);
        }
    }

    private static void ValidatePath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || Path.GetFileName(path).Length == 0 || Path.GetFullPath(path) != path
            || path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)
            || path.AsSpan(Path.GetPathRoot(path)!.Length).Contains(':'))
        {
            throw new IOException(Strings.Dialog_Delete_Unsafe);
        }
    }

    private static DeferredItem Capture(string path, CancellationToken token, Action<CancellationToken>? wait = null)
    {
        token.ThrowIfCancellationRequested();
        ValidatePath(path);
        for (var parent = Directory.GetParent(path); parent is not null; parent = parent.Parent)
        {
            CheckLink(parent.Attributes);
        }

        using var hash = SHA256.Create();
        using var stream = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
        using var writer = new BinaryWriter(stream, new UTF8Encoding(false, true), true);
        var buffer = new byte[81920];
        var pending = new Stack<string>();
        var root = DiskSpaceCalculator.ToEnumerationPath(path);
        pending.Push(root);
        var isDirectory = false;
        long bytes = 0;
        while (pending.TryPop(out var current))
        {
            wait?.Invoke(token);
            token.ThrowIfCancellationRequested();
            var attributes = File.GetAttributes(current);
            CheckLink(attributes);
            var directory = (attributes & FileAttributes.Directory) != 0;
            if (current == root)
            {
                isDirectory = directory;
            }

            writer.Write(current);
            writer.Write(directory);
            writer.Write(File.GetCreationTimeUtc(current).Ticks);
            writer.Write(File.GetLastWriteTimeUtc(current).Ticks);
            if (directory)
            {
                var children = new List<string>();
                foreach (var child in Directory.EnumerateFileSystemEntries(current))
                {
                    wait?.Invoke(token);
                    token.ThrowIfCancellationRequested();
                    children.Add(child);
                }

                children.Sort(StringComparer.Ordinal);
                foreach (var child in children)
                {
                    pending.Push(child);
                }

                continue;
            }

            using var input = new FileStream(current, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
            writer.Write(input.Length);
            bytes = checked(bytes + input.Length);
            int read;
            while ((read = input.Read(buffer)) != 0)
            {
                wait?.Invoke(token);
                token.ThrowIfCancellationRequested();
                writer.Write(buffer, 0, read);
            }
        }

        stream.FlushFinalBlock();
        return new(path, isDirectory, bytes, Convert.ToHexString(hash.Hash!));
    }

    private static void CheckLink(FileAttributes attributes)
    {
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException(Strings.Dialog_Delete_Unsafe);
        }
    }

    private void Write(IReadOnlyList<DeferredItem> items, bool replace)
    {
        var data = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(items), Purpose, DataProtectionScope.CurrentUser);
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, data);
            File.Move(temporary, file, replace);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
