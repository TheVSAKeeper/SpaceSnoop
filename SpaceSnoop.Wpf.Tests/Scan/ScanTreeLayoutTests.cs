using KeepShell.Bootstrap;
using KeepShell.Services.Platform;
using KeepShell.Testing;
using KeepShell.Views.Controls;
using Microsoft.Extensions.DependencyInjection;
using SpaceSnoop.Core.Domain;
using SpaceSnoop.Wpf.Bootstrap;
using SpaceSnoop.Wpf.Bootstrap.Storage;
using SpaceSnoop.Wpf.ViewModels.Scan;
using SpaceSnoop.Wpf.Views;
using SpaceSnoop.Wpf.Views.Scan;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SpaceSnoop.Wpf.Tests;

[TestFixture]
[Apartment(ApartmentState.STA)]
[NonParallelizable]
public class ScanTreeLayoutTests
{
    private string _directory = null!;
    private ServiceProvider _services = null!;
    private KeepShellLogging _logging = null!;
    private VisualTestHost _host = null!;
    private ScanViewModel _scan = null!;
    private ScanNodeFactory _factory = null!;
    private TreeView _tree = null!;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        _ = TestApplication.Ensure(AppResources.Sources);
        _directory = Path.Combine(Path.GetTempPath(), "SpaceSnoopTreeLayout", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        ISettingsStore settings = new MemorySettings();
        settings.SetBool(SettingsKeys.UpdateCheckOnStartup, false);
        AppThemes.Register();
        ThemeManager.Apply(AppThemes.LightKey);
        _logging = KeepShellLogging.Bootstrap(
            new()
            {
                LogsDirectory = Path.Combine(_directory, "logs"),
                FileNamePrefix = AppInfo.LogFilePrefix,
            });

        _services = App.ConfigureServices(settings, _logging);
        _scan = _services.GetRequiredService<ScanViewModel>();
        _factory = _services.GetRequiredService<ScanNodeFactory>();
        var panel = new ScanStructurePanel
        {
            DataContext = _scan,
        };

        _host = VisualTestHost.Show(
            new()
            {
                Content = panel,
            },
            1000,
            700);

        _host.Settle();
        _tree = Descendants<TreeView>(panel).Single();
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _host?.Dispose();
        _services?.Dispose();
        _logging?.Dispose();
        Directory.Delete(_directory, true);
    }

    [SetUp]
    public void SetUp()
    {
        _scan.Roots.Clear();
        _scan.HasResult = true;
        _scan.ViewMode = ScanViewMode.Tree;
        _scan.Marks.RecountMarked();
        _host.Settle();
    }

