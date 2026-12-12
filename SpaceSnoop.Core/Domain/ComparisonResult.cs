namespace SpaceSnoop.Core.Domain;

public sealed class ComparisonResult(string leftPath, string rightPath, DirectoryComparison root)
{
    private static readonly ComparisonStatus[] Statuses = Enum.GetValues<ComparisonStatus>();
    private static readonly int StatusSlots = (int)Statuses[^1] + 1;

    public string LeftPath { get; } = leftPath;
    public string RightPath { get; } = rightPath;
    public DirectoryComparison Root { get; } = root;

    public Dictionary<ComparisonStatus, int> GetStatistics()
    {
        var files = new int[StatusSlots];
        CountRecursive(Root, files, null, null);
        return ToStatistics(files);
    }

    public Dictionary<ComparisonStatus, int> GetDirectoryStatistics()
    {
        var directories = new int[StatusSlots];
        CountRecursive(Root, null, directories, null);
        return ToStatistics(directories);
    }

    public void ApplyMode(SyncMode mode, bool mirror = false, SyncWinner winner = SyncWinner.Newest)
    {
        ApplyModeRecursive(Root, mode, mirror, winner, DeleteBlocks.None);
    }

    public IReadOnlyList<string> IncompleteDirectories()
    {
        var paths = new List<string>();
        CollectIncomplete(Root, paths);

        return paths;
    }

    public IReadOnlyList<string> SkippedLinks()
    {
        var paths = new List<string>();
        CollectSkippedLinks(Root, paths);

        return paths;
    }

    public bool HasPendingResolution()
    {
        return HasPendingResolutionRecursive(Root);
    }

    public int ResolveAllConflicts(SyncAction action)
    {
        return ResolveAllConflictsRecursive(Root, action);
    }

    public PlannedActions CountPlannedActions()
    {
        return CountPlannedActions(out _);
    }

    internal static (Dictionary<ComparisonStatus, int> Files, Dictionary<ComparisonStatus, int> Directories) CollectStatistics(
        DirectoryComparison root,
        Action<FileComparison>? visitFile = null)
    {
        var files = new int[StatusSlots];
        var directories = new int[StatusSlots];
        CountRecursive(root, files, directories, visitFile);
        return (ToStatistics(files), ToStatistics(directories));
    }

    internal PlannedActions CountPlannedActions(out bool hasPending)
    {
        var tally = new PlanTally();
        CountPlannedRecursive(Root, tally);
        hasPending = tally.HasPending;

        return new(tally.NewCopies, tally.ModifiedCopies, tally.Deletes, tally.DirCopies, tally.DirDeletes)
        {
            NewCopyBytes = tally.NewCopyBytes,
            ModifiedCopyBytes = tally.ModifiedCopyBytes,
            CopyToLeftBytes = tally.CopyToLeftBytes,
            CopyToRightBytes = tally.CopyToRightBytes,
            OverwriteLeftBytes = tally.OverwriteLeftBytes,
            OverwriteRightBytes = tally.OverwriteRightBytes,
            DeleteFileBytes = tally.DeleteFileBytes,
            DeleteDirBytes = tally.DeleteDirBytes,
        };
    }

    internal bool ApplyModeAndCheckStatusChanges(SyncMode mode, bool mirror, SyncWinner winner)
    {
        return ApplyModeRecursive(Root, mode, mirror, winner, DeleteBlocks.None);
    }

    private static void CountPlannedRecursive(DirectoryComparison dir, PlanTally tally)
    {
        foreach (var file in dir.Files)
        {
            AddFilePlan(file, tally);
        }

        foreach (var sub in dir.SubDirectories)
        {
            AddDirectoryPlan(sub, tally);
        }
    }

    private static void AddFilePlan(FileComparison file, PlanTally tally)
    {
        tally.HasPending |= NeedsResolution(file);
        if (file.Action is SyncAction.CopyToRight or SyncAction.CopyToLeft)
        {
            tally.AddCopy(file);
        }
        else if (file.Action is SyncAction.DeleteLeft or SyncAction.DeleteRight)
        {
            tally.AddDelete(file);
        }
    }

