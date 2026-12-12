using KeepShell.Bootstrap;
using KeepShell.Testing;
using SpaceSnoop.Core.Domain;
using SpaceSnoop.Wpf.ViewModels.Sync;

namespace SpaceSnoop.Wpf.Tests;

[TestFixture]
public class SyncSubtreeActionTests
{
    [Test]
    public async Task Сводка_ветки_меняется_только_при_смене_общего_действия()
    {
        var root = new DirectoryComparison("", "");
        var dir = new DirectoryComparison("dir", "dir") { Status = ComparisonStatus.Modified };
        var nested = new DirectoryComparison("sub", @"dir\sub") { Status = ComparisonStatus.Modified };
        root.SubDirectories.Add(dir);
        dir.SubDirectories.Add(nested);
        dir.Files.Add(new("same", @"dir\same") { Status = ComparisonStatus.Identical });
        dir.Files.Add(new("one", @"dir\one") { Status = ComparisonStatus.Modified, Action = SyncAction.Skip });
        nested.Files.Add(new("two", @"dir\sub\two") { Status = ComparisonStatus.Modified, Action = SyncAction.Skip });
        var rows = Rows();
        rows.Update(new("left", "right", root), [], null);
        await rows.PendingRebuild;
        var parent = rows.Rows[0];
        var changes = new List<SyncAction?>();
        parent.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(parent.Action))
            {
                changes.Add(parent.Action);
            }
        };

        Assert.That(parent.Action, Is.EqualTo(SyncAction.Skip));
        var child = rows.Rows.Single(row => row.Name == "two");
        child.CopyToLeftCommand.Execute(null);
        child.CopyToRightCommand.Execute(null);
        child.SkipCommand.Execute(null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(changes, Is.EqualTo(new SyncAction?[] { null, SyncAction.Skip }));
            Assert.That(parent.CanCycle, Is.True);
            Assert.That(rows.Rows[1].Action, Is.EqualTo(SyncAction.Skip));
        }
    }

    [Test]
    public void Встречное_копирование_снимает_удаление_каталога()
    {
        var dir = new DirectoryComparison("orphan", "orphan")
        {
            Status = ComparisonStatus.LeftOnly,
            Action = SyncAction.DeleteLeft,
        };

        dir.Files.Add(
            new("a.txt", "orphan\\a.txt")
            {
                Status = ComparisonStatus.LeftOnly,
            });

        Rows().ApplyToSubtree(dir, SyncAction.CopyToLeft);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(dir.Action, Is.EqualTo(SyncAction.Skip));
            Assert.That(dir.Files[0].Action, Is.EqualTo(SyncAction.CopyToLeft));
        }
    }

    [Test]
    public void Копирование_поддерева_не_назначается_конфликту_вида()
    {
        var dir = Conflict(out var file);

        Rows().ApplyToSubtree(dir, SyncAction.CopyToRight);

        Assert.That(file.Action, Is.EqualTo(SyncAction.Skip));
    }

    [Test]
    public void Пропуск_поддерева_конфликту_вида_назначается()
    {
        var dir = Conflict(out var file);
        file.Action = SyncAction.None;

        Rows().ApplyToSubtree(dir, SyncAction.Skip);

        Assert.That(file.Action, Is.EqualTo(SyncAction.Skip));
    }

    [Test]
    public void Цикл_действий_конфликта_вида_предлагает_только_пропуск()
    {
        var cycle = SyncActionCycles.ForFile(ComparisonStatus.Modified, true, true);

        Assert.That(
            cycle,
            Is.EqualTo(
                new[]
                {
                    SyncAction.Skip,
                }));
    }

    private static DirectoryComparison Conflict(out FileComparison file)
    {
        file = new("config", "config")
        {
            Status = ComparisonStatus.Modified,
            Action = SyncAction.Skip,
            TypeConflict = FileTypeConflict.LeftFileRightDirectory,
        };

        var dir = new DirectoryComparison("root", "");
        dir.Files.Add(file);
        return dir;
    }

    private static SyncRowsViewModel Rows()
    {
        ISettingsStore settings = new MemorySettings();
        return new(
            settings,
            new(settings),
            new(settings),
            _ => Task.CompletedTask,
            _ => { },
            new FakeUiDispatcher());
    }
}
