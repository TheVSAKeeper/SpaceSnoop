using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpaceSnoop.Wpf.Bootstrap.Storage;

public sealed class ChatHistoryStore
{
    public const string FileName = "chat-history.json";

    public const int TitleLength = 48;

    public static string UntitledConversation => Strings.Chat_History_NewChat;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters =
        {
            new JsonStringEnumConverter(),
        },
        WriteIndented = true,
    };

    private readonly ILogger<ChatHistoryStore> _logger;

    public string FilePath { get; }

    public ChatHistoryStore(ILogger<ChatHistoryStore> logger, string? filePath = null)
    {
        _logger = logger;
        FilePath = filePath ?? Path.Combine(AppStorage.DataDirectory, FileName);
    }

    public static string MakeTitle(string prompt)
    {
        var line = prompt.AsSpan().Trim();
        var end = line.IndexOfAny('\r', '\n');

        if (end >= 0)
        {
            line = line[..end].Trim();
        }

        if (line.IsEmpty)
        {
            return UntitledConversation;
        }

        if (line.Length <= TitleLength)
        {
            return line.ToString();
        }

        var head = line[..TitleLength];
        var space = head.LastIndexOf(' ');

        if (space > (TitleLength / 2))
        {
            head = head[..space];
        }

        return string.Concat(head.TrimEnd(), "…");
    }

    public static List<ChatConversationRecord> Trim(IEnumerable<ChatConversationRecord> conversations)
    {
        return [.. conversations.Where(conversation => conversation.Messages.Count > 0).Take(AppDefaults.AgentHistoryLimit)];
    }

    public List<ChatConversationRecord> Load()
    {
        if (!File.Exists(FilePath))
        {
            return [];
        }

        try
        {
            var document = ReadDocument();

            return document is null ? [] : Trim(document.Conversations);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            _logger.ChatHistoryReadFailed(exception, FilePath);
            return [];
        }
    }

    private ChatHistoryDocument? ReadDocument()
    {
        using var reader = File.OpenText(FilePath);
        _ = reader.Peek();
        if (reader.CurrentEncoding is not UTF8Encoding)
        {
            return JsonSerializer.Deserialize<ChatHistoryDocument>(reader.ReadToEnd(), Options);
        }

        reader.BaseStream.Position = 0;
        return JsonSerializer.Deserialize<ChatHistoryDocument>(reader.BaseStream, Options);
    }

    public void Save(IEnumerable<ChatConversationRecord> conversations)
    {
        var document = new ChatHistoryDocument
        {
            Conversations = Trim(conversations),
        };

        try
        {
            if (document.Conversations.Count == 0 && !File.Exists(FilePath))
            {
                return;
            }

            AtomicStreamFile.Save(
                FilePath,
                output => JsonSerializer.Serialize(output, document, Options),
                CancellationToken.None,
                _logger.ChatHistoryTemporaryFileCleanupFailed);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.ChatHistoryWriteFailed(exception, FilePath);
        }
    }
}