    private static void AddDirectoryPlan(DirectoryComparison dir, PlanTally tally)
    {
        if (dir.Action is SyncAction.DeleteLeft or SyncAction.DeleteRight)
        {
            tally.DirDeletes++;
            AddSubtreeDeleteBytes(dir, dir.Action, tally);
            return;
        }

        if (dir.Action is SyncAction.CopyToRight or SyncAction.CopyToLeft)
        {
            tally.DirCopies++;
        }

        CountPlannedRecursive(dir, tally);
    }

    private static void AddSubtreeDeleteBytes(DirectoryComparison dir, SyncAction action, PlanTally tally)
    {
        foreach (var file in dir.Files)
        {
            tally.AddSubtreeFileBytes(action, file);
        }

        foreach (var sub in dir.SubDirectories)
        {
            AddSubtreeDeleteBytes(sub, action, tally);
        }
    }

    private static bool HasPendingResolutionRecursive(DirectoryComparison dir)
    {
        return dir.Files.Any(NeedsResolution)
            || dir.SubDirectories.Any(HasPendingResolutionRecursive);
    }

    private static bool NeedsResolution(FileComparison file)
    {
        return file.Status != ComparisonStatus.Identical && file.Action == SyncAction.None;
    }

    private static int ResolveAllConflictsRecursive(DirectoryComparison dir, SyncAction action)
    {
        var count = 0;

        foreach (var file in dir.Files)
        {
            if (file.Status != ComparisonStatus.Conflict
                && (file.Status is not (ComparisonStatus.LeftOnly or ComparisonStatus.RightOnly)
                    || file.Action != SyncAction.None))
            {
                continue;
            }

            if (file.TypeConflict != FileTypeConflict.None && action != SyncAction.Skip)
            {
                continue;
            }

            file.Action = action;
            count++;
        }

        count += dir.SubDirectories.Sum(x => ResolveAllConflictsRecursive(x, action));

        return count;
    }

    private static Dictionary<ComparisonStatus, int> ToStatistics(int[] counts)
    {
        return Statuses.ToDictionary(static x => x, x => counts[(int)x]);
    }

    private static void CountRecursive(DirectoryComparison dir, int[]? files, int[]? directories, Action<FileComparison>? visitFile)
    {
        if (files is not null)
        {
            foreach (var file in dir.Files)
            {
                files[(int)file.Status]++;
                visitFile?.Invoke(file);
            }
        }

        foreach (var sub in dir.SubDirectories)
        {
            if (directories is not null)
            {
                directories[(int)sub.Status]++;
            }

            CountRecursive(sub, files, directories, visitFile);
        }
    }

    private static void CollectIncomplete(DirectoryComparison dir, List<string> paths)
    {
        if (dir.IsIncomplete)
        {
            paths.Add(string.IsNullOrEmpty(dir.RelativePath) ? dir.Name : dir.RelativePath);
        }

        foreach (var sub in dir.SubDirectories)
        {
            CollectIncomplete(sub, paths);
        }
    }

    private static void CollectSkippedLinks(DirectoryComparison dir, List<string> paths)
    {
        foreach (var name in dir.SkippedLinks)
        {
            paths.Add(string.IsNullOrEmpty(dir.RelativePath) ? name : Path.Combine(dir.RelativePath, name));
        }

        foreach (var sub in dir.SubDirectories)
        {
            CollectSkippedLinks(sub, paths);
        }
    }

    private static bool ApplyModeRecursive(DirectoryComparison dir, SyncMode mode, bool mirror, SyncWinner winner, DeleteBlocks blocks)
    {
        blocks = blocks.Add(dir);
        dir.DeleteLeftBlocked = blocks.Left;
        dir.DeleteRightBlocked = blocks.Right;
        var statusChanged = false;

        foreach (var file in dir.Files)
        {
            var previous = file.Status;
            ApplyFileMode(file, mode, mirror, winner, blocks);
            statusChanged |= previous != file.Status;
        }

        foreach (var sub in dir.SubDirectories)
        {
            statusChanged |= ApplyDirectoryMode(sub, mode, mirror, winner, blocks);
        }

        return statusChanged;
    }

