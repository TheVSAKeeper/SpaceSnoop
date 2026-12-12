using KeepShell.Testing;
using SpaceSnoop.Core.Domain;
using SpaceSnoop.Wpf.Bootstrap;
using SpaceSnoop.Wpf.ViewModels.Scan;
using SpaceSnoop.Wpf.Views.Scan;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Data;

namespace SpaceSnoop.Wpf.Tests;

[TestFixture]
[Apartment(ApartmentState.STA)]
[NonParallelizable]
public class ScanTreemapViewModelTests
{
    private string _tempDir = null!;
    private ScanNodeFactory _factory = null!;
    private FakeShellLauncher _shell = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"SpaceSnoopTreemap_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);

        var settings = new MemorySettings();
        _shell = new();
        _factory = new(new(settings), new(settings), _shell);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, true);
        }
    }

    [Test]
    public void Диктор_перестаёт_видеть_плитки_после_сброса_карты()
    {
        _ = TestApplication.Ensure(AppResources.Sources);
        var (treemap, root) = Arrange();
        treemap.SetRoot(root);
        var view = new TreemapView
        {
            ItemsSource = treemap.TreemapTiles,
        };

        using var host = VisualTestHost.Show(
            new()
            {
                Content = view,
            },
            420,
            260);

        host.Settle();

        var peer = UIElementAutomationPeer.CreatePeerForElement(view);
        Assert.That(peer.GetChildren(), Is.Not.Empty);
        treemap.Reset();
        host.Settle();

        Assert.That(peer.GetChildren(), Is.Empty);
    }

    [Test]
    public void Закрытие_меню_карты_не_отменяет_выбранную_команду()
    {
        _ = TestApplication.Ensure(AppResources.Sources);
        var (treemap, root) = Arrange();
        treemap.SetRoot(root);
        var item = new MenuItem
        {
            Header = "Открыть",
        };

        item.SetBinding(
            MenuItem.CommandProperty,
            new Binding("PlacementTarget.DataContext.OpenInExplorerCommand")
            {
                RelativeSource = new(RelativeSourceMode.FindAncestor, typeof(ContextMenu), 1),
            });

        var menu = new ContextMenu
        {
            Items =
            {
                item,
            },
        };

        var view = new TreemapView
        {
            ItemsSource = treemap.TreemapTiles,
            NodeContextMenu = menu,
        };

        using var host = VisualTestHost.Show(
            new()
            {
                Content = view,
            },
            420,
            260);

        host.Settle();

        var tile = treemap.TreemapTiles.First(static node => node.IsDirectory);
        view.OpenNodeMenu(tile);
        host.Settle();
        var peer = UIElementAutomationPeer.CreatePeerForElement(item);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        host.Settle();

        Assert.That(
            _shell.Opened,
            Is.EqualTo(
                new[]
                {
                    tile.Space!.AbsolutePath,
                }));
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void Карта_освобождает_прошлый_результат_без_повторной_отрисовки(bool showTooltip, bool replaceSource)
    {
        _ = TestApplication.Ensure(AppResources.Sources);
        var view = new TreemapView
        {
            NodeTooltipTemplate = new(),
        };

        using var host = VisualTestHost.Show(
            new()
            {
                Content = view,
            },
            420,
            260);

        var root = ShowAndClearMap(view, host, showTooltip, replaceSource);
        host.Settle();

#pragma warning disable S1215
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using (Assert.EnterMultipleScope())
        {
#pragma warning restore S1215

            Assert.That(root.IsAlive, Is.False);
            Assert.That(view.ShowTooltipForAutomation(new(40, 40)), Is.Null);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Карта_освобождает_цель_меню_при_закрытии_или_смене_данных(bool closeMenu)
    {
        _ = TestApplication.Ensure(AppResources.Sources);
        var (treemap, root) = Arrange();
        treemap.SetRoot(root);
        var menu = new ContextMenu
        {
            Items =
            {
                new MenuItem
                {
                    Header = "Меню",
                },
            },
        };

        var view = new TreemapView
        {
            ItemsSource = treemap.TreemapTiles,
            NodeContextMenu = menu,
        };

        using var host = VisualTestHost.Show(
            new()
            {
                Content = view,
            },
            420,
            260);

        host.Settle();

        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        menu.Closed += (_, _) => closed.TrySetResult();

        var tile = treemap.TreemapTiles[0];
        view.OpenNodeMenu(tile);
        host.Settle();
        var target = (FrameworkElement)menu.PlacementTarget;
        Assert.That(target.DataContext, Is.SameAs(tile));

        if (closeMenu)
        {
            menu.IsOpen = false;
            VisualTestHost.Run(() => closed.Task);
        }
        else
        {
            treemap.Reset();
        }

        host.Settle();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(menu.PlacementTarget, Is.Null);
            Assert.That(target.DataContext, Is.Null);
        }
    }

    [Test]
    public void Корень_карты_даёт_одну_крошку_и_плитки_по_убыванию_веса()
    {
        var (treemap, root) = Arrange();

        treemap.SetRoot(root);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                treemap.TreemapBreadcrumbs.Select(static crumb => crumb.Node.Name),
                Is.EqualTo(
                    new[]
                    {
                        _tempDir,
                    }));

            Assert.That(treemap.TreemapBreadcrumbs[0].ShowSeparator, Is.False);
            Assert.That(
                treemap.TreemapTiles.Select(static tile => tile.Name),
                Is.EqualTo(
                    new[]
                    {
                        "big", "mid", "small", "loose.bin",
                    }));

            Assert.That(treemap.HasTreemapTiles, Is.True);
            Assert.That(treemap.TreemapTruncated, Is.False);
        }
    }

    [Test]
    public void Крошка_обрезает_путь_а_чужой_узел_ничего_не_меняет()
    {
        var (treemap, root) = Arrange();
        treemap.SetRoot(root);

        var big = treemap.TreemapTiles.First(static tile => tile.Name == "big");
        treemap.DrillIntoCommand.Execute(big);
        var deep = treemap.TreemapTiles.First(static tile => tile.Name == "deep");
        treemap.DrillIntoCommand.Execute(deep);
        Assert.That(treemap.TreemapBreadcrumbs, Has.Count.EqualTo(3));

        treemap.DrillToCrumbCommand.Execute(big);
        var outsider = deep.Children[0];
        treemap.DrillToCrumbCommand.Execute(outsider);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(treemap.TreemapRoot, Is.SameAs(big));
            Assert.That(
                treemap.TreemapBreadcrumbs.Select(static crumb => crumb.Node.Name),
                Is.EqualTo(
                    new[]
                    {
                        _tempDir, "big",
                    }));
        }
    }

    [Test]
    public void Плитки_обрезаются_до_предела_а_подпись_называет_остаток()
    {
        const int total = 153;

        var space = new DirectorySpace(_tempDir, null, DateTime.Now, DateTime.Now);

        for (var i = 0; i < total; i++)
        {
            space.AddFile(MakeFile($"tile{i}", i + 1));
        }

        var root = _factory.CreateRoot(space, new());
        var treemap = new ScanTreemapViewModel([root]);

        treemap.SetRoot(root);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(treemap.TreemapTiles, Has.Count.EqualTo(150));
            Assert.That(treemap.TreemapTruncated, Is.True);
            Assert.That(
                treemap.TreemapTruncatedText,
                Is.EqualTo("Показаны крупнейшие 150 из 153"));
        }
    }

    [Test]
    public void Погружаться_некуда_ни_в_пустоту_ни_в_файл_ни_в_бездетный_каталог()
    {
        var (treemap, root) = Arrange();
        treemap.SetRoot(root);

        var file = root.Children.First(static child => !child.IsDirectory);
        var empty = root.Children.First(static child => child.IsDirectory && !child.HasChildren);

        foreach (var target in new[]
        {
            null, file, empty,
        })
        {
            treemap.DrillIntoCommand.Execute(target);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(treemap.TreemapRoot, Is.SameAs(root));
            Assert.That(treemap.TreemapBreadcrumbs, Has.Count.EqualTo(1));
        }
    }

    [Test]
    public void Погружение_добавляет_крошку_с_разделителем_и_сообщает_о_выборе()
    {
        var (treemap, root) = Arrange();
        var drilled = new List<ScanNodeViewModel>();
        treemap.DrilledInto += drilled.Add;

        treemap.SetRoot(root);
        var big = treemap.TreemapTiles.First(static tile => tile.Name == "big");
        treemap.DrillIntoCommand.Execute(big);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(treemap.TreemapRoot, Is.SameAs(big));
            Assert.That(
                treemap.TreemapBreadcrumbs.Select(static crumb => crumb.Node.Name),
                Is.EqualTo(
                    new[]
                    {
                        _tempDir, "big",
                    }));

            Assert.That(treemap.TreemapBreadcrumbs[1].ShowSeparator, Is.True);
            Assert.That(
                drilled,
                Is.EqualTo(
                    new[]
                    {
                        big,
                    }));
        }
    }

    [Test]
    public void Удаление_ветки_поднимает_карту_к_уцелевшему_предку()
    {
        var (treemap, root) = Arrange();
        treemap.SetRoot(root);

        var big = treemap.TreemapTiles.First(static tile => tile.Name == "big");
        treemap.DrillIntoCommand.Execute(big);

        treemap.RefreshAfterDeletion([big.Space!]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(treemap.TreemapRoot, Is.SameAs(root));
            Assert.That(treemap.TreemapBreadcrumbs, Has.Count.EqualTo(1));
        }
    }

    [Test]
    public void Удаление_корня_гасит_карту_когда_дерева_не_осталось()
    {
        var (treemap, root) = Arrange(withRoot: false);
        treemap.SetRoot(root);

        treemap.RefreshAfterDeletion([root.Space!]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(treemap.TreemapRoot, Is.Null);
            Assert.That(treemap.TreemapBreadcrumbs, Is.Empty);
            Assert.That(treemap.TreemapTiles, Is.Empty);
            Assert.That(treemap.HasTreemapTiles, Is.False);
        }
    }

    [Test]
    public void Щелчок_по_строке_крупнейшего_в_инспекторе_раскрывает_родителя_и_выбирает_ребёнка()
    {
        var (_, root) = Arrange();
        root.IsExpanded = false;

        var inspector = new ScanInspectorViewModel(new MemorySettings(), new FakeClipboard());
        var selected = new List<ScanNodeViewModel>();
        inspector.ChildSelected += selected.Add;

        inspector.Show(root);
        var top = inspector.TopChildren.First(static child => child.Name == "big");
        inspector.SelectChildCommand.Execute(top);

        var big = root.Children.First(static child => child.Name == "big");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(root.IsExpanded, Is.True);
            Assert.That(
                selected,
                Is.EqualTo(
                    new[]
                    {
                        big,
                    }));
        }
    }

    [Test]
    public void Экранный_диктор_видит_имя_карты_диска_и_перечень_крупнейших_плиток()
    {
        var (treemap, root) = Arrange();
        treemap.SetRoot(root);

        var view = new TreemapView
        {
            ItemsSource = treemap.TreemapTiles,
        };

        var peer = UIElementAutomationPeer.CreatePeerForElement(view);

        Assert.That(peer, Is.Not.Null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(peer!.GetName(), Is.EqualTo("Карта диска"));
            Assert.That(
                peer.GetHelpText(),
                Is.EqualTo(string.Join("; ", treemap.TreemapTiles.Select(static tile => $"{tile.Name} ({tile.SizeText})"))));

            Assert.That(
                peer.GetChildren()?.Select(static child => child.GetName()),
                Is.EqualTo(treemap.TreemapTiles.Select(static tile => $"{tile.Name} ({tile.SizeText})")));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference ShowAndClearMap(TreemapView view, VisualTestHost host, bool showTooltip, bool replaceSource)
    {
        var (treemap, root) = Arrange();
        treemap.SetRoot(root);
        view.ItemsSource = treemap.TreemapTiles;
        host.Settle();

        if (showTooltip)
        {
            Assert.That(view.ShowTooltipForAutomation(new(40, 40)), Is.Not.Null);
            host.Settle();
            view.HideTooltipForAutomation();
        }

        view.Visibility = Visibility.Collapsed;
        host.Settle();

        if (replaceSource)
        {
            view.ItemsSource = null;
        }
        else
        {
            treemap.Reset();
        }

        return new(root);
    }

    private (ScanTreemapViewModel Treemap, ScanNodeViewModel Root) Arrange(bool withRoot = true)
    {
        var space = new DirectorySpace(_tempDir, null, DateTime.Now, DateTime.Now);
        space.AddFile(MakeFile("loose", 50));

        var big = MakeDir(space, "big", 3000);
        var deep = MakeDir(big, "deep", 1500);
        MakeDir(deep, "leaf", 700);
        MakeDir(space, "mid", 200);
        MakeDir(space, "small", 100);
        MakeDir(space, "empty", 0);

        var root = _factory.CreateRoot(space, new());
        root.EnsureLoaded();

        IReadOnlyList<ScanNodeViewModel> roots = withRoot ? [root] : [];

        return (new(roots), root);
    }

    private DirectorySpace MakeDir(DirectorySpace parent, string name, long size)
    {
        var dir = new DirectorySpace(name, parent, DateTime.Now, DateTime.Now);

        if (size > 0)
        {
            dir.AddFile(MakeFile($"{name}-payload", size));
        }

        parent.Add(dir);
        return dir;
    }

    private FileInfo MakeFile(string name, long size)
    {
        var path = Path.Combine(_tempDir, $"{name}.bin");
        File.WriteAllBytes(path, new byte[size]);

        return new(path);
    }
}
