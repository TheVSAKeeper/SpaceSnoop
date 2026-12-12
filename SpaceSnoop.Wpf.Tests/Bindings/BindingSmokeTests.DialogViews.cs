using KeepShell.Testing;
using KeepShell.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using SpaceSnoop.Wpf.ViewModels.Dialogs;
using SpaceSnoop.Wpf.Views.Dialogs;
using System.Windows;
using System.Windows.Controls;

namespace SpaceSnoop.Wpf.Tests;

public partial class BindingSmokeTests
{
    [Test]
    public void Длинное_подтверждение_создаёт_строки_по_мере_прокрутки_до_последнего_пути()
    {
        var modals = _services.GetRequiredService<ModalHostViewModel>();
        var lines = new List<ConfirmLine>();
        for (var index = 0; index < 200; index++)
        {
            lines.Add(new ConfirmMetricLine("Артефакты сборки", $"Файлов {index + 1}", "5 МБ"));
            lines.Add(new ConfirmTextLine($@"Проект-{index:D3}\obj\Debug\{new('x', index % 90)}"));
        }

        var dialog = new ConfirmDialogViewModel(
            "Переместить в корзину?",
            default,
            lines,
            [new("Отмена", ConfirmChoiceKind.Dismissive), new("В корзину", ConfirmChoiceKind.Destructive)]);

        try
        {
            _ = modals.ShowAsync(dialog);
            Settle();
            var view = Descendant<ConfirmDialogView>(_window)!;
            var scroll = Descendant<ScrollViewer>(view)!;
            var first = Descendants<TextBlock>(view).Where(block => block.DataContext is ConfirmTextLine).ToList();
            Assert.That(first.Count, Is.InRange(1, 199));
            Assert.That(first.Select(block => block.DataContext), Does.Contain(lines[1]));
            scroll.ScrollToEnd();
            Settle();
            var last = Descendants<TextBlock>(view).Single(block => ReferenceEquals(block.DataContext, lines[^1]));
            var bounds = last.TransformToAncestor(scroll).TransformBounds(new(last.RenderSize));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(bounds.Top, Is.GreaterThanOrEqualTo(-1));
                Assert.That(bounds.Bottom, Is.LessThanOrEqualTo(scroll.ActualHeight + 1));
                Assert.That(last.Text, Is.EqualTo(lines[^1].PlainText));
                Assert.That(
                    Descendants<Button>(view).Where(button => button.IsVisible).Select(button => button.Content),
                    Is.EqualTo(
                        new[]
                        {
                            "Отмена", "В корзину",
                        }));

                Assert.That(dialog.TryAccept(), Is.False);
                Assert.That(dialog.Chosen, Is.Null);
            }
        }
        finally
        {
            modals.RequestCancel();
            Settle();
        }
    }

    [TestCaseSource(nameof(DialogModels))]
    public void Модальная_модель_имеет_загружаемое_представление(Type model)
    {
        var template = _window.TryFindResource(new DataTemplateKey(model)) as DataTemplate;

        Assert.That(template, Is.Not.Null, "Модальный хост покажет имя типа вместо диалога.");
        Assert.That(template!.LoadContent(), Is.InstanceOf<FrameworkElement>());
    }

    private static IEnumerable<Type> DialogModels()
    {
        return ScreenCoverage.DialogModels(typeof(ConfirmDialogViewModel).Assembly);
    }
}