    private static void ApplyFileMode(FileComparison file, SyncMode mode, bool mirror, SyncWinner winner, DeleteBlocks blocks)
    {
        file.DeleteLeftBlocked = blocks.Left;
        file.DeleteRightBlocked = blocks.Right;

        if (file.TypeConflict != FileTypeConflict.None)
        {
            file.Status = ComparisonStatus.Conflict;
            file.Action = SyncAction.None;
            return;
        }

        if (file.Status == ComparisonStatus.Conflict)
        {
            file.Status = ComparisonStatus.Modified;
        }

        var action = mode switch
        {
            SyncMode.LeftToRight => ApplyLeftToRight(file, mirror),
            SyncMode.RightToLeft => ApplyRightToLeft(file, mirror),
            SyncMode.Bidirectional => ApplyBidirectional(file, mirror, winner),
            _ => SyncAction.Skip,
        };

        file.Action = blocks.Allows(action) ? action : SyncAction.Skip;
    }

    private static bool ApplyDirectoryMode(DirectoryComparison dir, SyncMode mode, bool mirror, SyncWinner winner, DeleteBlocks blocks)
    {
        blocks = blocks.Add(dir);

        var action = ApplyDirMode(dir, mode, mirror, winner);
        dir.Action = blocks.Allows(action) ? action : SyncAction.Skip;
        return ApplyModeRecursive(dir, mode, mirror, winner, blocks);
    }

    private static SyncAction ApplyDirMode(DirectoryComparison dir, SyncMode mode, bool mirror, SyncWinner winner)
    {
        return dir.Status switch
        {
            ComparisonStatus.LeftOnly => LeftOnlyDirAction(mode, mirror, winner),
            ComparisonStatus.RightOnly => RightOnlyDirAction(mode, mirror, winner),
            _ => SyncAction.None,
        };
    }

    private static SyncAction LeftOnlyDirAction(SyncMode mode, bool mirror, SyncWinner winner)
    {
        return mode switch
        {
            SyncMode.RightToLeft => mirror ? SyncAction.DeleteLeft : SyncAction.Skip,
            SyncMode.Bidirectional => mirror && winner == SyncWinner.Right ? SyncAction.DeleteLeft : SyncAction.CopyToRight,
            _ => SyncAction.CopyToRight,
        };
    }

    private static SyncAction RightOnlyDirAction(SyncMode mode, bool mirror, SyncWinner winner)
    {
        return mode switch
        {
            SyncMode.LeftToRight => mirror ? SyncAction.DeleteRight : SyncAction.Skip,
            SyncMode.Bidirectional => mirror && winner == SyncWinner.Left ? SyncAction.DeleteRight : SyncAction.CopyToLeft,
            _ => SyncAction.CopyToLeft,
        };
    }

    private static SyncAction ApplyLeftToRight(FileComparison file, bool mirror)
    {
        return file.Status switch
        {
            ComparisonStatus.LeftOnly => SyncAction.CopyToRight,
            ComparisonStatus.Modified => SyncAction.CopyToRight,
            ComparisonStatus.RightOnly when mirror => SyncAction.DeleteRight,
            _ => SyncAction.Skip,
        };
    }

    private static SyncAction ApplyRightToLeft(FileComparison file, bool mirror)
    {
        return file.Status switch
        {
            ComparisonStatus.RightOnly => SyncAction.CopyToLeft,
            ComparisonStatus.Modified => SyncAction.CopyToLeft,
            ComparisonStatus.LeftOnly when mirror => SyncAction.DeleteLeft,
            _ => SyncAction.Skip,
        };
    }

    private static SyncAction ApplyBidirectional(FileComparison file, bool mirror, SyncWinner winner)
    {
        switch (file.Status)
        {
            case ComparisonStatus.Modified:
                return winner switch
                {
                    SyncWinner.Left => SyncAction.CopyToRight,
                    SyncWinner.Right => SyncAction.CopyToLeft,
                    _ => ResolveModifiedByNewest(file),
                };

            case ComparisonStatus.LeftOnly:
                return mirror && winner == SyncWinner.Right ? SyncAction.DeleteLeft : SyncAction.CopyToRight;

            case ComparisonStatus.RightOnly:
                return mirror && winner == SyncWinner.Left ? SyncAction.DeleteRight : SyncAction.CopyToLeft;

            default:
                return SyncAction.Skip;
        }
    }

