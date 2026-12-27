using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Jobs;
using Perfolizer.Mathematics.OutlierDetection;
using SpaceSnoop.Core;
using SpaceSnoop.Core.Domain;
using SpaceSnoop.Wpf.ViewModels.Dialogs;

namespace SpaceSnoop.Benchmarks;

[CurrentPowerPlan]
[MemoryDiagnoser]
[MedianColumn, MaxColumn]
[Outliers(OutlierMode.DontRemove)]
[InvocationCount(1)]
public class PermanentDeletionBenchmarks
{
    private const string Prefix = "spacesnoop-deletion-benchmark-";
    private static readonly int[] ClusterSizes = [0, 0, 1, 1, 2, 2, 4, 8, 12, 16, 24, 32, 48, 64, 80, 128];
    private static readonly int FilesPerBranch = ClusterSizes.Sum();

    private DirectoryInfo _root = null!;
    private DirectorySpace _scan = null!;

    public enum Layout
    {
        None = 0,
        Empty = 1,
        Sparse = 2,
        Wide = 3,
        Uniform = 4,
        Clustered = 5,
    }

    [Params(Layout.Empty, Layout.Sparse, Layout.Wide, Layout.Uniform, Layout.Clustered)]
    public Layout Tree { get; set; }

    [IterationSetup]
    public void Prepare()
    {
        _root = Directory.CreateTempSubdirectory(Prefix);
        try
        {
            var (files, directories) = Populate();
            _scan = new DiskSpaceCalculator().Calculate(_root);
            if (_scan.TotalFileCount != files || _scan.TotalDirectoryCount != directories)
            {
                throw new InvalidOperationException("Структура тестового дерева не совпала с результатом сканирования.");
            }

            StorageMedia.Detect(_root.FullName);
        }
        catch
        {
            Cleanup();
            throw;
        }
    }

    [IterationCleanup]
    public void Cleanup()
    {
        _root.Refresh();
        if (!_root.Exists)
        {
            return;
        }

        if (_root.Attributes.HasFlag(FileAttributes.ReparsePoint) || !_root.Name.StartsWith(Prefix, StringComparison.Ordinal)
            || _root.Parent?.FullName != Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())))
        {
            throw new IOException("Изменился путь временной папки теста.");
        }

        _root.Delete(true);
    }

    [Benchmark(Baseline = true)]
    public int Normal() => Delete(false);

    [Benchmark]
    public int Fast() => Delete(true);

    private int Delete(bool fast)
    {
        var deletion = new PermanentDeletion(fast, static _ => { }, default);
        deletion.Delete(_root.FullName, _scan);
        if (deletion.Files != _scan.TotalFileCount || Directory.Exists(_root.FullName))
        {
            throw new InvalidOperationException("Тестовое дерево удалено не полностью.");
        }

        return deletion.Files;
    }

    private (int Files, int Directories) Populate()
    {
        var (branches, leaves) = Tree switch
        {
            Layout.Empty => (128, 32),
            Layout.Sparse or Layout.Wide => (32, 32),
            Layout.Uniform or Layout.Clustered => (20, ClusterSizes.Length),
            _ => throw new InvalidOperationException(),
        };
        Random random = new(SyntheticTree.Seed);
        var small = new byte[4096];
        var large = new byte[1024 * 1024];
        random.NextBytes(small);
        random.NextBytes(large);
        var count = 0;
        for (var branch = 0; branch < branches; branch++)
        {
            var path = Path.Join(_root.FullName, $"Resources-{branch:D3}-GameData");
            for (var leaf = 0; leaf < leaves; leaf++)
            {
                var folder = Directory.CreateDirectory(Path.Join(path, $"Codecs-{leaf:D3}-Localizable"));
                var files = FilesPerLeaf(leaf);
                for (var i = 0; i < files; i++)
                {
                    var big = Tree is Layout.Uniform or Layout.Clustered && leaf == leaves - 1 && i == files - 1;
                    var file = Path.Join(folder.FullName, $"data-chunk-{count:D7}-compressed-resource.bundle");
                    File.WriteAllBytes(file, big ? large : small);
                    count++;
                }
            }
        }

        return (count, branches * (leaves + 1));
    }

    private int FilesPerLeaf(int index) => Tree switch
    {
        Layout.Empty => 0,
        Layout.Sparse => index % 4 == 0 ? 1 : 0,
        Layout.Wide => 2,
        Layout.Uniform => FilesPerBranch / ClusterSizes.Length + (index < FilesPerBranch % ClusterSizes.Length ? 1 : 0),
        Layout.Clustered => ClusterSizes[index],
        _ => throw new InvalidOperationException(),
    };
}

[AttributeUsage(AttributeTargets.Class)]
file sealed class CurrentPowerPlanAttribute() : JobMutatorConfigBaseAttribute(Job.Default.DontEnforcePowerPlan());
