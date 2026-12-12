using Serilog;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace SpaceSnoop.Wpf.Bootstrap.Storage;

public enum SyncLogOrigin
{
    None = 0,
    Scheduled = 1,
    Overview = 2,
    Manual = 3,
    Mcp = 4,
}

public static class SyncLog
{
    private const int SchemaVersion = 1;
    private const string FileGlob = "sync-log*.jsonl";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string FilePath => Path.Combine(AppStorage.DataDirectory, AppInfo.SyncLogFileName);

    internal static IEnumerable<string> EnumerateFiles(string directory)
    {
        return Directory.EnumerateFiles(directory, LegacySyncLog.FileGlob)
            .Concat(Directory.EnumerateFiles(directory, FileGlob));
    }

    internal static void AppendSafe(SyncLogOrigin origin, string? name, SyncReport report, SyncVerifyState verify, ILogger logger)
    {
        try
        {
            Append(FilePath, origin, name, report, verify, DateTimeOffset.Now);
        }
        catch (Exception exception)
        {
            logger.SyncLogWriteFailed(exception);
        }
    }

    internal static void Append(
        string filePath,
        SyncLogOrigin origin,
        string? name,
        SyncReport report,
        SyncVerifyState verify,
        DateTimeOffset timestamp)
    {
        var run = new SyncLogRun(
            timestamp,
            origin,
            name,
            report.SuccessCount,
            report.Errors.Count,
            report.Mismatches.Count,
            verify,
            report.Cancelled);

        var entry = new
        {
            Version = SchemaVersion,
            Run = run,
            report.CopiedCount,
            report.DeletedCount,
            report.CopiedBytes,
            report.DeletedBytes,
            report.Applied,
            report.Errors,
            report.Mismatches,
        };

        using var logger = new LoggerConfiguration()
            .WriteTo.File(
                filePath,
                outputTemplate: "{Message:l}{NewLine}",
                fileSizeLimitBytes: AppDefaults.SyncLogFileSizeLimitBytes,
                rollOnFileSizeLimit: true,
                retainedFileCountLimit: AppDefaults.SyncLogRetainedFileCount,
                shared: true)
            .CreateLogger();

        logger.Information("{Entry}", JsonSerializer.Serialize(entry, JsonOptions));
    }

    internal static IReadOnlyList<SyncLogRun> ReadTail(string directory, SyncLogOrigin origin, int count, ILogger? logger = null)
    {
        var files = EnumerateFiles(directory)
            .OrderByDescending(static file => Path.GetExtension(file).Equals(".jsonl", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(Path.GetFileName, StringComparer.Ordinal);

        var tail = new List<SyncLogRun>(count);

        foreach (var file in files)
        {
            if (tail.Count == count)
            {
                break;
            }

            try
            {
                tail.AddRange(ReadNewest(file, origin, count - tail.Count));
            }
            catch (IOException exception)
            {
                logger?.SyncLogFileUnreadable(exception, file);
            }
        }

        return tail;
    }

    private static IEnumerable<SyncLogRun> ReadNewest(string path, SyncLogOrigin origin, int count)
    {
        var legacy = Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase);
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        _ = reader.Peek();
        var utf8 = reader.CurrentEncoding.CodePage == Encoding.UTF8.CodePage;
        var lines = utf8 ? ReadUtf8Backwards(stream, reader) : ReadForward(reader);
        var runs = lines.Select(line => legacy ? LegacySyncLog.Parse(line) : Parse(line))
            .OfType<SyncLogRun>()
            .Where(run => run.Origin == origin);

        foreach (var run in utf8 ? runs.Take(count) : runs.TakeLast(count).Reverse())
        {
            yield return run;
        }
    }

    private static IEnumerable<string> ReadForward(StreamReader reader)
    {
        while (reader.ReadLine() is { } line)
        {
            yield return line;
        }
    }

    private static IEnumerable<string> ReadUtf8Backwards(FileStream stream, StreamReader reader)
    {
        var buffer = new byte[16 * 1024];
        var position = stream.Length;
        var end = position;
        var blockEnd = position;

        while (position > 0)
        {
            blockEnd = position;
            var length = (int)Math.Min(position, buffer.Length);
            position -= length;
            stream.Position = position;
            stream.ReadExactly(buffer, 0, length);

            for (var index = length - 1; index >= 0; index--)
            {
                if (buffer[index] is not ((byte)'\n' or (byte)'\r'))
                {
                    continue;
                }

                var start = position + index + 1;
                if (end > start)
                {
                    yield return ReadLine(start, end);
                }

                end = start - 1;
            }
        }

        if (end > 0)
        {
            yield return ReadLine(0, end).TrimStart('\uFEFF');
        }

        string ReadLine(long start, long stop)
        {
            if (stop <= blockEnd)
            {
                return Encoding.UTF8.GetString(buffer, (int)(start - position), (int)(stop - start));
            }

            reader.DiscardBufferedData();
            stream.Position = start;
            return reader.ReadLine() ?? string.Empty;
        }
    }

    private static SyncLogRun? Parse(string line)
    {
        try
        {
            return JsonSerializer.Deserialize<JournalEntry>(line, JsonOptions) is { Version: SchemaVersion } entry
                ? entry.Run
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record JournalEntry(int Version, SyncLogRun Run);
}

internal sealed record SyncLogRun(
    DateTimeOffset Timestamp,
    SyncLogOrigin Origin,
    string? Name,
    int SuccessCount,
    int ErrorCount,
    int MismatchCount,
    SyncVerifyState Verify,
    bool Cancelled)
{
    [JsonIgnore]
    public bool HasErrors => ErrorCount > 0 || MismatchCount > 0 || Verify == SyncVerifyState.Interrupted || Cancelled;
}