    [Test]
    public void Меню_корня_убирает_только_его_скан()
    {
        _scan.ApplyScanResult(new(@"C:\", null, default, default), TimeSpan.Zero, null, ScanNotes.ForTraversal(1), null);
        _scan.ApplyScanResult(new(@"C:\Projects", null, default, default), TimeSpan.Zero, null, ScanNotes.ForTraversal(1), null);
        var disk = _scan.Roots[1];
        _scan.SelectSingle(disk);
        _host.Settle();
        var row = (TreeViewItem)_tree.ItemContainerGenerator.ContainerFromItem(disk);
        var menu = row.ContextMenu!;
        menu.PlacementTarget = row;
        menu.IsOpen = true;
        try
        {
            _host.Settle();
            var item = menu.Items.OfType<MenuItem>().Single(entry => entry.Command == _scan.CloseScanCommand);
            Assert.That(item.IsVisible && item.IsEnabled, Is.True);
            Assert.That(item.CommandParameter, Is.SameAs(disk));
            if (TestContext.Parameters.Get("ScanCapture") is { } output)
            {
                ViewCapture.Save(menu, Path.Combine(output, "scan-menu.png"));
            }

            item.Command.Execute(item.CommandParameter);
            Assert.That(_scan.Roots.Single().AbsolutePath, Is.EqualTo(@"C:\Projects"));
        }
        finally
        {
            menu.IsOpen = false;
        }
    }

    [Test]
    public void Полосы_дерева_показывают_долю_папки_а_у_корня_долю_диска()
    {
        var root = new DirectorySpace(_directory, null, DateTime.Today, DateTime.Today);
        foreach (var size in new[] { 680, 230, 55, 35 })
        {
            var path = Path.Combine(_directory, $"share-{size}.bin");
            File.WriteAllBytes(path, new byte[size]);
            root.AddFile(new(path));
        }

        _scan.ApplyScanResult(root, TimeSpan.Zero, null, ScanNotes.ForTraversal(1), new("C:", 10_000, 5_000));
        var node = _scan.Roots.Single();
        _host.Settle();
        var order = _scan.Sort.State.Invert;
        try
        {
            foreach (var invert in new[] { order, !order })
            {
                _scan.Sort.State.Invert = invert;
                node.Resort();
                _host.Settle();
                foreach (var child in node.Children)
                {
                    AssertBar(child, child.Weight / 1_000);
                }

                AssertBar(node, 0.1, true);
            }
        }
        finally
        {
            _scan.Sort.State.Invert = order;
        }

        var largest = node.Children.MaxBy(child => child.Weight)!;
        largest.IgnoreCommand.Execute(null);
        _host.Settle();
        AssertBar(largest, 0);
        AssertBar(node, 0.032, true);
        foreach (var child in node.Children.Where(child => child != largest))
        {
            AssertBar(child, child.Weight / 320);
        }

        var replacement = _factory.CreateRoot(Build(2), new ScanSortState { Field = ScanSortField.Name }, null);
        replacement.IsExpanded = true;
        _scan.Roots[0] = replacement;
        _host.Settle();
        AssertBar(replacement, 1);
    }

    private void AssertBar(ScanNodeViewModel node, double expected, bool ofDrive = false)
    {
        var track = Descendants<Border>(_tree).Single(item => item.Name == "ScanBarTrack" && item.DataContext == node);
        var bar = Descendants<System.Windows.Shapes.Rectangle>(track).Single();
        var percentage = node.IsIgnored ? "–" : ShareFormatter.Format(expected);
        var caption = ofDrive ? $"{percentage} от диска" : percentage;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(track.ActualWidth, Is.Positive);
            Assert.That(bar.ActualWidth, Is.EqualTo(expected * track.ActualWidth).Within(1), node.Name);
            Assert.That(Descendants<TextBlock>(_tree).Any(text => text.DataContext == node && text.IsVisible && text.Text == caption), Is.True, caption);
        }
    }

    [Test]
    public void Быстрые_смены_сортировки_применяют_последний_порядок_к_актуальному_дереву()
    {
        var oldField = _scan.Sort.SelectedOption;
        var oldDirection = _scan.Sort.Invert;
        try
        {
            var root = _factory.CreateRoot(Build(2_000), _scan.Sort.State, null);
            _scan.Roots.Add(root);
            root.IsExpanded = true;
            root.Children.Single().IsExpanded = true;
            _host.Settle();
            var replacement = _factory.CreateRoot(Build(12), _scan.Sort.State, null);
            replacement.IsExpanded = true;
            var branch = replacement.Children.Single();
            branch.IsExpanded = true;
            var thread = Environment.CurrentManagedThreadId;
            var threads = new List<int>();
            branch.Children.CollectionChanged += (_, _) => threads.Add(Environment.CurrentManagedThreadId);
            VisualTestHost.Run(async () =>
            {
                _scan.Sort.SelectedOption = _scan.Sort.Options.Single(option => option.Field == ScanSortField.Name);
                _scan.Roots[0] = replacement;
                _scan.Sort.SelectedOption = _scan.Sort.Options.Single(option => option.Field == ScanSortField.Size);
                _scan.Sort.Invert = false;
                await _scan.PendingSort;
            });

            _host.Settle();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(_scan.Roots.Single(), Is.SameAs(replacement));
                Assert.That(branch.Children.Select(child => child.Weight), Is.Ordered);
                Assert.That(threads, Is.Not.Empty.And.All.EqualTo(thread));
            }
        }
        finally
        {
            _scan.Roots.Clear();
            _scan.Sort.SelectedOption = oldField;
            _scan.Sort.Invert = oldDirection;
            _host.Settle();
        }
    }

