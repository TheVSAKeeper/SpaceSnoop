using SpaceSnoop.Core.Domain;
using SpaceSnoop.Wpf.ViewModels.Sync;
using System.Collections.Concurrent;

namespace SpaceSnoop.Wpf.Tests;

[NonParallelizable]
public class SyncRecycleProbeTests
{
    private const string Left = @"C:\Left";
    private const string Right = @"D:\Right";

    [TestCase(true)]
    [TestCase(false)]
    public void Отмена_проверки_корзины_на_файлах_останавливает_обход(bool forHint)
    {
        using var source = new CancellationTokenSource();
        var root = new DirectoryComparison("", "");
        for (var index = 0; index < 128; index++)
        {
            var name = $"file-{index}";
            root.Files.Add(
                new(name, name)
                {
                    Action = SyncAction.DeleteRight,
                });
        }

        var calls = 0;
        var previous = SyncPlanNarrative.SupportsRecycleBin;
        SyncPlanNarrative.SupportsRecycleBin = path =>
        {
            if (path != Left && path != Right && Interlocked.Increment(ref calls) == 2)
            {
                source.Cancel();
            }

            return true;
        };

        try
        {
            var result = new ComparisonResult(Left, Right, root);
            var error = Assert.Throws<OperationCanceledException>(() => SyncPlanNarrative.HasNetworkDeleteOrOverwrite(result, false, source.Token, forHint));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(error!.CancellationToken, Is.EqualTo(source.Token));
                Assert.That(calls, Is.LessThan(root.Files.Count));
            }
        }
        finally
        {
            SyncPlanNarrative.SupportsRecycleBin = previous;
        }
    }

    [Test]
    public void План_без_удаления_и_перезаписи_не_обращается_к_диску()
    {
        var root = new DirectoryComparison("", "");
        root.Files.Add(
            new("new", "new")
            {
                Action = SyncAction.CopyToRight,
                Status = ComparisonStatus.LeftOnly,
            });

        var previous = SyncPlanNarrative.SupportsRecycleBin;
        SyncPlanNarrative.SupportsRecycleBin = _ => throw new AssertionException("Неожиданная проверка корзины.");

        try
        {
            Assert.That(SyncPlanNarrative.HasNetworkDeleteOrOverwrite(new(Left, Right, root), true), Is.False);
        }
        finally
        {
            SyncPlanNarrative.SupportsRecycleBin = previous;
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Признак_сетевого_пути_из_последней_проверки_сохраняется(bool directory)
    {
        var root = new DirectoryComparison("", "");
        var target = Path.Combine(Left, "last");

        for (var index = 0; index < 128; index++)
        {
            var name = $"file-{index}";
            root.Files.Add(
                new(name, name)
                {
                    Action = SyncAction.DeleteRight,
                });
        }

        if (directory)
        {
            root.SubDirectories.Add(
                new("last", "last")
                {
                    Action = SyncAction.DeleteLeft,
                });
        }
        else
        {
            root.Files.Add(
                new("last", "last")
                {
                    Action = SyncAction.DeleteLeft,
                });
        }

        var previous = SyncPlanNarrative.SupportsRecycleBin;
        SyncPlanNarrative.SupportsRecycleBin = path => path != target;

        try
        {
            Assert.That(SyncPlanNarrative.HasNetworkDeleteOrOverwrite(new(Left, Right, root), false), Is.True);
        }
        finally
        {
            SyncPlanNarrative.SupportsRecycleBin = previous;
        }
    }

    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    [TestCase(false, true)]
    public void Проверяются_все_нужные_пути_без_повторных_обращений_к_родителю(bool recycleOverwritten, bool cancellable)
    {
        var root = new DirectoryComparison("", "");
        var queries = new ConcurrentBag<string>();
        var expected = new List<string>
        {
            Left,
            Right,
        };

        for (var index = 0; index < 8; index++)
        {
            var name = $"dir-{index}";
            var dir = new DirectoryComparison(name, name)
            {
                Action = SyncAction.DeleteRight,
            };

            root.SubDirectories.Add(dir);
            expected.Add(Path.Combine(Right, name));

            if (recycleOverwritten)
            {
                expected.Add(Path.Combine(Left, name));
            }

            for (var item = 0; item < 20; item++)
            {
                var file = $"entry-{item}";
                var path = Path.Combine(name, file);
                var overwrite = item % 2 == 0;
                dir.Files.Add(
                    new(file, path)
                    {
                        Action = overwrite ? SyncAction.CopyToLeft : SyncAction.DeleteRight,
                        Status = overwrite ? ComparisonStatus.Modified : ComparisonStatus.RightOnly,
                    });

                if (recycleOverwritten || !overwrite)
                {
                    expected.Add(Path.Combine(overwrite ? Left : Right, path));
                }
            }
        }

        using var source = new CancellationTokenSource();
        var previous = SyncPlanNarrative.SupportsRecycleBin;
        SyncPlanNarrative.SupportsRecycleBin = path =>
        {
            queries.Add(path);
            return true;
        };

        try
        {
            var result = new ComparisonResult(Left, Right, root);
            var token = cancellable ? source.Token : CancellationToken.None;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(SyncPlanNarrative.HasNetworkDeleteOrOverwrite(result, recycleOverwritten, token), Is.False);
                Assert.That(queries, Is.EquivalentTo(expected));
            }
        }
        finally
        {
            SyncPlanNarrative.SupportsRecycleBin = previous;
        }
    }
}
