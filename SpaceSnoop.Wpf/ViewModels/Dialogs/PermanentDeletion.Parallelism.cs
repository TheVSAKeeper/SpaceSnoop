namespace SpaceSnoop.Wpf.ViewModels.Dialogs;

internal sealed partial class PermanentDeletion
{
    internal bool UseAdaptiveQueue(string path, int directories)
    {
        const int LargeTree = 2048;
        return fast && directories is >= FastWorkers and < LargeTree
            && (detectMedia ?? StorageMedia.DetectIfReady)(path) == StorageKind.Rotational;
    }

    internal sealed class QueueParallelism
    {
        private const int RecoveryFiles = 256;
        internal const int Maximum = 12;
        internal static readonly TimeSpan SlowDelete = TimeSpan.FromMilliseconds(16);

        private int _capacity = FastWorkers;
        private long _recoverAt;

        internal int Limit => _recoverAt == 0 ? _capacity : FastWorkers;

        internal bool TryExpand(int queued)
        {
            if (_capacity == Maximum || queued < FastWorkers)
            {
                return false;
            }

            _capacity = Maximum;
            return true;
        }

        internal void ReportDelay(int files) => _recoverAt = (long)files + RecoveryFiles;

        internal bool TryRecover(int files)
        {
            if (_recoverAt == 0 || files < _recoverAt)
            {
                return false;
            }

            _recoverAt = 0;
            return true;
        }
    }
}
