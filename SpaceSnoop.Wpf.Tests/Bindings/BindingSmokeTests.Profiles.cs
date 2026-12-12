using KeepShell.Bootstrap;
using KeepShell.Testing;
using Microsoft.Extensions.DependencyInjection;
using SpaceSnoop.Wpf.Bootstrap.Schedule;
using SpaceSnoop.Wpf.Bootstrap.Storage;
using SpaceSnoop.Wpf.ViewModels;
using SpaceSnoop.Wpf.ViewModels.Overview;
using SpaceSnoop.Wpf.ViewModels.Schedule;
using SpaceSnoop.Wpf.ViewModels.Sync;
using SpaceSnoop.Wpf.Views.Overview;
using SpaceSnoop.Wpf.Views.Schedule;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace SpaceSnoop.Wpf.Tests;

public partial class BindingSmokeTests
{
    [TestCase(1.0, "Работа")]
    [TestCase(1.6, "Работа")]
    [TestCase(1.6, "Ежедневные резервные копии документов отдела разработки и тестирования проектов")]
    public void Первый_профиль_целиком_виден_в_расписании_и_обзоре(double scale, string name)
    {
        var settings = new MemorySettings();
        var profile = new SyncProfile
        {
            Id = "docs",
            Name = name,
            Left = @"C:\Projects\SpaceSnoop\Документы\Каталог для обмена\Исходные файлы",
            Right = @"\\files\archive\Проекты\Резервные копии\Рабочие материалы\Документы",
        };
        SyncProfileStore.Save(settings, [profile]);
        var schedule = ActivatorUtilities.CreateInstance<ScheduleViewModel>(_services, settings, new FakeScheduleRunner());
        var overview = ActivatorUtilities.CreateInstance<OverviewViewModel>(_services, settings);
        var preferences = _services.GetRequiredService<ShellPreferences>();
        var previous = preferences.FontScale;
        try
        {
            preferences.FontScale = scale;
            var scheduleView = new ScheduleView { Width = 618, Height = 448 };
            var overviewView = new OverviewView { Width = 618, Height = 448, DataContext = overview };
            using var host = VisualTestHost.Show(new() { Content = scheduleView }, 880, 600);
            scheduleView.DataContext = schedule;
            host.Settle();
            var card = Descendant<ScheduleProfileCard>(scheduleView)!;
            var profileBottom = card.TranslatePoint(new(0, card.ActualHeight), scheduleView).Y;
            var rightEdge = Descendants<Button>(card).Where(b => b.IsVisible).Max(b => b.TranslatePoint(new(b.ActualWidth, 0), card).X);

            host.Window.Content = overviewView;
            host.Settle();
            var row = Descendant<OverviewRow>(overviewView)!;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(profileBottom, Is.LessThanOrEqualTo(scheduleView.Height));
                Assert.That(rightEdge, Is.LessThanOrEqualTo(card.ActualWidth));
                Assert.That(row.TranslatePoint(new(0, row.ActualHeight), overviewView).Y, Is.LessThanOrEqualTo(overviewView.Height));
                Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
            }
        }
        finally
        {
            preferences.FontScale = previous;
        }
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
        var view = new OverviewView
        {
            DataContext = page,
        };

        using var host = VisualTestHost.Show(
            new()
            {
                Content = view,
            },
            1060,
            730);

        host.Settle();
        Assert.That(Descendants<OverviewRow>(view).Single().DataContext, Is.SameAs(page.Rows.Rows[0]));
        var groups = Descendants<Expander>(view).ToList();
        Assert.That(
            groups.Select(group => group.IsExpanded),
            Is.EqualTo(
                new[]
                {
                    true, false,
                }));

        var names = groups.Select(group => UIElementAutomationPeer.CreatePeerForElement(Descendant<ToggleButton>(group)!)!.GetName());
        Assert.That(
            names,
            Is.EqualTo(
                new[]
                {
                    page.Rows.Profiles.Name, page.Rows.Unchanged.Name,
                }));

