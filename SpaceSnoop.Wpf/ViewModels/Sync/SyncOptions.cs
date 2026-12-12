using MahApps.Metro.IconPacks;

namespace SpaceSnoop.Wpf.ViewModels.Sync;

public static class SyncOptions
{
    public static IReadOnlyList<SegmentOption> Modes { get; } =
    [
        new(PackIconLucideKind.ArrowRight, Strings.Sync_Options_ModeLeftToRight, Strings.Sync_Node_ActionToRight),
        new(PackIconLucideKind.ArrowLeft, Strings.Sync_Options_ModeRightToLeft, Strings.Sync_Node_ActionToLeft),
        new(PackIconLucideKind.ArrowRightLeft, Strings.Sync_Options_ModeBidirectional, Strings.Sync_Options_ModeBidirectionalTip),
    ];

    internal static string LeftPathName(int mode) => mode switch
    {
        (int)SyncMode.RightToLeft => Strings.Sync_Endpoints_LeftTarget,
        (int)SyncMode.Bidirectional => Strings.Sync_Endpoints_LeftBoxTip,
        _ => Strings.Sync_Endpoints_LeftSource,
    };

    internal static string RightPathName(int mode) => mode switch
    {
        (int)SyncMode.RightToLeft => Strings.Sync_Endpoints_RightSource,
        (int)SyncMode.Bidirectional => Strings.Sync_Endpoints_RightBoxTip,
        _ => Strings.Sync_Endpoints_RightTarget,
    };

    public static IReadOnlyList<SegmentOption> Winners { get; } =
    [
        new(PackIconLucideKind.Clock, Strings.Sync_Options_WinnerNewest, Strings.Sync_Options_WinnerNewestTip),
        new(PackIconLucideKind.ArrowLeftToLine, Strings.Sync_Options_WinnerLeft, Strings.Sync_Options_WinnerLeftTip),
        new(PackIconLucideKind.ArrowRightToLine, Strings.Sync_Options_WinnerRight, Strings.Sync_Options_WinnerRightTip),
    ];
}
