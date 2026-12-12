using System.Runtime.CompilerServices;

namespace SpaceSnoop.Wpf.Tests;

internal static class RepositoryPaths
{
    internal static string Root { get; } = FindRoot();

    private static string FindRoot([CallerFilePath] string source = "")
    {
        for (var directory = Directory.GetParent(source); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "SpaceSnoop.sln")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException($"Не найден SpaceSnoop.sln в родительских папках {source}.");
    }
}
