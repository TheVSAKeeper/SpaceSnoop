using KeepShell.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using SpaceSnoop.Core;
using SpaceSnoop.Core.Domain;
using SpaceSnoop.Core.Duplicates;
using SpaceSnoop.Wpf.ViewModels.Dialogs;
using SpaceSnoop.Wpf.ViewModels.Scan;
using SpaceSnoop.Wpf.Views;
using SpaceSnoop.Wpf.Views.Scan;
using System.Windows.Controls;

namespace SpaceSnoop.Wpf.Tests;

public partial class BindingSmokeTests
{
    [Test]
    public void Дубликаты_прокручиваются_внутри_большой_группы_до_последнего_файла()
    {
        var stamp = new DateTime(2026, 1, 1);
        var root = new DirectorySpace(@"C:\Data", null, stamp, stamp);
        var groups = Enumerable.Range(1, 3)
            .Select(group =>
            {
                var members = Enumerable.Range(1, 200)
                    .Select(index =>
                    {
                        var name = $"file-{group}-{index}.zip";
                        var entry = new ScanEntry(name, 4096, stamp, stamp, FileAttributes.Normal, false);

                        return new DuplicateMember(FileSpace.Create(entry, root), $@"C:\Data\{name}", DuplicateMemberKind.Copy);
                    })
                    .ToArray();

                return new DuplicateGroup(4096, members, members.Length);
            })
            .ToArray();

        var settings = new MemorySettings();
        SpaceBase? marked = null;
        var page = new ScanDuplicatesViewModel(
            new NoopDialogs(),
            new(new(), new FakeUiDispatcher(), NullLogger<DuplicateProgressDialogViewModel>.Instance),
            settings,
            new(settings),
            new(new(), new(settings)),
            () => root,
            (spaces, mark) =>
            {
                marked = mark ? spaces.Single() : null;
                return 1;
            },
            static () => false);

        var panel = new ScanDuplicatesPanel
        {
            DataContext = page,
        };

        using var host = VisualTestHost.Show(
            new()
            {
                Content = panel,
            },
            910,
            740);

        var changes = 0;
        page.Groups.CollectionChanged += (_, _) => changes++;
        page.Apply(new(groups, groups.Sum(group => group.ReclaimableBytes), 600, 0, 0, []));
        host.Settle();
        var scroll = Descendants<ScrollViewer>(panel).Single(viewer => Descendant<CommandToggleButton>(viewer) is not null);
        var viewport = Descendant<ScrollContentPresenter>(scroll)!;

        List<CommandToggleButton> VisibleMarks()
        {
            var buttons = Descendants<CommandToggleButton>(scroll).ToList();
            Assert.That(buttons.Count, Is.LessThan(100));

            return
            [
                .. buttons.Where(button =>
                    {
                        var rect = button.TransformToAncestor(viewport).TransformBounds(new(button.RenderSize));
                        return rect.Top >= -1 && rect.Bottom <= (viewport.ActualHeight + 1);
                    })
                    .OrderBy(button => button.TransformToAncestor(viewport).Transform(new()).Y),
            ];
        }

        var first = VisibleMarks()[0].DataContext;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(changes, Is.EqualTo(1));
            Assert.That(first, Is.SameAs(page.Groups[0].Members[0]));
        }

        scroll.PageDown();
        host.Settle();
        var next = VisibleMarks();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(next[0].DataContext, Is.Not.SameAs(first));
            Assert.That(page.Groups[0].Members, Has.Member(next[^1].DataContext));
        }

        scroll.ScrollToEnd();
        host.Settle();
        var last = VisibleMarks()[^1];
        Assert.That(last.DataContext, Is.SameAs(page.Groups[^1].Members[^1]));
        last.Command!.Execute(null);
        Assert.That(marked, Is.SameAs(groups[^1].Members[^1].Space));

        changes = 0;
        page.RemoveDeleted(groups.Select(group => (SpaceBase)group.Members[0].Space).ToHashSet());
        host.Settle();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(changes, Is.EqualTo(1));
            Assert.That(page.Groups.Select(group => group.Members.Count), Is.All.EqualTo(199));
            Assert.That(_sink.Errors, Is.Empty, () => string.Join(Environment.NewLine, _sink.Errors));
        }
    }
}
