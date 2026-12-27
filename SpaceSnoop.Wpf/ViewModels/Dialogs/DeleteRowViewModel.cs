namespace SpaceSnoop.Wpf.ViewModels.Dialogs;

public sealed partial class DeleteRowViewModel : ObservableObject
{
    private const int ErrorSummaryLimit = 100;

    [ObservableProperty]
    private DeleteRowState _state;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToolTipText))]
    [NotifyPropertyChangedFor(nameof(ErrorSummary))]
    private string? _error;

    public SpaceBase Space { get; }

    public string Path { get; }

    public string Name { get; }

    public string ParentPath => field ??= System.IO.Path.GetDirectoryName(Path) ?? string.Empty;

    public long SizeBytes { get; }

    internal long? RecheckedSize { get; }

    public string SizeText { get; }

    public bool IsDirectory => Space is DirectorySpace;

    public bool IsPermanent { get; }

    public bool IsWithoutRecycleBin { get; }

    public string ModeBadgeText => IsPermanent ? Strings.Dialog_Delete_BadgePerm : Strings.Dialog_Delete_BadgeBin;

    public string ModeToolTip => IsPermanent
        ? Strings.Dialog_Delete_TooltipPerm
        : Strings.Dialog_Delete_TooltipBin;

    public string? ErrorSummary => Shorten(Error);

    public string ToolTipText => Error?.Trim() is { Length: > 0 } reason
        ? $"{Path}{Environment.NewLine}{reason}"
        : Path;

    public DeleteRowViewModel(SpaceBase space, bool isPermanent = false, bool isWithoutRecycleBin = false)
    {
        Space = space;
        Path = space.AbsolutePath;
        Name = space.Name;
        SizeBytes = space.TotalSize;
        SizeText = SizeFormatter.Format(SizeBytes);
        IsWithoutRecycleBin = isWithoutRecycleBin;
        IsPermanent = isPermanent || isWithoutRecycleBin;
    }

    internal DeleteRowViewModel(SpaceBase space, bool isPermanent, Func<string, bool> supportsRecycleBin, long? measuredSize = null)
        : this(space, isPermanent)
    {
        if (measuredSize.HasValue)
        {
            RecheckedSize = measuredSize;
            SizeBytes = measuredSize.Value;
            SizeText = SizeFormatter.Format(SizeBytes);
        }

        IsWithoutRecycleBin = !supportsRecycleBin(Path);
        IsPermanent = isPermanent || IsWithoutRecycleBin;
    }

    private static string? Shorten(string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            return null;
        }

        var line = error.AsSpan();
        var breakAt = line.IndexOfAny('\r', '\n');

        if (breakAt >= 0)
        {
            line = line[..breakAt];
        }

        line = line.Trim();

        return line.Length > ErrorSummaryLimit
            ? string.Concat(line[..(ErrorSummaryLimit - 1)].TrimEnd(), "…")
            : line.ToString();
    }
}
