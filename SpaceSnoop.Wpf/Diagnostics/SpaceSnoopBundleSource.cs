using KeepShell.Diagnostics;
using System.Diagnostics;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tomlyn;
using Tomlyn.Model;

namespace SpaceSnoop.Wpf.Diagnostics;

public sealed class SpaceSnoopBundleSource(ISettingsStore settings, PerformanceOperations operations, string settingsPath) : IDiagnosticsBundleSource
{
    public const string SettingsEntry = "settings.toml";

    public const string SettingsFailureEntry = "settings-unavailable.txt";

    public const string OperationsEntry = "operations.json";

    public const string SessionEntry = "session.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters =
        {
            new JsonStringEnumConverter(),
        },
    };

    public static string SessionId { get; } = Guid.NewGuid().ToString("N");

    public DiagnosticsPrivacyFacts CollectPrivacy()
    {
        var live = settings.GetStringValue(SettingsKeys.ScheduleProfiles);
        var entry = ReadSettings();
        var disk = entry.Name == SettingsEntry && TomlSerializer.Deserialize<TomlTable>(entry.Text) is { } table
            ? TomlSettingsFile.GetString(table, SettingsKeys.ScheduleProfiles)
            : null;

        var profiles = new[] { live, disk }
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.Ordinal)
            .SelectMany(static value => JsonSerializer.Deserialize<List<SyncProfile>>(value!) ?? []);
        return DiagnosticLogSource.ProfileAliases(profiles.OfType<SyncProfile>().Select(static profile => profile.Name));
    }

    public IEnumerable<DiagnosticsEntry> Collect()
    {
        settings.Flush();
        yield return ReadSettings();

        using var process = Process.GetCurrentProcess();
        yield return new(
            SessionEntry,
            JsonSerializer.Serialize(
                new
                {
                    SessionId,
                    Environment.ProcessId,
                    ProcessStartedAtUtc = process.StartTime.ToUniversalTime(),
                    CapturedAtUtc = DateTime.UtcNow,
                    BuildVersion = AppInfo.InformationalVersion,
                },
                Json));

        yield return new(
            OperationsEntry,
            JsonSerializer.Serialize(
                new
                {
                    Operation = operations.Current,
                    LastRun = operations.Last,
                    operations.LastCleanup,
                },
                Json));
    }

    private static string Note(string reason)
    {
        return string.Join(
            Environment.NewLine,
            Strings.Diag_Bundle_NoteHeader,
            reason,
            Strings.Diag_Bundle_NoteFooter);
    }

    private DiagnosticsEntry ReadSettings()
    {
        try
        {
            using var stream = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);

            var text = reader.ReadToEnd();

            return text.Length > 0
                ? new(SettingsEntry, text)
                : new(SettingsFailureEntry, Note(Strings.Diag_Bundle_EmptyFile)) { Status = DiagnosticsSourceStatus.Missing };
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(SettingsFailureEntry, Note(Strings.Diag_Bundle_MissingFile)) { Status = DiagnosticsSourceStatus.Missing };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(SettingsFailureEntry, Note(Strings.Diag_Bundle_LockedFile)) { Status = DiagnosticsSourceStatus.ReadError };
        }
    }
}
