using KeepShell.Bootstrap;
using KeepShell.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace SpaceSnoop.Wpf.Diagnostics;

internal sealed partial class DiagnosticLogSource(
    UnhandledExceptionJournal exceptions,
    KeepShellLoggingOptions logging,
    DiagnosticsOptions options) : IDiagnosticsBundleSource
{
    public IEnumerable<DiagnosticsEntry> Collect() => [];

    public DiagnosticsPrivacyFacts CollectPrivacy()
    {
        var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, line) in LogLines())
        {
            var match = ProfileEvent().Match(line);
            if (match.Success)
            {
                aliases.Add(match.Groups["name"].Value);
            }
        }

        return ProfileAliases(aliases);
    }

    internal static DiagnosticsPrivacyFacts ProfileAliases(IEnumerable<string> names)
    {
        var aliases = names.Where(static name => !string.IsNullOrWhiteSpace(name)).ToArray();
        var fragments = aliases.SelectMany(static alias => alias.Split('"', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        return new([.. aliases, .. fragments], [], []);
    }

    public DiagnosticsIncident? CollectIncident()
    {
        var recent = exceptions.Snapshot();
        if (recent.Count > 0)
        {
            var last = recent[^1];
            return new(
                $"Diagnostics session {SpaceSnoopBundleSource.SessionId}: process {Environment.ProcessId}, build {AppInfo.InformationalVersion}",
                $"{last.ExceptionType}: {last.Message}",
                [.. recent.Select(static item => $"{item.TimestampUtc:O} {item.Source} {item.ExceptionType} handled={item.Handled}")]);
        }

        string? launch = null;
        string? previous = null;
        string? failure = null;
        DiagnosticsIncident? result = null;
        foreach (var (date, line) in LogLines())
        {
            var entry = LogHeader().Match(line);
            if (entry.Success)
            {
                switch (entry.Groups["event"].Value)
                {
                    case "2303":
                        launch = $"{date:yyyy-MM-dd} {line}";
                        previous = null;
                        failure = null;
                        break;
                    case "1481" or "1482" when launch is not null:
                        failure = line;
                        break;
                    default:
                        failure = null;
                        break;
                }

                if (failure is null && entry.Groups["event"].Value != "2303")
                {
                    previous = line;
                }
            }
            else if (failure is not null && !string.IsNullOrWhiteSpace(line))
            {
                var cause = line.TrimStart();
                if (cause.StartsWith("---> ", StringComparison.Ordinal))
                {
                    cause = cause[5..];
                }
                else if (char.IsWhiteSpace(line[0]))
                {
                    failure = null;
                    continue;
                }

                result = new(launch!, cause, previous is null ? [failure] : [previous, failure]);
            }
        }

        return result;
    }

    private IEnumerable<(DateOnly Date, string Line)> LogLines()
    {
        var directory = new DirectoryInfo(logging.LogsDirectory);
        if (!directory.Exists)
        {
            yield break;
        }

        var files = directory.GetFiles(logging.FileNamePrefix + "*.log")
            .OrderByDescending(static file => file.LastWriteTimeUtc)
            .ThenBy(static file => file.Name, StringComparer.Ordinal)
            .Take(options.BundleLogFiles)
            .Reverse();
        foreach (var file in files)
        {
            var suffix = file.Name[logging.FileNamePrefix.Length..];
            var date = suffix.Length >= 8 && DateOnly.TryParseExact(suffix[..8], "yyyyMMdd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                ? day
                : DateOnly.FromDateTime(file.LastWriteTime);
            using var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                yield return (date, line);
            }
        }
    }

    [GeneratedRegex(@"^\[\d\d:\d\d:\d\d(?:\.\d+)? \w+\] \[[^\]]*\] \[(?<event>\d*)\] ")]
    private static partial Regex LogHeader();

    [GeneratedRegex("""\[(?:125[0-467])\] [^"]*"(?<name>.*)"(?: \(enabled: .*| -> .*|: .*)?$|\[1906\] Profile skipped by user: (?<name>.+)$""")]
    private static partial Regex ProfileEvent();
}
