using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpaceSnoop.Wpf.Bootstrap.Storage;

public sealed class ChatHistoryStore : IDisposable
{
    public const string FileName = "chat-history.json";

    public const int TitleLength = 48;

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
    private readonly ConcurrentExclusiveSchedulerPair _queue = new(TaskScheduler.Default);
    private readonly TaskFactory _work;
    private Task _pending = Task.CompletedTask;

    public static string UntitledConversation => Strings.Chat_History_NewChat;

    public string FilePath { get; }

    public ChatHistoryStore(ILogger<ChatHistoryStore> logger, string? filePath = null)
    {
        _logger = logger;
        FilePath = filePath ?? Path.Combine(AppStorage.DataDirectory, FileName);
        _work = new(
            CancellationToken.None,
            TaskCreationOptions.DenyChildAttach | TaskCreationOptions.HideScheduler,
            TaskContinuationOptions.None,
            _queue.ExclusiveScheduler);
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

    public void Save(IEnumerable<ChatConversationRecord> conversations)
    {
        SaveAsync(conversations).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        _queue.Complete();
        _queue.Completion.GetAwaiter().GetResult();
    }

    internal Task<List<ChatConversationRecord>> LoadAsync()
    {
        var read = _work.StartNew(Load, CancellationToken.None);
        _pending = read;
        return read;
    }

    internal Task SaveAsync(IEnumerable<ChatConversationRecord> conversations)
    {
        var snapshot = Trim(conversations);
        var write = _work.StartNew(() => Write(snapshot), CancellationToken.None);
        _pending = write;
        return write;
    }

    internal async Task WaitForPendingAsync()
    {
        Task operation;
        do
        {
            operation = _pending;
            await operation;
        } while (!ReferenceEquals(operation, _pending));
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

    private void Write(List<ChatConversationRecord> conversations)
    {
        var document = new ChatHistoryDocument
        {
            Conversations = conversations,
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