    [TestCase(1000)]
    [TestCase(50_000)]
    public void Вложенный_каталог_раскладывает_видимые_строки_и_сохраняет_выбор_при_прокрутке(int count)
    {
        var root = Build(count);
        var sort = new ScanSortState();
        var node = _factory.Create(root, root.TotalSize, root.TotalSize, root, sort);
        _scan.Roots.Add(node);
        node.IsExpanded = true;
        _host.Settle();
        Assert.That(_tree.IsVisible, Is.True);
        var branch = node.Children.Single();
        Assert.That(
            Descendants<TreeViewItem>(_tree).Any(item => item.DataContext is ScanNodeViewModel file && file.Name.StartsWith("sample-", StringComparison.Ordinal)),
            Is.False);

        branch.IsExpanded = true;
        _host.Settle();
        Assert.That(branch.Children, Has.Count.EqualTo(count));
        Assert.That(branch.Children.Select(static child => child.Weight), Is.Ordered.Descending);

        var opened = Descendants<TreeViewItem>(_tree).ToHashSet();
        var containers = new HashSet<TreeViewItem>(opened);
        var scroll = Descendants<ScrollViewer>(_tree).First();
        var row = opened.First(item => ReferenceEquals(item.DataContext, branch.Children[0]));
        var height = row.ActualHeight;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(height, Is.GreaterThan(0));
            Assert.That(scroll.ViewportHeight, Is.GreaterThan(0).And.LessThan(scroll.ExtentHeight));
            Assert.That(VirtualizingPanel.GetScrollUnit(_tree), Is.EqualTo(ScrollUnit.Pixel));
        }

        var budget = ((int)Math.Ceiling(scroll.ViewportHeight / height) * 5) + 16;

        for (var page = 1; page <= 5; page++)
        {
            var previous = scroll.VerticalOffset;
            scroll.ScrollToVerticalOffset((page * scroll.ViewportHeight) + (height / 2));
            _host.Settle();
            Assert.That(scroll.VerticalOffset, Is.GreaterThan(previous));
            var visible = Descendants<TreeViewItem>(_tree)
                .Where(static item => !item.IsExpanded)
                .Select(item => ViewportAudit.VisibleBounds(item, scroll))
                .Where(static bounds => bounds.Height > 0)
                .ToArray();
            Assert.That(visible, Is.Not.Empty);
            Assert.That(visible.All(bounds => bounds.Top >= 0 && bounds.Bottom <= scroll.ActualHeight), Is.True);
            containers.UnionWith(Descendants<TreeViewItem>(_tree));
        }

