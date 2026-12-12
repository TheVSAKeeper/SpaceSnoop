using KeepShell.Testing;
using Microsoft.Extensions.DependencyInjection;
using SpaceSnoop.Core.Domain;
using SpaceSnoop.Wpf.ViewModels.Sync;
using SpaceSnoop.Wpf.Views.Sync;
using System.Windows;
using System.Windows.Controls;

namespace SpaceSnoop.Wpf.Tests;

public partial class BindingSmokeTests
{
    [Test]
    public void Смена_представления_после_выделения_в_конце_списка_не_создаёт_все_строки()
    {
        var page = ActivatorUtilities.CreateInstance<SyncViewModel>(_services, new MemorySettings());
        var root = new DirectoryComparison("", "");

        for (var index = 0; index < 1000; index++)
        {
            var name = $"file-{index:D4}";
            root.Files.Add(new(name, name) { Status = ComparisonStatus.LeftOnly });
        }

        var result = new ComparisonResult(_fixture.Left, _fixture.Right, root);
        page.Ledger.Update(result, false);
        page.Rows.FlatView = true;
        page.Rows.Update(result, [], null);
        VisualTestHost.Run(() => page.Rows.PendingRebuild);

        var panel = new SyncDiffPanel { DataContext = page };
        using var host = VisualTestHost.Show(new Window { Content = panel }, 960, 480);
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
}
