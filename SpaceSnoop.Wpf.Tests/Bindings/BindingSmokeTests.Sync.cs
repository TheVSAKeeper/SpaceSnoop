using KeepShell.Testing;
using Microsoft.Extensions.DependencyInjection;
using SpaceSnoop.Core.Domain;
using SpaceSnoop.Wpf.Bootstrap.Schedule;
using SpaceSnoop.Wpf.ViewModels;
using SpaceSnoop.Wpf.ViewModels.Sync;
using SpaceSnoop.Wpf.Views;
using SpaceSnoop.Wpf.Views.Sync;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace SpaceSnoop.Wpf.Tests;

public partial class BindingSmokeTests
{
    [TestCase(1.0, 463)]
    [TestCase(1.6, 448)]
    public void В_узком_окне_доступны_различия_и_возврат_к_параметрам(double scale, double height)
    {
        var preferences = _services.GetRequiredService<ShellPreferences>();
        var oldScale = preferences.FontScale;
        try
        {
            preferences.FontScale = scale;
            var (page, _) = PrepareDiffPage();
            var view = new SyncView { DataContext = page };
            using var host = VisualTestHost.Show(new() { Content = view }, 618, height, keyboardFocus: true);
            host.Settle();
            var list = Descendant<SyncDiffListBox>(view)!;
            var first = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
            var second = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(1);
            Assert.That(list.ActualHeight, Is.Positive);
            Assert.That(second, Is.Not.Null);
            var bounds = second.TransformToAncestor(view).TransformBounds(new(second.RenderSize));
            Assert.That(bounds.Bottom, Is.LessThanOrEqualTo(view.ActualHeight));
            Assert.That(bounds.Bottom, Is.LessThanOrEqualTo(list.TranslatePoint(new(0, list.ActualHeight), view).Y + 1));
            Assert.That(first.Focus(), Is.True);
            first.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(first)!, Environment.TickCount, Key.End)
            {
                RoutedEvent = Keyboard.KeyDownEvent,
            });
            host.Settle();
            var last = page.Rows.Rows[^1];
            Assert.That(list.SelectedItem, Is.SameAs(last));
            var action = last.Action;
            last.CycleActionCommand.Execute(null);
            Assert.That(last.Action, Is.Not.EqualTo(action));

