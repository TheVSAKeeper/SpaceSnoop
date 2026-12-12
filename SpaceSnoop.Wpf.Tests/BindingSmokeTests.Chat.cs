using KeepShell.Testing;
using Microsoft.Extensions.DependencyInjection;
using SpaceSnoop.Wpf.Bootstrap.Storage;
using SpaceSnoop.Wpf.ViewModels.Chat;
using SpaceSnoop.Wpf.Views.Chat;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace SpaceSnoop.Wpf.Tests;

public partial class BindingSmokeTests
{
    [TestCase(850, 580, 60)]
    [TestCase(930, 700, 100)]
    public void Длинный_разговор_держит_конец_и_не_сдвигает_читаемый_ответ(int width, int height, int turns)
    {
        using var services = App.ConfigureServices(new MemorySettings(), _logging);
        var page = services.GetRequiredService<ChatViewModel>();
        for (var index = 0; index < turns; index++)
        {
            page.Messages.Add(new(ChatRole.User, $"Какие папки в каталоге проекта {index} занимают больше всего места?"));
            var report = $"### Папки\n\n**Проект {index}**\n\n- Исходный код · 120 МБ\n- Сборка · 4 ГБ\n- Тесты · 21 МБ.\n\n";
            page.Messages.Add(new(ChatRole.Assistant, report + new string('я', 48 * ((index * 2 + 2) % 7))));
        }

        var view = new ChatTranscript { DataContext = page };
        using var host = VisualTestHost.Show(new Window { Content = view }, width, height);
        host.Settle();
        var scroll = Descendant<ScrollViewer>(view)!;
        var last = page.Messages[^1];
        var answers = Descendants<RichTextBox>(view).ToList();
        Assert.That(answers, Has.Count.LessThan(page.Messages.Count / 2));
        Assert.That(answers.Any(box => ReferenceEquals(box.DataContext, last)), Is.True);
        Assert.That(scroll.VerticalOffset, Is.EqualTo(scroll.ScrollableHeight).Within(1));

        scroll.PageUp();
        host.Settle();
        Assert.That(scroll.VerticalOffset, Is.LessThan(scroll.ScrollableHeight - 1));
        var anchor = Descendants<RichTextBox>(view).First(box => box.IsVisible && TopOf(box) >= 0 && TopOf(box) < scroll.ViewportHeight);
        var reading = anchor.DataContext;
        var top = TopOf(anchor);
        var streaming = new ChatMessageViewModel(ChatRole.Assistant) { IsStreaming = true };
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
        Assert.That(new TextRange(tail.Document.ContentStart, tail.Document.ContentEnd).Text, Does.Contain("Итого"));
        Assert.That(scroll.VerticalOffset, Is.EqualTo(scroll.ScrollableHeight).Within(1));

        scroll.ScrollToTop();
        host.Settle();
        var first = page.Messages[1];
        var original = Descendants<RichTextBox>(view).Single(box => ReferenceEquals(box.DataContext, first));
        Assert.That(new TextRange(original.Document.ContentStart, original.Document.ContentEnd).Text, Does.Contain("Проект 0"));
        Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));

        double TopOf(FrameworkElement element) => element.TransformToAncestor(scroll).Transform(new Point()).Y;
    }
}
