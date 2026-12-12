namespace SpaceSnoop.Wpf.ViewModels.Sync;

public readonly record struct ProfilePathPair(string Left, string Right, int Mode)
{
    public bool HasFolders => !string.IsNullOrWhiteSpace(Left) && !string.IsNullOrWhiteSpace(Right);

    public string Arrow => Mode switch
    {
        1 => "←",
        2 => "↔",
        _ => "→",
    };

    public string Direction => Mode switch
    {
        1 => Strings.Sync_Setup_DirRightToLeft,
        2 => Strings.Sync_Setup_DirBidirectional,
        _ => Strings.Sync_Setup_DirLeftToRight,
    };
}