            var settings = (ToggleButton)view.FindName("ParametersToggle");
            Assert.That(settings.IsVisible, Is.True);
            Assert.That(settings.Focus(), Is.True);
            settings.IsChecked = true;
            host.Settle();
            Assert.That(Descendant<SyncEndpointsRow>(view)!.IsVisible, Is.True);
            settings.IsChecked = false;
            host.Settle();
            Assert.That(list.IsVisible, Is.True);
            Assert.That(list.SelectedItem, Is.SameAs(last));
            Assert.That(list.ItemContainerGenerator.ContainerFromItem(last), Is.Not.Null);
            Assert.That(page.Rows.Rows.RealizedCount, Is.LessThan(page.Rows.Rows.Count));
            Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
        }
        finally
        {
            preferences.FontScale = oldScale;
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Готовое_сравнение_не_возвращается_после_смены_пути_или_профиля(bool editPath)
    {
        var page = ActivatorUtilities.CreateInstance<SyncViewModel>(_services, new MemorySettings());
        var profile = new SyncProfile
        {
            Id = "one",
            Left = _fixture.Left,
            Right = _fixture.Right,
        };

        var comparison = new ComparisonResult(profile.Left, profile.Right, DiffRoot("first-"));

        VisualTestHost.Run(async () =>
        {
            page.ApplyProfile(profile, comparison);
            var pending = page.PendingProfile;

            if (editPath)
            {
                page.Setup.RightPath += "2";
            }
            else
            {
                page.ApplyProfile(
                    new()
                    {
                        Id = "two",
                        Left = profile.Left,
                        Right = profile.Right,
                    });
            }

            await pending;
            await page.Rows.PendingRebuild;
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(page.Operations.Result, Is.Null);
            Assert.That(page.Ledger.HasResult, Is.False);
            Assert.That(page.Operations.SyncCommand.CanExecute(null), Is.False);
            Assert.That(page.Rows.Rows, Is.Empty);
        }
    }

    [Test]
    public void Контекстное_меню_сравнения_открывается_для_текущего_файла()
    {
        var page = PrepareDiffPage().Page;
        var panel = new SyncDiffPanel
        {
            DataContext = page,
        };

        using var host = VisualTestHost.Show(
            new()
            {
                Content = panel,
            },
            960,
            480);

        var row = Descendants<ListBoxItem>(panel).First(static item => item.DataContext is SyncNodeViewModel);
        var file = (SyncNodeViewModel)row.DataContext;
        var menu = row.ContextMenu;
        Assert.That(menu, Is.Not.Null);

        try
        {
            menu.PlacementTarget = row;
            menu.IsOpen = true;
            host.Settle();

            var compare = menu.Items.OfType<MenuItem>().Single(item => ReferenceEquals(item.Command, file.CompareContentCommand));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(compare.IsVisible, Is.True);
                Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
            }
        }
        finally
        {
            menu.IsOpen = false;
            menu.ClearValue(ContextMenu.PlacementTargetProperty);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Перенос_профиля_учитывает_последнее_направление_и_действия_строк(bool reverse)
    {
        var page = ActivatorUtilities.CreateInstance<SyncViewModel>(_services, new MemorySettings());
        var profile = new SyncProfile
        {
            Id = "one",
            Left = _fixture.Left,
            Right = _fixture.Right,
        };

        var root = DiffRoot("file-");
        root.Files[0].LeftSize = 42;
        var comparison = new ComparisonResult(profile.Left, profile.Right, root);

        VisualTestHost.Run(async () =>
        {
            page.ApplyProfile(profile, comparison);

            if (reverse)
            {
                page.Setup.SelectedModeIndex = 1;
            }

            await page.PendingProfile;
            await page.Rows.PendingRebuild;
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(page.Operations.Result, Is.SameAs(comparison));
            Assert.That(page.Ledger.LeftOnlyCount, Is.EqualTo(root.Files.Count));
            Assert.That(page.Ledger.HasPlanCopy, Is.EqualTo(!reverse));
            Assert.That(page.Operations.SyncCommand.CanExecute(null), Is.EqualTo(!reverse));
            Assert.That(page.Rows.Rows[0].Action, Is.EqualTo(reverse ? SyncAction.Skip : SyncAction.CopyToRight));
        }
    }

    [Test]
    public void Смена_представления_после_выделения_в_конце_списка_не_создаёт_все_строки()
    {
        var (page, root) = PrepareDiffPage();
        var panel = new SyncDiffPanel
        {
            DataContext = page,
        };

        using var host = VisualTestHost.Show(
            new()
            {
                Content = panel,
            },
            960,
            480);

        host.Settle();
        var rows = page.Rows.Rows;
        var list = Descendants<ListBox>(panel).Single(x => ReferenceEquals(x.ItemsSource, rows));
        list.SelectedIndex = rows.Count - 1;
        list.ScrollIntoView(list.SelectedItem);
        host.Settle();
        Assert.That(list.SelectedItem, Is.SameAs(rows[^1]));

        page.Rows.FlatView = false;
        VisualTestHost.Run(() => page.Rows.PendingRebuild);
        host.Settle();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.SelectedItem, Is.Null);
            Assert.That(rows.Count, Is.EqualTo(root.Files.Count));
            Assert.That(rows.RealizedCount, Is.Positive.And.LessThan(rows.Count));
            Assert.That(Descendants<ListBoxItem>(list), Is.Not.Empty);
            Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Строки_результата_используются_повторно_с_командами_нового_файла(bool repeatComparison)
    {
        var page = PrepareDiffPage().Page;
        var panel = new SyncDiffPanel
        {
            DataContext = page,
        };

        using var host = VisualTestHost.Show(
            new()
            {
                Content = panel,
            },
            960,
            480);

        var rows = page.Rows.Rows;
        var list = Descendants<ListBox>(panel).Single(x => ReferenceEquals(x.ItemsSource, rows));
        var previous = Descendants<ListBoxItem>(list).ToDictionary(static item => item, static item => (SyncNodeViewModel)item.Content);

        Assert.That(previous, Is.Not.Empty);
        var first = previous.Keys.First();
        var menu = first.ContextMenu;
        menu.PlacementTarget = first;
        menu.IsOpen = true;
        host.Settle();

        try
        {
            if (repeatComparison)
            {
                var cleared = false;
                rows.CollectionChanged += (_, _) =>
                {
                    if (rows.Count == 0)
                    {
                        list.UpdateLayout();
                        cleared = list.Items.Count == 0 && !Descendants<ListBoxItem>(list).Any();
                    }
                };

                page.Rows.Update(new(_fixture.Left, _fixture.Right, DiffRoot("next-")), []);
                Assert.That(cleared, Is.True);
            }
            else
            {
                page.Rows.SearchText = "file-09";
            }

            VisualTestHost.Run(() => page.Rows.PendingRebuild);
            host.Settle();

            var visible = Descendants<ListBoxItem>(list).Where(static item => item.IsVisible).ToArray();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(menu.IsOpen, Is.False);
                Assert.That(visible.Any(previous.ContainsKey), Is.True);
                Assert.That(visible, Does.Not.Contain(first));
            }

            var reused = visible.First(previous.ContainsKey);
            var file = (SyncNodeViewModel)reused.DataContext;
            var action = Descendants<Button>(reused).Single(button => ReferenceEquals(button.Command, file.CycleActionCommand));
            var before = previous[reused].Action;
            var current = file.Action;
            action.Command.Execute(action.CommandParameter);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(file.Name, Does.StartWith(repeatComparison ? "next-" : "file-09"));
                Assert.That(file.Action, Is.Not.EqualTo(current));
                Assert.That(previous[reused].Action, Is.EqualTo(before));
                Assert.That(reused.Content, Is.SameAs(file));
                Assert.That(reused.IsSelected, Is.False);
                Assert.That(Descendants<TextBlock>(reused).Any(text => Equals(text.ToolTip, file.DisplayName)), Is.True);
                Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
            }
        }
        finally
        {
            menu.IsOpen = false;
            menu.ClearValue(ContextMenu.PlacementTargetProperty);
        }
    }

    private static DirectoryComparison DiffRoot(string prefix)
    {
        var root = new DirectoryComparison("", "");

        for (var index = 0; index < 1000; index++)
        {
            var name = $"{prefix}{index:D4}";
            root.Files.Add(
                new(name, name)
                {
                    Status = ComparisonStatus.LeftOnly,
                });
        }

        return root;
    }

    private (SyncViewModel Page, DirectoryComparison Root) PrepareDiffPage()
    {
        var page = ActivatorUtilities.CreateInstance<SyncViewModel>(_services, new MemorySettings());
        var root = DiffRoot("file-");
        var result = new ComparisonResult(_fixture.Left, _fixture.Right, root);
        page.Ledger.Update(result, false);
        page.Rows.FlatView = true;
        page.Rows.Update(result, []);
        VisualTestHost.Run(() => page.Rows.PendingRebuild);
        return (page, root);
    }
}
