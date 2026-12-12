namespace SpaceSnoop.Wpf.ViewModels.Scan;

public sealed class DuplicateGroupViewModel
{
    private readonly string? _root;
    private readonly Func<IReadOnlyList<SpaceBase>, bool, int> _mark;

    public IReadOnlyList<DuplicateMemberViewModel> Members => field ??= [.. Group.Members.Select(member => new DuplicateMemberViewModel(member, _root, _mark))];

    public string SizeText => field ??= SizeFormatter.Format(Group.Size);

    public string ReclaimText => field ??= SizeFormatter.Format(Group.ReclaimableBytes);

    public string CountText => field ??= $"{Group.Members.Count} {Strings.Format_Perf_File(Group.Members.Count)}";

    public string DetailText => field ??= Strings.Format_Scan_Duplicates_Detail(CountText, SizeText);

    public string OmittedText => field ??= HasOmitted ? Strings.Format_Scan_Duplicates_Omitted(Group.OmittedMembers.ToString("N0")) : string.Empty;

    public bool HasOmitted => Group.OmittedMembers > 0;

    internal DuplicateGroup Group { get; }

    internal DuplicateGroupViewModel(DuplicateGroup group, string? root, Func<IReadOnlyList<SpaceBase>, bool, int> mark)
    {
        Group = group;
        _root = root;
        _mark = mark;
    }
}
