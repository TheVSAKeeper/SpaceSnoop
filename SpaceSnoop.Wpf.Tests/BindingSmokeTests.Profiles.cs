using KeepShell.Bootstrap;
using KeepShell.Testing;
using Microsoft.Extensions.DependencyInjection;
using SpaceSnoop.Wpf.Bootstrap.Schedule;
using SpaceSnoop.Wpf.ViewModels.Schedule;
using SpaceSnoop.Wpf.Views.Schedule;
using System.Windows;
using System.Windows.Controls;

namespace SpaceSnoop.Wpf.Tests;

public partial class BindingSmokeTests
{
    [Test]
    public void Расписание_создаёт_видимые_карточки_и_сохраняет_правки_при_прокрутке()
    {
        var settings = ProfileSettings();
        var scheduler = new FakeScheduleRunner();
        var page = ActivatorUtilities.CreateInstance<ScheduleViewModel>(_services, settings, scheduler);
        var view = new ScheduleView();
        using var host = VisualTestHost.Show(new Window { Content = view }, 1060, 730);
        host.Settle();
        view.DataContext = page;
        host.Settle();
        Assert.That(_sink.Errors, Is.Empty, "При загрузке профилей");

        var viewer = Descendant<ScrollViewer>(view)!;
        var first = page.Profiles[0];
        var cards = Descendants<ScheduleProfileCard>(view).ToList();
        Assert.That(cards.Count, Is.Positive.And.LessThan(page.Profiles.Count));
        Assert.That(Descendants<TextBox>(cards[0]), Is.Empty);

        first.EditCommand.Execute(null);
        host.Settle();
        Assert.That(_sink.Errors, Is.Empty, "При открытии редактора");
        var name = Descendants<TextBox>(cards[0]).Single(x => x.Text == first.Name);
        name.SetCurrentValue(TextBox.TextProperty, "Новый профиль");
        viewer.ScrollToBottom();
        host.Settle();
        Assert.That(_sink.Errors, Is.Empty, "При переходе к последней карточке");
        var last = Descendants<ScheduleProfileCard>(view).Single(x => ReferenceEquals(x.DataContext, page.Profiles[^1]));
        Assert.That(Descendants<TextBox>(last), Is.Empty);

        viewer.ScrollToTop();
        host.Settle();
        var returned = Descendants<ScheduleProfileCard>(view).Single(x => ReferenceEquals(x.DataContext, first));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(first.Name, Is.EqualTo("Новый профиль"));
            Assert.That(Descendants<TextBox>(returned).Select(x => x.Text), Does.Contain(first.Name));
            Assert.That(scheduler.Applied, Is.Empty);
            Assert.That(scheduler.Removed, Is.Empty);
            Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
        }

        first.CancelCommand.Execute(null);
        host.Settle();
        Assert.That(_sink.Errors, Is.Empty, "При закрытии редактора");
    }

    private static ISettingsStore ProfileSettings()
    {
        ISettingsStore settings = new MemorySettings();
        SyncProfileStore.Save(
            settings,
            Enumerable.Range(1, 60).Select(index => new SyncProfile
            {
                Id = $"{index:X8}",
                Name = $"Проект {index:D2}",
                Left = $@"C:\left\{index}",
                Right = $@"D:\right\{index}",
            }));

        return settings;
    }
}
