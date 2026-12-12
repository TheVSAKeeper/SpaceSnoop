using KeepShell.Testing;
using Microsoft.Extensions.DependencyInjection;
using SpaceSnoop.Wpf.Bootstrap.Storage;
using SpaceSnoop.Wpf.ViewModels.Chat;
using SpaceSnoop.Wpf.ViewModels.Settings;
using SpaceSnoop.Wpf.Views.Chat;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace SpaceSnoop.Wpf.Tests;

public partial class BindingSmokeTests
{
    [Test]
    public void Галерея_читает_историю_чата_только_из_своего_временного_каталога()
    {
        var store = _services.GetRequiredService<ChatHistoryStore>();

        Assert.That(store.FilePath, Is.EqualTo(Path.Combine(_fixture.Root, ChatHistoryStore.FileName)));
    }

    [TestCase(850, 580, 60)]
    [TestCase(930, 700, 100)]
    public void Длинный_разговор_держит_конец_и_не_сдвигает_читаемый_ответ(int width, int height, int turns)
    {
        using var services = App.ConfigureServices(new MemorySettings(), _logging, _fixture);
        var page = services.GetRequiredService<ChatViewModel>();
        for (var index = 0; index < turns; index++)
        {
            page.Messages.Add(new(ChatRole.User, $"Какие папки в каталоге проекта {index} занимают больше всего места?"));
            var report = $"### Папки\n\n**Проект {index}**\n\n- Исходный код · 120 МБ\n- Сборка · 4 ГБ\n- Тесты · 21 МБ.\n\n";
            page.Messages.Add(new(ChatRole.Assistant, report + new string('я', 48 * (((index * 2) + 2) % 7))));
        }

        var view = new ChatTranscript
        {
            DataContext = page,
        };

        using var host = VisualTestHost.Show(
            new()
            {
                Content = view,
            },
            width,
            height);

        host.Settle();
        var scroll = Descendant<ScrollViewer>(view)!;
        var last = page.Messages[^1];
        var answers = Descendants<RichTextBox>(view).ToList();
        Assert.That(answers, Has.Count.LessThan(page.Messages.Count / 2));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(answers.Any(box => ReferenceEquals(box.DataContext, last)), Is.True);
            Assert.That(scroll.VerticalOffset, Is.EqualTo(scroll.ScrollableHeight).Within(1));
        }

        scroll.PageUp();
        host.Settle();
        Assert.That(scroll.VerticalOffset, Is.LessThan(scroll.ScrollableHeight - 1));
        var anchor = Descendants<RichTextBox>(view).First(box => box.IsVisible && TopOf(box) >= 0 && TopOf(box) < scroll.ViewportHeight);
        var reading = anchor.DataContext;
        var top = TopOf(anchor);
        var streaming = new ChatMessageViewModel(ChatRole.Assistant)
        {
            IsStreaming = true,
        };

        page.Messages.Add(new(ChatRole.User, "Сколько всего?"));
        page.Messages.Add(streaming);
        streaming.Append("Начало ответа.");
        host.Settle();
        var after = Descendants<RichTextBox>(view).Single(box => ReferenceEquals(box.DataContext, reading));
        Assert.That(TopOf(after), Is.EqualTo(top).Within(1));

        scroll.ScrollToEnd();
        host.Settle();
        streaming.Append(string.Concat(Enumerable.Repeat("\n- Ещё одна строка", 50)) + "\n\n**Итого**");
        streaming.IsStreaming = false;
        host.Settle();
        var tail = Descendants<RichTextBox>(view).Single(box => ReferenceEquals(box.DataContext, streaming));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(new TextRange(tail.Document.ContentStart, tail.Document.ContentEnd).Text, Does.Contain("Итого"));
            Assert.That(scroll.VerticalOffset, Is.EqualTo(scroll.ScrollableHeight).Within(1));
        }

        scroll.ScrollToTop();
        host.Settle();
        var first = page.Messages[1];
        var original = Descendants<RichTextBox>(view).Single(box => ReferenceEquals(box.DataContext, first));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(new TextRange(original.Document.ContentStart, original.Document.ContentEnd).Text, Does.Contain("Проект 0"));
            Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
        }

        double TopOf(FrameworkElement element)
        {
            return element.TransformToAncestor(scroll).Transform(new()).Y;
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Завершение_поиска_CLI_показывает_следующий_шаг_в_уже_открытом_чате(bool consent)
    {
        using var services = App.ConfigureServices(new MemorySettings(), _logging, _fixture);
        services.GetRequiredService<AgentPreferences>().Consent = consent;
        var page = services.GetRequiredService<ChatViewModel>();
        var gates = page.Gates;
        var view = new ChatStateBanner
        {
            DataContext = page,
        };

        using var host = VisualTestHost.Show(
            new()
            {
                Content = view,
            },
            850,
            580);

        gates.IsDetectingCli = true;
        gates.CliInfo = new("stub", "1.0");
        host.Settle();

        var grant = Descendants<Button>(view).Single(button => ReferenceEquals(button.Command, gates.GrantConsentCommand));
        var enable = Descendants<Button>(view).Single(button => ReferenceEquals(button.Command, gates.EnableMcpCommand));
        var checks = 0;
        page.SendCommand.CanExecuteChanged += (_, _) => checks++;

        foreach (var detecting in new[]
        {
            false, true, false,
        })
        {
            gates.IsDetectingCli = detecting;
            host.Settle();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(grant.IsVisible, Is.EqualTo(!detecting && !consent));
                Assert.That(enable.IsVisible, Is.EqualTo(!detecting && consent));
                Assert.That(gates.CanChat, Is.False);
                Assert.That(checks, Is.EqualTo(1));
            }

            checks = 0;
        }

        Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
    }

    [Test]
    public void Список_разговоров_создаёт_строки_по_мере_прокрутки_и_открывает_последний_разговор()
    {
        using var services = App.ConfigureServices(new MemorySettings(), _logging, _fixture);
        var page = services.GetRequiredService<ChatViewModel>();
        for (var index = 1; index <= 50; index++)
        {
            page.History.Conversations.Add(
                new(
                    new()
                    {
                        Id = $"chat-{index}",
                        Title = $"Разговор {index}",
                        Messages =
                        [
                            new()
                            {
                                Role = ChatRole.User,
                                Text = $"Вопрос {index}",
                            },
                        ],
                    }));
        }

        var view = new ChatHistoryPanel
        {
            DataContext = page,
        };

        using var host = VisualTestHost.Show(
            new()
            {
                Content = view,
            },
            300,
            600);

        host.Settle();
        var scroll = Descendant<ScrollViewer>(view)!;
        var last = page.History.Conversations[^1];
        Assert.That(Descendants<Button>(scroll).Any(button => ReferenceEquals(button.CommandParameter, last)), Is.False);
        scroll.ScrollToEnd();
        host.Settle();
        var open = Descendants<Button>(scroll)
            .Single(button => ReferenceEquals(button.Command, page.History.SelectConversationCommand)
                && ReferenceEquals(button.CommandParameter, last));

        var bounds = open.TransformToAncestor(scroll).TransformBounds(new(open.RenderSize));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(bounds.Top, Is.GreaterThanOrEqualTo(-1));
            Assert.That(bounds.Bottom, Is.LessThanOrEqualTo(scroll.ActualHeight + 1));
        }

        open.Command.Execute(open.CommandParameter);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(page.History.CurrentConversation, Is.SameAs(last));
            Assert.That(page.Messages.Single().Text, Is.EqualTo("Вопрос 50"));
            Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
        }
    }
}
