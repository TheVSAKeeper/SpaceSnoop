using KeepShell.Bootstrap;
using KeepShell.Testing;
using Microsoft.Extensions.DependencyInjection;
using SpaceSnoop.Wpf.Bootstrap.Schedule;
using SpaceSnoop.Wpf.ViewModels.Overview;
using SpaceSnoop.Wpf.ViewModels.Schedule;
using SpaceSnoop.Wpf.Views.Overview;
using SpaceSnoop.Wpf.Views.Schedule;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace SpaceSnoop.Wpf.Tests;

public partial class BindingSmokeTests
{
    [Test]
    public void Сохранение_профиля_не_запускает_планировщик_в_потоке_окна()
    {
        var dispatcher = _window.Dispatcher;
        bool? onDispatcher = null;
        var scheduler = new FakeScheduleRunner { OnCall = _ => onDispatcher = dispatcher.CheckAccess() };
        var page = ActivatorUtilities.CreateInstance<ScheduleViewModel>(_services, ProfileSettings(), scheduler);
        var first = page.Profiles[0];
        first.EditCommand.Execute(null);

        VisualTestHost.Run(() => first.SaveCommand.ExecuteAsync(null));

        Assert.That(onDispatcher, Is.False);
        Assert.That(scheduler.Applied.Single().TaskName, Is.EqualTo(first.TaskName));
    }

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

    [Test]
    public void Обзор_сохраняет_фокус_поиска_и_не_строит_строки_вне_экрана()
    {
        var page = ActivatorUtilities.CreateInstance<OverviewViewModel>(_services, ProfileSettings());
        var view = new OverviewView { DataContext = page };
        using var host = VisualTestHost.Show(new Window { Content = view }, 1060, 730, keyboardFocus: true);
        host.Settle();
        var viewer = Descendant<ScrollViewer>(view)!;
        var search = Descendant<TextBox>(view)!;
        Assert.That(Descendants<OverviewRow>(view).Count(), Is.Positive.And.LessThan(page.Rows.Rows.Count));
        Assert.That(page.Rows.Profiles.VisibleItems, Is.EqualTo(page.Rows.Rows));
        Assert.That(search.Focus(), Is.True);
        search.SetCurrentValue(TextBox.TextProperty, "Проект 60");
        host.Settle();
        Assert.That(search.IsKeyboardFocused, Is.True);
        Assert.That(Descendants<OverviewRow>(view).Single().DataContext, Is.SameAs(page.Rows.Rows[^1]));
        search.SetCurrentValue(TextBox.TextProperty, string.Empty);
        host.Settle();

        var first = Descendant<OverviewRow>(view)!;
        var settings = (ToggleButton)first.FindName("RowMoreToggle");
        settings.IsChecked = true;
        host.Settle();
        viewer.ScrollToBottom();
        host.Settle();
        Assert.That(Descendants<OverviewRow>(view).Select(row => row.DataContext), Does.Contain(page.Rows.Rows[^1]));
        Assert.That(Descendants<OverviewRow>(view).Select(row => ((ToggleButton)row.FindName("RowMoreToggle")).IsChecked), Has.None.True);
        viewer.ScrollToTop();
        host.Settle();
        Assert.That(Descendant<OverviewRow>(view)!.DataContext, Is.SameAs(page.Rows.Rows[0]));
        viewer.ScrollToVerticalOffset(viewer.ScrollableHeight * 0.68);
        host.Settle();
        var offset = viewer.VerticalOffset;
        Assert.That(offset, Is.Positive);
        Assert.That(page.Rows.ScrollOffset, Is.EqualTo(offset));
        var anchor = page.Rows.ScrollAnchor;
        Assert.That(anchor, Is.Not.Null);
        host.Window.Content = null;
        host.Settle();
        var next = new OverviewView { DataContext = page };
        host.Window.Content = next;
        host.Settle();
        var anchored = Descendants<OverviewRow>(next).Single(x => ((OverviewRowViewModel)x.DataContext).Profile.Id == anchor!.Value.Id);
        Assert.That(anchored.TranslatePoint(default, Descendant<ScrollViewer>(next)).Y, Is.EqualTo(anchor!.Value.Top).Within(1));
        Descendant<ScrollViewer>(next)!.ScrollToBottom();
        host.Settle();
        host.Window.Content = new OverviewView { DataContext = page };
        host.Settle();
        var restored = Descendant<ScrollViewer>(host.Window)!;
        Assert.That(restored.VerticalOffset, Is.EqualTo(restored.ScrollableHeight).And.Positive);
        Assert.That(Descendants<OverviewRow>(host.Window).Select(row => row.DataContext), Does.Contain(page.Rows.Rows[^1]));
        Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
    }

    [Test]
    public void Обзор_раскрывает_группу_без_изменений_и_показывает_все_строки_без_группировки()
    {
        var page = ActivatorUtilities.CreateInstance<OverviewViewModel>(_services, ProfileSettings());
        foreach (var row in page.Rows.Rows.Skip(1))
        {
            row.Status = OverviewRunStatus.Compared;
        }

        page.Rows.RefreshView();
        var view = new OverviewView { DataContext = page };
        using var host = VisualTestHost.Show(new Window { Content = view }, 1060, 730);
        host.Settle();
        Assert.That(Descendants<OverviewRow>(view).Single().DataContext, Is.SameAs(page.Rows.Rows[0]));
        var groups = Descendants<Expander>(view).ToList();
        Assert.That(groups.Select(group => group.IsExpanded), Is.EqualTo(new[] { true, false }));
        groups[1].SetCurrentValue(Expander.IsExpandedProperty, true);
        host.Settle();
        Assert.That(Descendants<OverviewRow>(view).Count(), Is.GreaterThan(1).And.LessThan(page.Rows.Rows.Count));
        page.Rows.GroupUnchanged = false;
        page.Rows.SortField = OverviewSortField.Name;
        page.Rows.SortDescending = true;
        host.Settle();
        Assert.That(Descendants<Expander>(view).Where(group => group.IsVisible), Is.Empty);
        Assert.That(Descendant<OverviewRow>(view)!.DataContext, Is.SameAs(page.Rows.Rows[^1]));
        Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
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
