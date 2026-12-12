using Microsoft.Extensions.Logging.Abstractions;
using SpaceSnoop.Wpf.Bootstrap;
using SpaceSnoop.Wpf.Bootstrap.Storage;
using SpaceSnoop.Wpf.ViewModels.Chat;
using System.Text;
using System.Text.Json;

namespace SpaceSnoop.Wpf.Tests;

[TestFixture]
public class ChatHistoryTests
{
    private string _path = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _path = Path.Combine(Path.GetTempPath(), $"spacesnoop-chat-{Guid.NewGuid():n}.json");
    }

    [TearDown]
    public void TearDown()
    {
        File.Delete(_path);
    }

    [Test]
    public void Битая_история_не_роняет_чат()
    {
        File.WriteAllText(_path, "{ не json");

        using var store = new ChatHistoryStore(NullLogger<ChatHistoryStore>.Instance, _path);

        Assert.That(store.Load(), Is.Empty);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Выход_или_перенос_данных_дожидается_последней_поставленной_в_очередь_версии(bool migrate)
    {
        var root = Directory.CreateTempSubdirectory("spacesnoop-history-");
        var source = root.CreateSubdirectory("source").FullName;
        var target = migrate ? root.CreateSubdirectory("moved").FullName : source;
        try
        {
            Task previous;
            Task last;
            using (var store = new ChatHistoryStore(NullLogger<ChatHistoryStore>.Instance, Path.Combine(source, ChatHistoryStore.FileName)))
            {
                previous = store.SaveAsync([Conversation("previous", new('я', 100_000))]);
                last = store.SaveAsync([Conversation("last", "Последняя версия")]);
                if (migrate)
                {
                    await store.WaitForPendingAsync();
                    using (Assert.EnterMultipleScope())
                    {
                        Assert.That(last.IsCompletedSuccessfully, Is.True);
                        Assert.That(AppStorage.Migrate(source, target), Is.Zero);
                        Assert.That(File.Exists(store.FilePath), Is.False);
                    }
                }
            }

            using (Assert.EnterMultipleScope())
            {
                Assert.That(previous.IsCompletedSuccessfully, Is.True);
                Assert.That(last.IsCompletedSuccessfully, Is.True);
            }

            using var next = new ChatHistoryStore(NullLogger<ChatHistoryStore>.Instance, Path.Combine(target, ChatHistoryStore.FileName));
            using (Assert.EnterMultipleScope())
            {
                Assert.That((await next.LoadAsync()).Single().Id, Is.EqualTo("last"));
                Assert.That(Directory.EnumerateFiles(root.FullName, "*.tmp", SearchOption.AllDirectories), Is.Empty);
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Test]
    public void Длинный_вопрос_обрезается_по_границе_слова()
    {
        const string Prompt = "Посмотри, что занимает место в каталоге сборок, и скажи, что оттуда можно снести";

        var title = ChatHistoryStore.MakeTitle(Prompt);
        var head = title.TrimEnd('…');

        using (Assert.EnterMultipleScope())
        {
            Assert.That(title, Has.Length.LessThanOrEqualTo(ChatHistoryStore.TitleLength + 1));
            Assert.That(title, Does.EndWith("…"));
            Assert.That(head, Is.EqualTo(Prompt[..head.Length]));
            Assert.That(Prompt[head.Length], Is.EqualTo(' '));
        }
    }

    [TestCase("Куда делось место на диске C?", ExpectedResult = "Куда делось место на диске C?")]
    [TestCase("Первая строка\nвторая строка", ExpectedResult = "Первая строка")]
    public string Заголовок_разговора_берётся_из_первой_строки_вопроса(string prompt)
    {
        return ChatHistoryStore.MakeTitle(prompt);
    }

    [TestCase("utf-8")]
    [TestCase("utf-16")]
    [TestCase("utf-16BE")]
    [TestCase("utf-32")]
    public void История_без_поля_backend_сохраняет_прежний_Claude_по_умолчанию(string encoding)
    {
        File.WriteAllText(
            _path,
            """
            {"version":1,"conversations":[{"id":"old","sessionId":"old-session","messages":[{"role":"User","text":"Вопрос"}]}]}
            """,
            Encoding.GetEncoding(encoding));

        using var store = new ChatHistoryStore(NullLogger<ChatHistoryStore>.Instance, _path);
        var record = store.Load().Single();

        Assert.Multiple(() =>
        {
            Assert.That(record.Backend, Is.EqualTo(AgentBackendKind.Claude));
            Assert.That(record.SessionId, Is.EqualTo("old-session"));
            Assert.That(record.Messages.Single().Text, Is.EqualTo("Вопрос"));
        });
    }

    [Test]
    public void История_режется_до_потолка_а_пустые_разговоры_не_хранятся()
    {
        List<ChatConversationRecord> conversations =
        [
            Conversation("свежий", "Куда делось место?"),
            new()
            {
                Id = "пустой",
            },
            .. Enumerable.Range(0, AppDefaults.AgentHistoryLimit + 5).Select(index => Conversation($"старый-{index}", "Вопрос")),
        ];

        using var store = new ChatHistoryStore(NullLogger<ChatHistoryStore>.Instance, _path);
        store.Save(conversations);

        using var document = JsonDocument.Parse(File.ReadAllText(_path));
        var savedIds = document.RootElement.GetProperty("conversations")
            .EnumerateArray()
            .Select(conversation => conversation.GetProperty("id").GetString())
            .ToArray();

        Assert.That(
            savedIds,
            Is.EqualTo(
                conversations.Where(conversation => conversation.Id != "пустой")
                    .Select(conversation => conversation.Id)
                    .Take(AppDefaults.AgentHistoryLimit)));
    }

    [Test]
    public async Task Очередь_сохраняет_снимок_на_момент_вызова_и_не_воскрешает_удалённый_разговор()
    {
        using var store = new ChatHistoryStore(NullLogger<ChatHistoryStore>.Instance, _path);
        var records = new List<ChatConversationRecord>
        {
            Conversation("old", new('я', 100_000)),
        };

        var save = store.SaveAsync(records);
        records.Clear();
        var initial = store.LoadAsync();
        var clear = store.SaveAsync(records);
        var current = store.LoadAsync();
        await store.WaitForPendingAsync();
        await Task.WhenAll(save, clear);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((await initial).Single().Id, Is.EqualTo("old"));
            Assert.That(await current, Is.Empty);
        }
    }

    [TestCase("")]
    [TestCase("   \r\n   ")]
    public void Пустой_вопрос_получает_название_нового_разговора(string prompt)
    {
        Assert.That(ChatHistoryStore.MakeTitle(prompt), Is.EqualTo(ChatHistoryStore.UntitledConversation));
    }

    [Test]
    public void Разговор_переживает_запись_и_чтение()
    {
        using var store = new ChatHistoryStore(NullLogger<ChatHistoryStore>.Instance, _path);
        var saved = Conversation("разговор", "Куда делось место?") with
        {
            Backend = AgentBackendKind.Codex,
            SessionId = "session-42",
        };

        store.Save([saved]);
        var loaded = store.Load();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(loaded, Has.Count.EqualTo(1));
            Assert.That(loaded[0].Title, Is.EqualTo("Куда делось место?"));
            Assert.That(loaded[0].Backend, Is.EqualTo(AgentBackendKind.Codex));
            Assert.That(loaded[0].SessionId, Is.EqualTo("session-42"));
            Assert.That(loaded[0].Messages, Has.Count.EqualTo(2));
            Assert.That(
                loaded[0].Messages[1].Tools,
                Is.EqualTo(
                    new[]
                    {
                        "scan_directory",
                    }));
        }
    }

    [Test]
    public void Сбой_замены_сохраняет_предыдущую_историю_до_успешной_повторной_записи()
    {
        using var store = new ChatHistoryStore(NullLogger<ChatHistoryStore>.Instance, _path);
        store.Save([Conversation("first", "Первый")]);
        using (File.Open(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            store.Save([Conversation("second", "Второй")]);
            Assert.That(store.Load().Single().Id, Is.EqualTo("first"));
        }

        store.Save([Conversation("second", "Второй")]);
        Assert.That(store.Load().Single().Id, Is.EqualTo("second"));
    }

    [Test]
    public void Сообщение_восстанавливается_с_бейджами_инструментов_и_расходом()
    {
        var source = new ChatMessageViewModel(ChatRole.Assistant, "Нашёл виновника")
        {
            CostUsd = 0.0123,
            Tokens = 4200,
        };

        source.ToolCalls.Add(ChatToolCall.From("scan_directory"));
        source.ToolCalls.Add(ChatToolCall.From("sync_current"));

        var restored = ChatMessageViewModel.Restore(source.ToRecord());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(restored.Text, Is.EqualTo("Нашёл виновника"));
            Assert.That(restored.CostUsd, Is.EqualTo(0.0123));
            Assert.That(restored.Tokens, Is.EqualTo(4200));
            Assert.That(restored.ToolCalls[0].Name, Is.EqualTo("scan_directory"));
            Assert.That(restored.ToolCalls[0].IsMutating, Is.False);
            Assert.That(restored.ToolCalls[1].IsMutating, Is.True);
        }
    }

    private static ChatConversationRecord Conversation(string id, string prompt)
    {
        return new()
        {
            Id = id,
            Title = ChatHistoryStore.MakeTitle(prompt),
            StartedUtc = DateTimeOffset.UtcNow,
            UpdatedUtc = DateTimeOffset.UtcNow,
            Messages =
            [
                new()
                {
                    Role = ChatRole.User,
                    Text = prompt,
                },
                new()
                {
                    Role = ChatRole.Assistant,
                    Text = "Смотрю",
                    Tools = ["scan_directory"],
                },
            ],
        };
    }
}