        var first = Descendants<OverviewRow>(view).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(first.TranslatePoint(default, groups[0]).Y, Is.EqualTo(groups[0].ActualHeight).Within(0.01));
            Assert.That(groups[1].TranslatePoint(default, first).Y, Is.EqualTo(first.ActualHeight + 4).Within(0.01));
        }

        groups[1].SetCurrentValue(Expander.IsExpandedProperty, true);
        host.Settle();
        Assert.That(Descendants<OverviewRow>(view).Count(), Is.GreaterThan(1).And.LessThan(page.Rows.Rows.Count));
        page.Rows.GroupUnchanged = false;
        page.Rows.SortField = OverviewSortField.Name;
        page.Rows.SortDescending = true;
        host.Settle();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Descendants<Expander>(view).Where(group => group.IsVisible), Is.Empty);
            Assert.That(Descendant<OverviewRow>(view)!.DataContext, Is.SameAs(page.Rows.Rows[^1]));
            Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
        }
    }

    [Test]
    public void Прокрутка_узкого_обзора_сохраняет_команду_и_профиль_кнопки_синхронизации()
    {
        var settings = ProfileSettings();
        var page = ActivatorUtilities.CreateInstance<OverviewViewModel>(_services, settings);
        var view = new OverviewView { Width = 618, Height = 448 };
        var preferences = _services.GetRequiredService<ShellPreferences>();
        var previous = preferences.FontScale;
        try
        {
            preferences.FontScale = 1.6;
            using var host = VisualTestHost.Show(new() { Content = view }, 880, 600);
            view.DataContext = page;
            host.Settle();
            var viewer = Descendant<ScrollViewer>(view)!;
            viewer.ScrollToVerticalOffset(viewer.ScrollableHeight * 0.68);
            host.Settle();
            var row = Descendant<OverviewRow>(view)!;
            var sync = Descendants<Button>(row).Single(button => button.CommandParameter == row.DataContext);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(sync.Command, Is.SameAs(page.Batch.SyncRowCommand));
                Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
            }
        }
        finally
        {
            preferences.FontScale = previous;
        }
    }

    [Test]
    public void Обзор_сохраняет_фокус_поиска_и_не_строит_строки_вне_экрана()
    {
        var page = ActivatorUtilities.CreateInstance<OverviewViewModel>(_services, ProfileSettings());
        var view = new OverviewView
        {
            DataContext = page,
        };

        using var host = VisualTestHost.Show(
            new()
            {
                Content = view,
            },
            1060,
            730,
            true);

        host.Settle();
        var viewer = Descendant<ScrollViewer>(view)!;
        var search = Descendant<TextBox>(view)!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Descendants<OverviewRow>(view).Count(), Is.Positive.And.LessThan(page.Rows.Rows.Count));
            Assert.That(page.Rows.Profiles.VisibleItems, Is.EqualTo(page.Rows.Rows));
            Assert.That(search.Focus(), Is.True);
        }

        search.SetCurrentValue(TextBox.TextProperty, "Проект 60");
        host.Settle();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(search.IsKeyboardFocused, Is.True);
            Assert.That(Descendants<OverviewRow>(view).Single().DataContext, Is.SameAs(page.Rows.Rows[^1]));
        }

        search.SetCurrentValue(TextBox.TextProperty, string.Empty);
        host.Settle();

        var first = Descendant<OverviewRow>(view)!;
        var settings = (ToggleButton)first.FindName("RowMoreToggle");
        settings.IsChecked = true;
        host.Settle();
        viewer.ScrollToBottom();
        host.Settle();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Descendants<OverviewRow>(view).Select(row => row.DataContext), Does.Contain(page.Rows.Rows[^1]));
            Assert.That(Descendants<OverviewRow>(view).Select(row => ((ToggleButton)row.FindName("RowMoreToggle")).IsChecked), Has.None.True);
        }

        viewer.ScrollToTop();
        host.Settle();
        Assert.That(Descendant<OverviewRow>(view)!.DataContext, Is.SameAs(page.Rows.Rows[0]));
        viewer.ScrollToVerticalOffset(viewer.ScrollableHeight * 0.68);
        host.Settle();
        var offset = viewer.VerticalOffset;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(offset, Is.Positive);
            Assert.That(page.Rows.ScrollOffset, Is.EqualTo(offset));
        }

        var anchor = page.Rows.ScrollAnchor;
        Assert.That(anchor, Is.Not.Null);
        page.Rows.SortField = OverviewSortField.Name;
        page.Rows.SortDescending = true;
        host.Settle();
        var sorted = Descendants<OverviewRow>(view).Single(x => ((OverviewRowViewModel)x.DataContext).Profile.Id == anchor!.Value.Id);
        Assert.That(sorted.TranslatePoint(default, viewer).Y, Is.EqualTo(anchor!.Value.Top).Within(1));
        Assert.That(page.Rows.ScrollAnchor?.Id, Is.EqualTo(anchor.Value.Id));
        page.Rows.SortDescending = false;
        host.Settle();
        host.Window.Content = null;
        host.Settle();
        var next = new OverviewView
        {
            DataContext = page,
        };

        host.Window.Content = next;
        host.Settle();
        var anchored = Descendants<OverviewRow>(next).Single(x => ((OverviewRowViewModel)x.DataContext).Profile.Id == anchor!.Value.Id);
        Assert.That(anchored.TranslatePoint(default, Descendant<ScrollViewer>(next)).Y, Is.EqualTo(anchor!.Value.Top).Within(1));
        Descendant<ScrollViewer>(next)!.ScrollToBottom();
        host.Settle();
        host.Window.Content = new OverviewView
        {
            DataContext = page,
        };

        host.Settle();
        var restored = Descendant<ScrollViewer>(host.Window)!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(restored.VerticalOffset, Is.EqualTo(restored.ScrollableHeight).And.Positive);
            Assert.That(Descendants<OverviewRow>(host.Window).Select(row => row.DataContext), Does.Contain(page.Rows.Rows[^1]));
            Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
        }
    }

    [Test]
    public void Обновление_расписания_показывает_историю_сразу_и_не_затирает_новый_статус()
    {
        var dispatcher = _window.Dispatcher;
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var history = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var queries = 0;
        var scheduler = new FakeScheduleRunner
        {
            OnQuery = _ =>
            {
                if (Interlocked.Increment(ref queries) == 1)
                {
                    entered.SetResult();
                    if (!dispatcher.CheckAccess())
                    {
                        release.Wait();
                    }
                }

                return ScheduleStatus.Missing;
            },
        };

        var page = ActivatorUtilities.CreateInstance<ScheduleViewModel>(_services, ProfileSettings(), scheduler);
        page.HistoryDirectory = _fixture.Root;
        SyncLog.Append(Path.Combine(_fixture.Root, "sync-log.jsonl"), SyncLogOrigin.Scheduled, "Пример", new(), SyncVerifyState.None, DateTimeOffset.Now);
        page.History.CollectionChanged += (_, _) => history.TrySetResult();

        VisualTestHost.Run(async () =>
        {
            var refresh = page.RefreshAsync();
            try
            {
                await entered.Task;
                await history.Task;
                using (Assert.EnterMultipleScope())
                {
                    Assert.That(page.History.Single().Text, Does.Contain("Пример"));
                    Assert.That(page.RefreshAsync(), Is.SameAs(refresh));
                }

                page.Profiles[0]
                    .ApplyStatus(
                        new()
                        {
                            Exists = true,
                            NextRun = "14:00",
                        });
            }
            finally
            {
                release.Set();
            }

            await refresh;
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(page.Profiles[0].NextRun, Is.EqualTo("14:00"));
            Assert.That(queries, Is.EqualTo(page.Profiles.Count));
        }
    }

    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(false, true)]
    public void Планировщик_переносит_старую_задачу_в_фоне_только_если_профили_не_изменились(bool addProfile, bool fails)
    {
        var dispatcher = _window.Dispatcher;
        var onDispatcher = false;
        using var release = new ManualResetEventSlim();
        var scheduler = new FakeScheduleRunner
        {
            OnQuery = name =>
            {
                onDispatcher |= dispatcher.CheckAccess();
                if (!onDispatcher && name == SyncScheduler.LegacyTaskName)
                {
                    release.Wait();
                }

                return new()
                {
                    Exists = true,
                };
            },
            OnCall = _ => onDispatcher |= dispatcher.CheckAccess(),
            Fails = _ => fails,
        };

        var page = ActivatorUtilities.CreateInstance<ScheduleViewModel>(_services, new MemorySettings(), scheduler);
        page.HistoryDirectory = _fixture.Root;
        VisualTestHost.Run(async () =>
        {
            var refresh = page.RefreshAsync();
            try
            {
                if (addProfile)
                {
                    page.AddProfileCommand.Execute(null);
                }
            }
            finally
            {
                release.Set();
            }

            await refresh;
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(onDispatcher, Is.False);
            Assert.That(page.Profiles.Single().IsEditing, Is.EqualTo(addProfile));
            Assert.That(scheduler.Removed, Is.EqualTo(addProfile || fails ? Array.Empty<string>() : [SyncScheduler.LegacyTaskName]));
            Assert.That(scheduler.Applied.Count, Is.EqualTo(addProfile ? 0 : 1));
        }
    }

    [Test]
    public void Расписание_создаёт_видимые_карточки_и_сохраняет_правки_при_прокрутке()
    {
        var settings = ProfileSettings();
        var scheduler = new FakeScheduleRunner();
        var page = ActivatorUtilities.CreateInstance<ScheduleViewModel>(_services, settings, scheduler);
        var view = new ScheduleView();
        using var host = VisualTestHost.Show(
            new()
            {
                Content = view,
            },
            1060,
            730);

        host.Settle();
        view.DataContext = page;
        host.Settle();
        Assert.That(_sink.Errors, Is.Empty, "При загрузке профилей");

        var viewer = Descendant<ScrollViewer>(view)!;
        var first = page.Profiles[0];
        var cards = Descendants<ScheduleProfileCard>(view).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cards.Count, Is.Positive.And.LessThan(page.Profiles.Count));
            Assert.That(Descendants<TextBox>(cards[0]), Is.Empty);
        }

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
    public void Сохранение_профиля_не_запускает_планировщик_в_потоке_окна()
    {
        var dispatcher = _window.Dispatcher;
        bool? onDispatcher = null;
        var scheduler = new FakeScheduleRunner
        {
            OnCall = _ => onDispatcher = dispatcher.CheckAccess(),
        };

        var page = ActivatorUtilities.CreateInstance<ScheduleViewModel>(_services, ProfileSettings(), scheduler);
        var first = page.Profiles[0];
        first.EditCommand.Execute(null);

        VisualTestHost.Run(() => first.SaveCommand.ExecuteAsync(null));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(onDispatcher, Is.False);
            Assert.That(scheduler.Applied.Single().TaskName, Is.EqualTo(first.TaskName));
        }
    }

    private static ISettingsStore ProfileSettings()
    {
        ISettingsStore settings = new MemorySettings();
        SyncProfileStore.Save(
            settings,
            Enumerable.Range(1, 60)
                .Select(index => new SyncProfile
                {
                    Id = $"{index:X8}",
                    Name = $"Проект {index:D2}",
                    Left = $@"C:\left\{index}",
                    Right = $@"D:\right\{index}",
                }));

        return settings;
    }
}
