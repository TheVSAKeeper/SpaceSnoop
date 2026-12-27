using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace SpaceSnoop.Wpf.Bootstrap.Platform;

internal static class PowerControl
{
    internal static void Apply(CompletionAction action)
    {
        if (action == CompletionAction.CloseApplication)
        {
            Application.Current?.MainWindow?.Close();
            return;
        }

        if (action is not (CompletionAction.Sleep or CompletionAction.ShutDown))
        {
            return;
        }

        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.AdjustPrivileges | TokenAccessLevels.Query);
        if (!LookupPrivilegeValue(null, "SeShutdownPrivilege", out var privilege))
        {
            throw new Win32Exception();
        }

        var requested = new TokenPrivileges { Count = 1, Privilege = privilege, Attributes = 2 };
        var size = Marshal.SizeOf<TokenPrivileges>();
        if (!AdjustTokenPrivileges(identity.AccessToken, false, ref requested, size, out var previous, out _)
            || Marshal.GetLastPInvokeError() != 0)
        {
            throw new Win32Exception();
        }

        try
        {
            var accepted = action == CompletionAction.Sleep
                ? SetSuspendState(0, 0, 0) != 0
                : ExitWindowsEx(0x00000008, 0x80000000);
            if (!accepted)
            {
                throw new Win32Exception();
            }
        }
        finally
        {
            AdjustTokenPrivileges(identity.AccessToken, false, ref previous, size, out _, out _);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct TokenPrivileges
    {
        internal uint Count;
        internal long Privilege;
        internal uint Attributes;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LookupPrivilegeValue(string? system, string name, out long privilege);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(SafeAccessTokenHandle token, bool disableAll,
        ref TokenPrivileges requested, int bufferSize, out TokenPrivileges previous, out int returned);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern byte SetSuspendState(byte hibernate, byte force, byte disableWakeEvents);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ExitWindowsEx(uint flags, uint reason);
}
