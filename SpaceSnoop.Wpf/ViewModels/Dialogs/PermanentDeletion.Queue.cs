namespace SpaceSnoop.Wpf.ViewModels.Dialogs;

internal sealed partial class PermanentDeletion
{
    private sealed class DeletionQueue(PermanentDeletion owner)
    {
        private readonly Queue<Work> _ready = new();
        private volatile bool _finished;

        internal void Run(string root)
        {
            _ready.Enqueue(new(root, true, null));
            Parallel.For(0, FastWorkers, _ => Consume());
        }

        private void Consume()
        {
            try
            {
                while (TryTake(out var item))
                {
                    if (item.IsDirectory)
                    {
                        Visit(new(item.Path, item.Parent));
                    }
                    else
                    {
                        owner.DeleteFile(item.Path);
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

        private bool TryTake(out Work item)
        {
            lock (_ready)
            {
                while (!_finished && _ready.Count == 0)
                {
                    Monitor.Wait(_ready);
                }

                item = _finished ? default : _ready.Dequeue();
                return !_finished;
            }
        }

        private void Visit(Branch branch)
        {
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
                    owner.DeleteFile(entry.Path);
                }
            }

            Complete(branch);
        }

        private bool TryShare(Branch branch, string path, bool isDirectory)
        {
            lock (_ready)
            {
                // Когда работы хватает всем, удаляем файл на месте. Большая папка не заполняет очередь путями файлов.
                if (!isDirectory && _ready.Count >= FastWorkers)
                {
                    return false;
                }

                Interlocked.Increment(ref branch.Pending);
                _ready.Enqueue(new(path, isDirectory, branch));
                Monitor.Pulse(_ready);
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
