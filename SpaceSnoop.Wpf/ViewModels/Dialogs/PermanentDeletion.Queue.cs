namespace SpaceSnoop.Wpf.ViewModels.Dialogs;

using System.Diagnostics;
using System.IO;

internal sealed partial class PermanentDeletion
{
    private sealed class DeletionQueue(PermanentDeletion owner, bool adaptive, int filelessDirectories)
    {
        private readonly Queue<Work> _ready = new();
        private readonly QueueParallelism? _parallelism = adaptive ? new() : null;
        private int _busy;
        private volatile int _discoveredDirectories;
        private volatile bool _finished;

        private int Limit => _parallelism?.Limit ?? owner.Workers;

        internal void Run(string root)
        {
            _ready.Enqueue(new(root, true, null));
            var workers = _parallelism is null ? owner.Workers : QueueParallelism.Maximum;
            Parallel.For(0, workers, _ => Consume());
        }

        private void Consume()
        {
            try
            {
                var hasPrevious = false;
                while (TryTake(hasPrevious, out var item))
                {
                    hasPrevious = true;
                    if (item.IsDirectory)
                    {
                        Visit(item);
                    }
                    else
                    {
                        DeleteFile(item.Path);
                        Complete(item.Parent);
                    }
                }
            }
            catch
            {
                Finish();
                throw;
            }
        }

        private bool TryTake(bool hasPrevious, out Work item)
        {
            lock (_ready)
            {
                if (hasPrevious)
                {
                    _busy--;
                }

                if (_parallelism?.TryRecover(owner.Files) == true)
                {
                    Monitor.PulseAll(_ready);
                }

                while (!_finished && (_ready.Count == 0 || _busy >= Limit))
                {
                    Monitor.Wait(_ready);
                }

                if (_finished)
                {
                    item = default;
                    return false;
                }

                _busy++;
                item = _ready.Dequeue();
                return true;
            }
        }

        private void DeleteFile(string path)
        {
            if (_parallelism is null)
            {
                owner.DeleteFile(path);
                return;
            }

            owner.CheckStop();
            var start = Stopwatch.GetTimestamp();
            owner.RemoveFile(path);
            if (Stopwatch.GetElapsedTime(start) >= QueueParallelism.SlowDelete)
            {
                lock (_ready)
                {
                    _parallelism.ReportDelay(owner.Files);
                }
            }
        }

        private bool TryRemoveLeaf(Work item)
        {
            // Когда все ожидаемые каталоги найдены, оставшиеся соседи, вероятно, пусты.
            // Проверку выполняет сама файловая система при нерекурсивном удалении.
            if (filelessDirectories == 0 || _discoveredDirectories != filelessDirectories
                || item.Parent is not { } parent || Volatile.Read(ref parent.Pending) <= 1)
            {
                return false;
            }

            const int DirectoryNotEmpty = unchecked((int)0x80070091);
            try
            {
                owner.DeleteDirectory(item.Path);
                return true;
            }
            catch (IOException exception) when (exception.HResult == DirectoryNotEmpty)
            {
                return false;
            }
        }

        private void Visit(Work item)
        {
            if (TryRemoveLeaf(item))
            {
                Complete(item.Parent);
                return;
            }

            var branch = new Branch(item.Path, item.Parent);
            owner.CheckStop();
            foreach (var entry in Entries(branch.Path))
            {
                if (_finished)
                {
                    return;
                }

                if (entry.IsDirectory)
                {
                    owner.CheckStop();
                }

                if (!TryShare(branch, entry.Path, entry.IsDirectory))
                {
                    DeleteFile(entry.Path);
                }
            }

            Complete(branch);
        }

        private bool TryShare(Branch branch, string path, bool isDirectory)
        {
            lock (_ready)
            {
                // Когда работы хватает всем, удаляем файл на месте. Большая папка не заполняет очередь путями файлов.
                if (!isDirectory && _ready.Count >= Limit)
                {
                    return false;
                }

                if (isDirectory && filelessDirectories > 0)
                {
                    _discoveredDirectories++;
                }

                Interlocked.Increment(ref branch.Pending);
                _ready.Enqueue(new(path, isDirectory, branch));
                if (isDirectory && _parallelism?.TryExpand(_ready.Count) == true)
                {
                    Monitor.PulseAll(_ready);
                }
                else
                {
                    Monitor.Pulse(_ready);
                }

                return true;
            }
        }

        private void Complete(Branch? branch)
        {
            while (!_finished && branch is not null)
            {
                if (Interlocked.Decrement(ref branch.Pending) != 0)
                {
                    return;
                }

                owner.DeleteDirectory(branch.Path);
                branch = branch.Parent;
            }

            Finish();
        }

        private void Finish()
        {
            lock (_ready)
            {
                _finished = true;
                Monitor.PulseAll(_ready);
            }
        }

        private readonly record struct Work(string Path, bool IsDirectory, Branch? Parent);

        private sealed class Branch(string path, Branch? parent)
        {
            internal string Path { get; } = path;
            internal Branch? Parent { get; } = parent;

            // Сам обход держит одну ссылку до закрытия перечислителя, даже если все выданные файлы уже удалены.
            internal int Pending = 1;
        }
    }
}
