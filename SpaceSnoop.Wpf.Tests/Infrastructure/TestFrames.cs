using KeepShell.Services.Platform;
using System.Windows;

namespace SpaceSnoop.Wpf.Tests;

internal static class TestFrames
{
    private static readonly string Run = Guid.NewGuid().ToString("N");

    public static void Save(FrameworkElement? element, string name)
    {
        if (element is null || !TestContext.Parameters.Get("CaptureFrames", false))
        {
            return;
        }

        var directory = Directory.CreateDirectory(Path.Combine(TestContext.CurrentContext.TestDirectory, "TestResults", "frames", Run));
        var path = Path.Combine(directory.FullName, $"{name}.png");
        ViewCapture.Save(element, path);
        TestContext.AddTestAttachment(path);
        TestContext.Out.WriteLine(path);
    }
}