        scroll.ScrollToEnd();
        _host.Settle();
        var tail = Descendants<TreeViewItem>(_tree).ToList();
        containers.UnionWith(tail);
        var last = branch.Children[^1];
        var selected = tail.Single(item => ReferenceEquals(item.DataContext, last));
        selected.IsSelected = true;
        last.MarkDeletedCommand.Execute(null);
        _host.Settle();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(opened, Has.Count.LessThanOrEqualTo(budget));
            Assert.That(containers, Has.Count.LessThanOrEqualTo(budget));
            Assert.That(_tree.SelectedItem, Is.SameAs(last));
            Assert.That(_scan.SelectedNode, Is.SameAs(last));
            Assert.That(last.IsMarkedDeleted, Is.True);
            Assert.That(_scan.Marks.MarkedCount, Is.EqualTo(1));
        }

        scroll.ScrollToTop();
        _host.Settle();
        scroll.ScrollToEnd();
        _host.Settle();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_tree.SelectedItem, Is.SameAs(last));
            Assert.That(Descendants<TreeViewItem>(_tree).Any(item => ReferenceEquals(item.DataContext, last)), Is.True);
        }

        branch.IsExpanded = false;
        _host.Settle();
        branch.IsExpanded = true;
        _host.Settle();
        Assert.That(branch.Children.Single(child => ReferenceEquals(child.Space, last.Space)).IsMarkedDeleted, Is.True);

        sort.Field = ScanSortField.Name;
        sort.Invert = false;
        node.Resort();
        _host.Settle();
        Assert.That(branch.Children, Has.Count.EqualTo(count));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(branch.Children.Select(static child => child.Name), Is.Ordered);
            Assert.That(branch.Children.Single(child => ReferenceEquals(child.Space, last.Space)).IsMarkedDeleted, Is.True);
        }

        TestContext.Out.WriteLine($"Детей {count}, контейнеров при открытии {opened.Count}, за прокрутку {containers.Count}, бюджет {budget}.");
    }

    [TestCase(12)]
    [TestCase(256)]
    public void Изменение_порядка_на_странице_сохраняет_выбранный_файл_и_пометку(int count)
    {
        var oldDirection = _scan.Sort.Invert;
        try
        {
            var root = Build(count);
            var node = _factory.CreateRoot(root, _scan.Sort.State, null);
            _scan.Roots.Add(node);
            node.IsExpanded = true;
            var branch = node.Children.Single();
            branch.IsExpanded = true;
            _host.Settle();
            var file = branch.Children.TakeWhile(child => child.Space!.TotalSize == branch.Children[0].Space!.TotalSize).Last();
            Descendants<TreeViewItem>(_tree).Single(item => ReferenceEquals(item.DataContext, file)).IsSelected = true;
            file.MarkDeletedCommand.Execute(null);
            var resets = 0;
            branch.Children.CollectionChanged += (_, _) => ++resets;
            VisualTestHost.Run(async () =>
            {
                _scan.Sort.Invert = !oldDirection;
                await _scan.PendingSort;
            });

            _host.Settle();
            Assert.That(_tree.SelectedItem, Is.Null.Or.SameAs(file));
            Descendants<ScrollViewer>(_tree).First().ScrollToEnd();
            _host.Settle();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(resets, Is.EqualTo(1));
                Assert.That(branch.Children[^1], Is.SameAs(file));
                Assert.That(_scan.SelectedNode, Is.SameAs(file));
                Assert.That(
                    _scan.SelectedNodes,
                    Is.EqualTo(
                        new[]
                        {
                            file,
                        }));

                Assert.That(_tree.SelectedItem, Is.SameAs(file));
                Assert.That(file.IsMarkedDeleted, Is.True);
            }
        }
        finally
        {
            _scan.Roots.Clear();
            _scan.Sort.Invert = oldDirection;
            _host.Settle();
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Панели_создаются_при_первом_показе_и_сохраняются_после_выбора_диска(bool showScanProgress)
    {
        using var services = App.ConfigureServices(new MemorySettings(), _logging);
        var scan = services.GetRequiredService<ScanViewModel>();
        var view = new ScanView
        {
            DataContext = scan,
        };

        using var host = VisualTestHost.Show(
            new()
            {
                Content = view,
            },
            1000,
            700);

        host.Settle();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Descendants<ScanTargetPicker>(view).Single().IsVisible, Is.True);
            Assert.That(Descendants<ScanStructurePanel>(view), Is.Empty);
            Assert.That(Descendants<ScanInspectorPanel>(view), Is.Empty);
        }

        if (showScanProgress)
        {
            scan.IsScanning = true;
            host.Settle();
            var scanning = Descendants<ScanStructurePanel>(view).Single();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Descendants<EmptyState>(scanning).Single(state => state.IsVisible).Heading, Is.EqualTo("Обходим каталоги"));
                Assert.That(Descendants<ScanInspectorPanel>(view).Single().IsVisible, Is.True);
            }
        }

        scan.ApplyScanResult(Build(2), TimeSpan.FromSeconds(1), null, ScanNotes.ForTraversal(1), null);
        scan.IsScanning = false;
        host.Settle();
        var structure = Descendants<ScanStructurePanel>(view).Single();
        var inspector = Descendants<ScanInspectorPanel>(view).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(structure.IsVisible && inspector.IsVisible, Is.True);
            Assert.That(inspector.DataContext, Is.SameAs(scan.Inspector));
            Assert.That(scan.Inspector.IsInspectorCollapsed, Is.True);
            Assert.That(Descendants<ScanInspectorDetails>(inspector), Is.Empty);
        }

        var node = scan.Roots.Single();
        var row = Descendants<TreeViewItem>(structure).Single(item => item.DataContext == node);
        row.IsSelected = true;
        host.Settle();
        var details = Descendants<ScanInspectorDetails>(inspector).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(details.IsVisible, Is.True);
            Assert.That(scan.Inspector.Node, Is.SameAs(node));
        }

        scan.OpenPickerCommand.Execute(null);
        host.Settle();
        Assert.That(structure.IsVisible || inspector.IsVisible, Is.False);
        scan.ClosePickerCommand.Execute(null);
        host.Settle();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Descendants<ScanStructurePanel>(view).Single(), Is.SameAs(structure));
            Assert.That(Descendants<ScanInspectorPanel>(view).Single(), Is.SameAs(inspector));
            Assert.That(Descendants<ScanInspectorDetails>(inspector).Single(), Is.SameAs(details));
            Assert.That(row.IsVisible && row.IsSelected && row.IsExpanded, Is.True);
        }
    }

    [Test]
    public void Подготовленная_сортировка_не_возвращает_заменённый_корень_или_изменённое_содержимое()
    {
        var sort = new ScanSortState();
        var root = _factory.CreateRoot(Build(16), sort, null);
        root.IsExpanded = true;
        var branch = root.Children.Single();
        branch.IsExpanded = true;
        sort.Invert = false;
        var order = new ScanTreeOrder([root]);
        order.Sort();

        var replacement = _factory.CreateRoot(Build(4), sort, null);
        Assert.That(order.TryApply([replacement]), Is.False);
        var first = branch.Children[0];
        branch.Children.RemoveAt(0);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(order.TryApply([root]), Is.False);
            Assert.That(branch.Children, Does.Not.Contain(first));
        }

        Assert.That(branch.Children.Select(child => child.Weight), Is.Ordered.Descending);
    }

    [Test]
    public void Программный_переход_между_выделенными_узлами_не_возвращает_промежуточный_выбор_в_модель()
    {
        var root = Build(2);
        var node = _factory.Create(root, root.TotalSize, root.TotalSize, root, new());
        node.EnsureLoaded();
        var branch = node.Children.Single();
        branch.EnsureLoaded();
        var leaf = branch.Children[0];
        var notifications = 0;
        PropertyChangedEventHandler countNotifications = (_, args) =>
        {
            if (args.PropertyName == nameof(ScanNodeViewModel.IsSelected) && ++notifications > 12)
            {
                throw new InvalidOperationException("Выделение узлов рекурсивно изменяет само себя.");
            }
        };

        foreach (var candidate in new[]
        {
            node, leaf,
        })
        {
            candidate.PropertyChanged += countNotifications;
        }

        var selections = new List<ScanNodeViewModel?>();
        PropertyChangedEventHandler recordSelection = (_, args) =>
        {
            if (args.PropertyName == nameof(ScanViewModel.SelectedNode))
            {
                selections.Add(_scan.SelectedNode);
            }
        };

        try
        {
            _scan.HasResult = true;
            _scan.Roots.Add(node);
            node.IsExpanded = true;
            branch.IsExpanded = true;
            _host.Settle();
            Assert.That(Descendants<TreeViewItem>(_tree).Any(item => ReferenceEquals(item.DataContext, leaf)), Is.True);
            _scan.SelectedNode = node;
            _host.Settle();
            notifications = 0;
            _scan.PropertyChanged += recordSelection;

            _scan.SelectedNode = leaf;
            _host.Settle();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(_scan.SelectedNode, Is.SameAs(leaf));
                Assert.That(_tree.SelectedItem, Is.SameAs(leaf));
                Assert.That(node.IsSelected, Is.False);
                Assert.That(leaf.IsSelected, Is.True);
                Assert.That(
                    selections,
                    Is.EqualTo(
                        new[]
                        {
                            leaf,
                        }));

                Assert.That(notifications, Is.EqualTo(2));
            }

            Descendants<TreeViewItem>(_tree)
                .Single(item => ReferenceEquals(item.DataContext, node))
                .SetCurrentValue(TreeViewItem.IsSelectedProperty, true);

            _host.Settle();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(_scan.SelectedNode, Is.SameAs(node));
                Assert.That(leaf.IsSelected, Is.False);
            }

            _scan.SelectedNode = null;
            _host.Settle();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(_tree.SelectedItem, Is.Null);
                Assert.That(node.IsSelected, Is.False);
            }
        }
        finally
        {
            _scan.PropertyChanged -= recordSelection;
            node.PropertyChanged -= countNotifications;
            leaf.PropertyChanged -= countNotifications;
            _scan.SelectedNode = null;
        }
    }

    [Test]
    public void Упорядочение_считывает_имя_каждой_папки_один_раз_и_не_сбрасывает_готовый_порядок()
    {
        var root = new DirectorySpace(_directory, null, DateTime.Today, DateTime.Today);
        var directories = Enumerable.Range(1, 120).Select(index => new CountingDirectory($"папка-{index * 17 % 120:D3}", root)).ToArray();
        foreach (var directory in directories)
        {
            root.Add(directory);
        }

        var sort = new ScanSortState
        {
            Field = ScanSortField.Name,
            Invert = false,
        };

        var node = _factory.CreateRoot(root, sort, null);
        foreach (var directory in directories)
        {
            directory.Reads = 0;
        }

        node.EnsureLoaded();
        Assert.That(directories.Select(directory => directory.Reads), Is.All.EqualTo(1));
        var rows = node.Children.ToArray();
        var changes = 0;
        node.Children.CollectionChanged += (_, _) => ++changes;
        node.Resort();
        Assert.That(changes, Is.Zero);
        sort.Invert = true;
        node.Resort();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(changes, Is.EqualTo(1));
            Assert.That(node.Children, Is.EqualTo(rows.Reverse()));
            Assert.That(directories.Select(directory => directory.Reads), Is.All.EqualTo(3));
        }
    }

    private DirectorySpace Build(int count)
    {
        var stamp = new DateTime(2026, 1, 1);
        var root = new DirectorySpace(_directory, null, stamp, stamp);
        var branch = new DirectorySpace("branch", root, stamp, stamp);
        var samples = Enumerable.Range(0, 16)
            .Select(index =>
            {
                var path = Path.Combine(_directory, $"sample-{index:D2}.bin");
                File.WriteAllBytes(path, new byte[index + 1]);
                return new FileInfo(path);
            })
            .ToArray();

        var files = Enumerable.Range(0, count).Select(index => samples[index % samples.Length]).ToArray();
        branch.AddFiles(files.AsSpan());
        root.Add(branch);
        return root;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);

            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in Descendants<T>(child))
            {
                yield return descendant;
            }
        }
    }

    private sealed class CountingDirectory(string name, DirectorySpace parent)
        : DirectorySpace(name, parent, DateTime.Today, DateTime.Today)
    {
        public int Reads { get; set; }

        public override string Name
        {
            get
            {
                ++Reads;
                return base.Name;
            }
        }
    }
}
