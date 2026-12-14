using KeepShell.Testing;
using Microsoft.Extensions.DependencyInjection;
using SpaceSnoop.Wpf.Bootstrap.Storage;
using SpaceSnoop.Wpf.ViewModels;
using SpaceSnoop.Wpf.ViewModels.Chat;
using SpaceSnoop.Wpf.ViewModels.Settings;
using SpaceSnoop.Wpf.Views;
using SpaceSnoop.Wpf.Views.Chat;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace SpaceSnoop.Wpf.Tests;

public partial class BindingSmokeTests
{
    [Test]
    public void Галерея_читает_историю_чата_только_из_своего_временного_каталога()
    {
        var store = _services.GetRequiredService<ChatHistoryStore>();

        Assert.That(store.FilePath, Is.EqualTo(Path.Combine(_fixture.Root, ChatHistoryStore.FileName)));
    }

    [TestCase(1.0, false)]
    [TestCase(1.6, false)]
    [TestCase(1.6, true)]
    public void В_узком_чате_доступны_условия_примеры_и_выбор_модели(double scale, bool consent)
    {
        using var services = App.ConfigureServices(new MemorySettings(), _logging, _fixture);
        services.GetRequiredService<AgentPreferences>().Consent = consent;
        var page = services.GetRequiredService<ChatViewModel>();
        page.Gates.CliInfo = new("stub", "1.0");
        var preferences = services.GetRequiredService<ShellPreferences>();
        var previous = preferences.FontScale;
        try
        {
            preferences.FontScale = scale;
            var view = new ChatView { Width = 618, Height = 448 };
            using var host = VisualTestHost.Show(new() { Content = view }, 880, 600, keyboardFocus: true);
            view.DataContext = page;
            host.Settle();

            var composer = Descendant<ChatComposer>(view)!;
            var selectors = Descendants<ComboBox>(composer).ToArray();
            Assert.That(selectors, Has.Length.EqualTo(3));
            foreach (var selector in selectors)
            {
                var bounds = selector.TransformToAncestor(view).TransformBounds(new(selector.RenderSize));
                Assert.That(bounds.Bottom, Is.LessThanOrEqualTo(view.ActualHeight));
                Assert.That(bounds.Right, Is.LessThanOrEqualTo(view.ActualWidth));
            }

            var action = consent ? page.Gates.EnableMcpCommand : page.Gates.GrantConsentCommand;
            var gate = Descendants<Button>(view).Single(b => ReferenceEquals(b.Command, action));
            Assert.That(gate.TranslatePoint(new(0, gate.ActualHeight), view).Y, Is.LessThan(composer.TranslatePoint(new(), view).Y));
            var examples = Descendants<Button>(view).Where(b => ReferenceEquals(b.Command, page.UseExampleCommand)).ToList();
            Assert.That(examples, Has.Count.EqualTo(4));
            Assert.That(gate.Focus(), Is.True);
            foreach (var button in examples)
            {
                ((UIElement)Keyboard.FocusedElement!).MoveFocus(new(FocusNavigationDirection.Next));
                host.Settle();
                Assert.That(button.IsKeyboardFocused, Is.True);
                var bounds = button.TransformToAncestor(view).TransformBounds(new(button.RenderSize));
                Assert.That(bounds.Top, Is.GreaterThanOrEqualTo(-1));
                Assert.That(bounds.Bottom, Is.LessThanOrEqualTo(composer.TranslatePoint(new(), view).Y + 1));
            }

            var input = Descendants<TextBox>(composer).Single(box => box.Name == "Input");
            var top = input.TranslatePoint(new(), view).Y;
            input.Text = "Вопрос";
            host.Settle();
            Assert.That(input.TranslatePoint(new(), view).Y, Is.EqualTo(top).Within(1));
            page.UseExampleCommand.Execute(examples[^1].CommandParameter);
            host.Settle();
            Assert.That(input.IsKeyboardFocused, Is.True);
            Assert.That(input.Text, Is.EqualTo(ChatViewModel.Examples[^1].Text));
            Assert.That(page.SendCommand.CanExecute(null), Is.False);
            Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
        }
        finally
        {
            preferences.FontScale = previous;
        }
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
        var conversation = Descendants<ItemsControl>(view).Single(item => item.Name == "Conversation");
        var firstVisible = Rows().First(item => item.IsVisible);
        scroll.ScrollToVerticalOffset(scroll.VerticalOffset + firstVisible.Bounds.Top + (firstVisible.Bounds.Height / 2));
        host.Settle();
        var anchor = Rows().First(item => item.IsVisible);
        Assert.That(anchor.VisibleBounds.Height, Is.LessThan(anchor.Bounds.Height));
        var streaming = new ChatMessageViewModel(ChatRole.Assistant)
        {
            IsStreaming = true,
        };

        page.Messages.Add(new(ChatRole.User, "Сколько всего?"));
        page.Messages.Add(streaming);
        streaming.Append("Начало ответа.");
        host.Settle();
        var after = Rows().First(item => item.IsVisible);
        Assert.That(after.Key, Is.SameAs(anchor.Key));
        Assert.That(after.Bounds.Top, Is.EqualTo(anchor.Bounds.Top).Within(1));
        view.Width = width * 0.75;
        host.Settle();
        Assert.That(Rows().Any(item => item.IsVisible && ReferenceEquals(item.Key, anchor.Key)), Is.True);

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

        IReadOnlyList<RowPosition<object>> Rows() =>
            ViewportAudit.Rows(conversation, scroll, static row => row.DataContext);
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