    private static SyncAction ResolveModifiedByNewest(FileComparison file)
    {
        if (file.LeftModified > file.RightModified)
        {
            return SyncAction.CopyToRight;
        }

        if (file.RightModified > file.LeftModified)
        {
            return SyncAction.CopyToLeft;
        }

        file.Status = ComparisonStatus.Conflict;
        return SyncAction.None;
    }

    private readonly record struct DeleteBlocks(bool Left, bool Right)
    {
        public static DeleteBlocks None { get; } = new(false, false);

        public DeleteBlocks Add(DirectoryComparison dir)
        {
            return new(Left || dir.RightIncomplete, Right || dir.LeftIncomplete);
        }

        public bool Allows(SyncAction action)
        {
            return action switch
            {
                SyncAction.DeleteLeft => !Left,
                SyncAction.DeleteRight => !Right,
                _ => true,
            };
        }
    }

    private sealed class PlanTally
    {
        public bool HasPending { get; set; }
        public int NewCopies { get; private set; }
        public int ModifiedCopies { get; private set; }
        public int Deletes { get; private set; }
        public int DirCopies { get; set; }
        public int DirDeletes { get; set; }
        public long NewCopyBytes { get; private set; }
        public long ModifiedCopyBytes { get; private set; }
        public long CopyToLeftBytes { get; private set; }
        public long CopyToRightBytes { get; private set; }
        public long OverwriteLeftBytes { get; private set; }
        public long OverwriteRightBytes { get; private set; }
        public long DeleteFileBytes { get; private set; }
        public long DeleteDirBytes { get; private set; }

        public void AddCopy(FileComparison file)
        {
            var isNew = file.Status is ComparisonStatus.LeftOnly or ComparisonStatus.RightOnly;
            var toRight = file.Action == SyncAction.CopyToRight;
            var source = toRight ? file.LeftSize ?? 0 : file.RightSize ?? 0;

            if (isNew)
            {
                NewCopies++;
                NewCopyBytes += source;
            }
            else
            {
                ModifiedCopies++;
                ModifiedCopyBytes += source;
            }

            if (toRight)
            {
                CopyToRightBytes += source;
                OverwriteRightBytes += isNew ? 0 : file.RightSize ?? 0;
            }
            else
            {
                CopyToLeftBytes += source;
                OverwriteLeftBytes += isNew ? 0 : file.LeftSize ?? 0;
            }
        }

        public void AddDelete(FileComparison file)
        {
            Deletes++;
            DeleteFileBytes += SideBytes(file.Action, file);
        }

        public void AddSubtreeFileBytes(SyncAction action, FileComparison file)
        {
            HasPending |= NeedsResolution(file);
            DeleteDirBytes += SideBytes(action, file);
        }

        private static long SideBytes(SyncAction action, FileComparison file)
        {
            return action == SyncAction.DeleteLeft ? file.LeftSize ?? 0 : file.RightSize ?? 0;
        }
    }
}

public sealed record PlannedActions(int NewCopies, int ModifiedCopies, int Deletes, int DirCopies, int DirDeletes)
{
    public static PlannedActions Empty { get; } = new(0, 0, 0, 0, 0);

    public long NewCopyBytes { get; init; }

    public long ModifiedCopyBytes { get; init; }

    public long CopyToLeftBytes { get; init; }

    public long CopyToRightBytes { get; init; }

    public long OverwriteLeftBytes { get; init; }

    public long OverwriteRightBytes { get; init; }

    public long DeleteFileBytes { get; init; }

    public long DeleteDirBytes { get; init; }

    public int Copies => NewCopies + ModifiedCopies;

    public int Total => Copies + Deletes + DirCopies + DirDeletes;

    public long CopyBytes => CopyToLeftBytes + CopyToRightBytes;

    public long DeleteBytes => DeleteFileBytes + DeleteDirBytes;

    public long RequiredLeftBytes => CopyToLeftBytes - OverwriteLeftBytes;

    public long RequiredRightBytes => CopyToRightBytes - OverwriteRightBytes;
}
