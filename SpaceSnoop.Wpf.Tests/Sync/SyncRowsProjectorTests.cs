using KeepShell.Bootstrap;
using KeepShell.Services.Platform;
using KeepShell.Testing;
using SpaceSnoop.Core;
using SpaceSnoop.Core.Domain;
using SpaceSnoop.Wpf.ViewModels.Sync;
using System.Collections;

namespace SpaceSnoop.Wpf.Tests;

[TestFixture]
public class SyncRowsProjectorTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void Доступ_по_индексу_создаёт_только_запрошенную_строку_и_сохраняет_её_до_смены_списка(bool flat)
    {
        var root = BuildRoot();
        var request = new SyncRowsRequest
        {
            Result = Comparison(root),
            FlatView = flat,
            Outcomes = new()
            {
                [root.SubDirectories[1].Files[0]] = SyncOutcome.Applied,
            },
        };

        var rows = BuildRows(request);
        var list = (IList)rows;
        Assert.That(rows.RealizedCount, Is.Zero);
        var last = rows[^1];
        rows.RefreshSubtreeActions();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(last.Name, Is.EqualTo("main.cs"));
            Assert.That(last.Outcome, Is.EqualTo(SyncOutcome.Applied));
            Assert.That(list.IndexOf(last), Is.EqualTo(list.Count - 1));
            Assert.That(list[list.Count - 1], Is.SameAs(last));
            Assert.That(rows.RealizedCount, Is.EqualTo(1));
        }

        rows.Replace(null, []);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.Contains(last), Is.False);
            Assert.That(rows, Is.Empty);
            Assert.That(rows.RealizedCount, Is.Zero);
        }
    }

    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public async Task Запоздалый_результат_не_подменяет_новый_поиск_и_не_возвращает_очищенные_строки(bool clear, bool repeat)
    {
        var dispatcher = new DelayedPublication
        {
            Hold = !repeat,
        };

        var vm = CreateRows(dispatcher);

        if (repeat)
        {
            vm.Update(Comparison(BuildRoot()), []);
            await vm.PendingRebuild;
            vm.SelectedRow = vm.Rows[0];
            dispatcher.Hold = true;
        }

        var published = new List<string>();
        vm.Rows.CollectionChanged += (_, _) =>
        {
            if (!vm.Rows.IsAwaitingReplacement)
            {
                published.Add(string.Join('|', vm.Rows.Select(Label)));
            }
        };

        vm.Update(Comparison(BuildRoot()), []);
        var publishFirst = await dispatcher.First.Task;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(vm.Rows.IsAwaitingReplacement, Is.EqualTo(repeat));
            Assert.That(vm.Rows, Is.Empty);
            Assert.That(vm.SelectedRow, Is.Null);
        }

        vm.SearchText = "report";
        vm.FlatView = true;
        vm.SearchText = "main";

        if (clear)
        {
            vm.Update(null, []);
        }

        publishFirst();
        await vm.PendingRebuild;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                published,
                Is.EqualTo(
                    new[]
                    {
                        clear ? string.Empty : "src/main.cs",
                    }));

            Assert.That(vm.HasResult, Is.EqualTo(!clear));
            Assert.That(vm.Rows.IsAwaitingReplacement, Is.False);
        }
    }

    [Test]
    public async Task Ошибка_повторного_построения_не_оставляет_старые_строки_и_не_мешает_повтору()
    {
        var vm = CreateRows(new FakeUiDispatcher());
        vm.HideApplied = true;
        var comparison = Comparison(BuildRoot());
        vm.Update(comparison, []);
        await vm.PendingRebuild;
        var previous = vm.Rows[0];
        vm.SelectedRow = previous;
        var error = new InvalidOperationException();
        var keys = EqualityComparer<object>.Create(ReferenceEquals, key => key == previous ? 0 : throw error);
        var outcomes = new Dictionary<object, SyncOutcome>(keys)
        {
            [previous] = SyncOutcome.Applied,
        };

        Exception? reported = null;
        vm.RebuildFailed += ex => reported = ex;

        vm.Update(comparison, outcomes);
        await vm.PendingRebuild;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(reported, Is.SameAs(error));
            Assert.That(vm.Rows, Is.Empty);
            Assert.That(vm.SelectedRow, Is.Null);
            Assert.That(vm.Rows.IsAwaitingReplacement, Is.False);
        }

        vm.Update(comparison, []);
        await vm.PendingRebuild;
        Assert.That(vm.Rows[0], Is.Not.SameAs(previous));
    }

    [Test]
    public async Task Переход_из_плоского_вида_в_дерево_считает_размеры_текущего_сравнения_до_сортировки()
    {
        var vm = CreateRows(new FakeUiDispatcher());
        vm.FlatView = true;
        vm.RowSort = SyncSortField.Size;
        vm.RowSortDescending = false;

        foreach (var size in new[]
        {
            70, 10,
        })
        {
            var root = Dir("", ComparisonStatus.Modified);
            var a = File("a.txt", "a/a.txt", ComparisonStatus.LeftOnly);
            var b = File("b.txt", "b/b.txt", ComparisonStatus.LeftOnly);
            a.LeftSize = size;
            b.LeftSize = 40;
            root.SubDirectories.Add(Dir("a", ComparisonStatus.LeftOnly, a));
            root.SubDirectories.Add(Dir("b", ComparisonStatus.LeftOnly, b));
            vm.Update(Comparison(root), [], true);
            await vm.PendingRebuild;
            Assert.That(vm.Rows.Any(row => row.IsDirectory), Is.False);

            vm.FlatView = false;
            await vm.PendingRebuild;
            var expected = size > 40
                ? new[]
                {
                    "b", "a",
                }
                : new[]
                {
                    "a", "b",
                };

            using (Assert.EnterMultipleScope())
            {
                Assert.That(vm.Rows.Select(row => row.Name), Is.EqualTo(expected));
                Assert.That(vm.Rows.Single(row => row.Name == "a").LeftSizeText, Is.EqualTo(SizeFormatter.Format(size)));
            }

            vm.FlatView = true;
            await vm.PendingRebuild;
        }
    }

    [Test]
    public void Плоский_вид_даёт_файлы_путями_а_дерево_каталоги_и_вложенные_строки()
    {
        var root = BuildRoot();

        var flat = Project(
            new()
            {
                Result = Comparison(root),
                FlatView = true,
            });

        var tree = Project(
            new()
            {
                Result = Comparison(root),
            });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                flat,
                Is.EqualTo(
                    new[]
                    {
                        "docs/report.txt", "src/main.cs",
                    }));

            Assert.That(
                tree,
                Is.EqualTo(
                    new[]
                    {
                        "docs", "report.txt", "src", "main.cs",
                    }));
        }
    }

    [Test]
    public async Task Повторный_поиск_без_совпадений_не_сбрасывает_пустой_список()
    {
        var vm = CreateRows(new FakeUiDispatcher());
        vm.Update(Comparison(BuildRoot()), []);
        await vm.PendingRebuild;
        var counts = new List<int>();
        vm.Rows.CollectionChanged += (_, _) => counts.Add(vm.Rows.Count);

        vm.SearchText = "unmatched-1";
        await vm.PendingRebuild;
        vm.SearchText = "unmatched-2";
        await vm.PendingRebuild;
        vm.SearchText = "main";
        await vm.PendingRebuild;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                counts,
                Is.EqualTo(
                    new[]
                    {
                        0, vm.Rows.Count,
                    }));

            Assert.That(vm.Rows.Count, Is.Positive);
        }
    }

    [Test]
    public void Подписи_сохраняют_размер_каталога_и_пропуски_отсутствующей_стороны()
    {
        var modified = new DateTime(2026, 1, 2, 3, 4, 5);
        var child = File("a", "docs/a", ComparisonStatus.LeftOnly);
        child.LeftSize = 42;
        child.LeftModified = modified;
        var sub = Dir("docs", ComparisonStatus.LeftOnly, child);
        sub.LeftModified = modified;
        var root = Dir("", ComparisonStatus.Modified);
        root.SubDirectories.Add(sub);
        var rows = BuildRows(
            new()
            {
                Result = Comparison(root),
                DirSizeCache = SyncRowsProjector.BuildDirSizeCache(root),
            });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rows, Has.Count.EqualTo(2));
            Assert.That(rows.Select(row => row.LeftSizeText), Is.All.EqualTo(SizeFormatter.Format(42)));
            Assert.That(rows.Select(row => row.RightSizeText), Is.All.Empty);
            Assert.That(rows.Select(row => row.LeftModifiedText), Is.All.EqualTo("2026-01-02 03:04:05"));
            Assert.That(rows.Select(row => row.RightModifiedText), Is.All.Empty);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Поиск_и_смена_вида_не_меняют_выборочно_раскрытые_ветки(bool collapseAll)
    {
        var root = BuildRoot();
        var docs = root.SubDirectories[0];
        var nested = Dir("archive", ComparisonStatus.LeftOnly, File("old.txt", "docs/archive/old.txt", ComparisonStatus.LeftOnly));
        docs.SubDirectories.Add(nested);
        var vm = CreateRows(new FakeUiDispatcher());
        vm.Update(Comparison(root), [], collapseAll);
        await vm.PendingRebuild;

        bool Has(string name)
        {
            return vm.Rows.Any(item => item.Name == name);
        }

        Assert.That(Has("old.txt"), Is.EqualTo(!collapseAll));
        vm.CollapseSubtree(docs);
        await vm.PendingRebuild;
        vm.ToggleExpand(docs);
        await vm.PendingRebuild;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Has("archive"), Is.True);
            Assert.That(Has("old.txt"), Is.False);
            Assert.That(Has("main.cs"), Is.EqualTo(!collapseAll));
        }

        vm.SearchText = "old";
        await vm.PendingRebuild;
        Assert.That(Has("old.txt"), Is.True);
        vm.SearchText = "";
        vm.FlatView = true;
        await vm.PendingRebuild;
        Assert.That(Has("old.txt"), Is.True);
        vm.FlatView = false;
        await vm.PendingRebuild;
        Assert.That(Has("old.txt"), Is.False);

        vm.ExpandSubtree(docs);
        await vm.PendingRebuild;
        Assert.That(Has("old.txt"), Is.True);
        vm.CollapseAll();
        await vm.PendingRebuild;
        Assert.That(Has("archive"), Is.False);
        vm.ExpandAll();
        await vm.PendingRebuild;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Has("old.txt"), Is.True);
            Assert.That(Has("main.cs"), Is.True);
        }
    }

    [TestCase(false, ExpectedResult = "src|main.cs")]
    [TestCase(true, ExpectedResult = "src/main.cs")]
    public string Поиск_оставляет_совпавшие_файлы_и_ветку_до_них(bool flat)
    {
        var root = BuildRoot();

        return Joined(
            new()
            {
                Result = Comparison(root),
                FlatView = flat,
                SearchText = " main ",
            });
    }

    [Test]
    public void Свёрнутый_каталог_остаётся_строкой_но_прячет_содержимое()
    {
        var root = BuildRoot();
        var docs = root.SubDirectories[0];

        var rows = BuildRows(
            new()
            {
                Result = Comparison(root),
                ExpansionOverrides = [docs],
            });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                rows.Select(Label),
                Is.EqualTo(
                    new[]
                    {
                        "docs", "src", "main.cs",
                    }));

            Assert.That(rows[0].IsExpanded, Is.False);
        }
    }

    [TestCase(true, ExpectedResult = "docs/report.txt|src/main.cs|Служебные файлы (1)|bin (1)|bin/app.dll")]
    [TestCase(false, ExpectedResult = "docs/report.txt|src/main.cs|Служебные файлы (1)")]
    public string Служебные_каталоги_уходят_в_группу_с_заголовком(bool groupExpanded)
    {
        var root = BuildRoot();
        root.SubDirectories.Add(Dir("bin", ComparisonStatus.Modified, File("app.dll", "bin/app.dll", ComparisonStatus.LeftOnly)));

        return Joined(
            new()
            {
                Result = Comparison(root),
                FlatView = true,
                GroupFolders = "bin,obj",
                GitGroupExpanded = groupExpanded,
            });
    }

    [TestCase(false, false, ExpectedResult = "docs/report.txt|src/main.cs")]
    [TestCase(true, false, ExpectedResult = "docs/report.txt|docs/same.txt|readme.md|src/main.cs")]
    [TestCase(false, true, ExpectedResult = "src/main.cs")]
    [TestCase(true, true, ExpectedResult = "docs/same.txt|readme.md|src/main.cs")]
    public string Фильтры_показа_решают_состав_плоского_списка(bool showIdentical, bool hideApplied)
    {
        var root = BuildRoot();
        var applied = root.SubDirectories[0].Files[0];

        return Joined(
            new()
            {
                Result = Comparison(root),
                FlatView = true,
                ShowIdentical = showIdentical,
                HideApplied = hideApplied,
                Outcomes = new()
                {
                    [applied] = SyncOutcome.Applied,
                },
            });
    }

    [Test]
    public async Task Щелчок_по_столбцу_сразу_показывает_итоговый_порядок()
    {
        var root = Dir("", ComparisonStatus.Modified);
        root.Files.Add(
            new("a", "a")
            {
                Status = ComparisonStatus.LeftOnly,
                LeftSize = 1,
            });

        root.Files.Add(
            new("b", "b")
            {
                Status = ComparisonStatus.RightOnly,
                RightSize = 2,
            });

        var vm = CreateRows(new FakeUiDispatcher());
        vm.RowSort = SyncSortField.Path;

        vm.Update(Comparison(root), []);
        await vm.PendingRebuild;
        var orders = new List<string>();
        vm.Rows.CollectionChanged += (_, _) => orders.Add(string.Concat(vm.Rows.Select(row => row.Name)));
        vm.SortByColumnCommand.Execute(SyncSortField.Size);
        await vm.PendingRebuild;
        vm.SortByColumnCommand.Execute(SyncSortField.Path);
        await vm.PendingRebuild;
        vm.SortByColumnCommand.Execute(SyncSortField.Path);
        await vm.PendingRebuild;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                orders,
                Is.EqualTo(
                    new[]
                    {
                        "ba", "ab", "ba",
                    }));

            Assert.That(vm.SortByPath, Is.True);
            Assert.That(vm.RowSortDescending, Is.True);
        }
    }

    private static SyncRowsViewModel CreateRows(IUiDispatcher dispatcher)
    {
        ISettingsStore settings = new MemorySettings();
        return new(settings, new(settings), new(settings), _ => Task.CompletedTask, _ => { }, dispatcher);
    }

    private static DirectoryComparison BuildRoot()
    {
        var root = Dir("", ComparisonStatus.Modified, File("readme.md", "readme.md", ComparisonStatus.Identical));

        root.SubDirectories.Add(
            Dir(
                "docs",
                ComparisonStatus.Modified,
                File("report.txt", "docs/report.txt", ComparisonStatus.Modified),
                File("same.txt", "docs/same.txt", ComparisonStatus.Identical)));

        root.SubDirectories.Add(Dir("src", ComparisonStatus.Modified, File("main.cs", "src/main.cs", ComparisonStatus.LeftOnly)));

        return root;
    }

    private static ComparisonResult Comparison(DirectoryComparison root)
    {
        return new(@"C:\left", @"C:\right", root);
    }

    private static DirectoryComparison Dir(string name, ComparisonStatus status, params FileComparison[] files)
    {
        var dir = new DirectoryComparison(name, name)
        {
            Status = status,
        };

        dir.Files.AddRange(files);
        return dir;
    }

    private static FileComparison File(string name, string relativePath, ComparisonStatus status)
    {
        return new(name, relativePath)
        {
            Status = status,
        };
    }

    private static SyncRowList BuildRows(SyncRowsRequest request)
    {
        var host = new RowHost();
        var rows = new SyncRowList(host);
        var (prepared, items) = SyncRowsProjector.Build(request, host);
        rows.Replace(prepared, items);
        return rows;
    }

    private static string[] Project(SyncRowsRequest request)
    {
        return BuildRows(request).Select(Label).ToArray();
    }

    private static string Joined(SyncRowsRequest request)
    {
        return string.Join('|', Project(request));
    }

    private static string Label(SyncNodeViewModel row)
    {
        return row.IsGroupHeader ? row.GroupHeaderText : row.DisplayName;
    }

    private sealed class DelayedPublication : IUiDispatcher
    {
        public bool Hold { get; set; }

        public TaskCompletionSource<Action> First { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool HasAccess => false;

        public void Invoke(Action action)
        {
            if (!Hold || !First.TrySetResult(action))
            {
                action();
            }
        }

        public IUiTimer CreateTimer(TimeSpan interval, Action tick)
        {
            return new FakeUiTimer(interval, tick);
        }
    }

    private sealed class RowHost : ISyncRowHost
    {
        public bool BlankAbsent => false;

        public bool CanEditPlan => true;

        public bool ChatEnabled => false;

        public void ToggleExpand(DirectoryComparison dir)
        {
        }

        public void ToggleGroup(string? key)
        {
        }

        public void ExpandSubtree(DirectoryComparison dir)
        {
        }

        public void CollapseSubtree(DirectoryComparison dir)
        {
        }

        public void ApplyToSubtree(DirectoryComparison dir, SyncAction action)
        {
        }

        public void NotifyActionsChanged()
        {
        }

        public Task CompareContentAsync(FileComparison file)
        {
            return Task.CompletedTask;
        }

        public void AskAgentAbout(SyncNodeViewModel node)
        {
        }
    }
}
