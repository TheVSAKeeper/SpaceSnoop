using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Text;

namespace SpaceSnoop.Wpf.ViewModels.Chat;

public sealed partial class ChatMessageViewModel : ObservableObject
{
    private StringBuilder? _pending;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasText), nameof(LooksTruncated))]
    private string _text;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(ShowStatus), nameof(CanRetry), nameof(LooksTruncated))]
    private bool _isStreaming;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRetry), nameof(LooksTruncated))]
    private bool _isError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRetry), nameof(LooksTruncated))]
    private bool _isCancelled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRetry))]
    private bool _isLast;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTranscript))]
    private string? _transcriptPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUsage), nameof(UsageText))]
    private double? _costUsd;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUsage), nameof(UsageText))]
    private long? _tokens;

    public ChatRole Role { get; }

    public bool IsUser => Role == ChatRole.User;

    public string AuthorName => IsUser ? Strings.Chat_Message_UserName : AgentPersona.Name;

    public bool HasText => Text.Length > 0;

    public bool ShowStatus => IsStreaming;

    public bool CanRetry => !IsUser && IsLast && !IsStreaming;

    public bool CanRewind => IsUser;

    public bool LooksTruncated => !IsUser && !IsStreaming && !IsError && !IsCancelled && ChatAnswer.LooksTruncated(Text);

    public bool HasTranscript => TranscriptPath is { Length: > 0 };

    public string StatusText => ToolCalls.Count > 0 ? AgentPersona.WorkingOn(ToolCalls[^1].Text) : AgentPersona.Thinking;

    public bool HasUsage => CostUsd > 0 || Tokens > 0;

    public string UsageText => CostUsd > 0
        ? Strings.Format_Chat_Message_CostUsd($"{CostUsd:0.0000}")
        : Strings.Format_Chat_Message_TokensCount($"{Tokens:N0}");

    public ObservableCollection<ChatToolCall> ToolCalls { get; } = [];

    public ObservableCollection<ChatToolBadge> ToolBadges { get; } = [];

    public ChatMessageViewModel(ChatRole role, string text = "")
    {
        Role = role;
        _text = text;

        ToolCalls.CollectionChanged += OnToolCallsChanged;
    }

    public static ChatMessageViewModel Restore(ChatMessageRecord record)
    {
        var message = new ChatMessageViewModel(record.Role, record.Text)
        {
            IsError = record.IsError,
            IsCancelled = record.IsCancelled,
            CostUsd = record.CostUsd,
            Tokens = record.Tokens,
            TranscriptPath = record.TranscriptPath,
        };

        for (var index = 0; index < record.Tools.Count; index++)
        {
            message.ToolCalls.Add(ChatToolCall.From(record.Tools[index], record.ToolArguments.ElementAtOrDefault(index)));
        }

        return message;
    }

    public ChatMessageRecord ToRecord()
    {
        return new()
        {
            Role = Role,
            Text = Text,
            IsError = IsError,
            IsCancelled = IsCancelled,
            CostUsd = CostUsd,
            Tokens = Tokens,
            TranscriptPath = TranscriptPath,
            Tools = [.. ToolCalls.Select(call => call.Name)],
            ToolArguments = [.. ToolCalls.Select(call => call.Arguments)],
        };
    }

    public void DropPreamble()
    {
        _pending = null;
        Text = string.Empty;
    }

    public void Append(string text)
    {
        var pending = _pending;
        _pending = null;
        Text = string.Concat(Text, pending?.ToString(), text);
    }

    internal void AppendChunk(string text)
    {
        if (!HasText)
        {
            Text = text;
            return;
        }

        (_pending ??= new()).Append(text);
    }

    internal void FlushChunks()
    {
        if (_pending is not null)
        {
            Append(string.Empty);
        }
    }

    private void OnToolCallsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var call in e.NewItems?.OfType<ChatToolCall>() ?? [])
        {
            Fold(call);
        }

        OnPropertyChanged(nameof(StatusText));
    }

    private void Fold(ChatToolCall call)
    {
        if (ToolBadges.Count > 0 && ToolBadges[^1].Name == call.Name)
        {
            ToolBadges[^1].Add(call);

            return;
        }

        ToolBadges.Add(new(call));
    }
}
