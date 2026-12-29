using KeepShell.Bootstrap;
using KeepShell.Testing;
using Microsoft.Extensions.DependencyInjection;
using SpaceSnoop.Core;
using SpaceSnoop.Core.Domain;
using SpaceSnoop.Wpf.Bootstrap;
using SpaceSnoop.Wpf.Bootstrap.Storage;
using SpaceSnoop.Wpf.ViewModels;
using SpaceSnoop.Wpf.ViewModels.Cleanup;
using SpaceSnoop.Wpf.ViewModels.Dialogs;
using SpaceSnoop.Wpf.ViewModels.Scan;
using System.Text.Json;

namespace SpaceSnoop.Wpf.Tests;

[TestFixture]
[Apartment(ApartmentState.STA)]
[NonParallelizable]
public class ScanExportTests
{
    private string _root = null!;
    private KeepShellLogging _logging = null!;
    private ServiceProvider _services = null!;
    private FakeFilePicker _picker = null!;
    private NoopDialogs _dialogs = null!;
    private ScanViewModel _scan = null!;
    private ShellViewModel _shell = null!;

    [SetUp]
    public void SetUp()
    {
        _ = TestApplication.Ensure(AppResources.Sources);

        _root = Path.Combine(Path.GetTempPath(), "spacesnoop-scan-export", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "target"));

        ISettingsStore settings = new MemorySettings();
        settings.SetBool(SettingsKeys.UpdateCheckOnStartup, false);

        _logging = KeepShellLogging.Bootstrap(
            new()
            {
                LogsDirectory = Path.Combine(_root, "logs"),
                FileNamePrefix = AppInfo.LogFilePrefix,
            });

        _services = App.ConfigureServices(settings, _logging);
        _picker = new();
        _dialogs = new();
        _scan = ActivatorUtilities.CreateInstance<ScanViewModel>(_services, _dialogs, _picker);
        _shell = ActivatorUtilities.CreateInstance<ShellViewModel>(_services, _scan);
    }

    [TearDown]
    public void TearDown()
    {
        _services?.Dispose();
        _logging?.Dispose();

        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, true);
            }
        }
        catch (IOException exception)
        {
            TestContext.Out.WriteLine($"Не удалось удалить каталог стенда {_root}: {exception.Message}");
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Экспорт_выделенных_папок_берёт_только_их_содержимое_и_параметры_их_скана(bool multiple)
    {
        _dialogs = new(showResult: true);
        _scan = ActivatorUtilities.CreateInstance<ScanViewModel>(_services, _dialogs, _picker);
        var path = Path.Combine(_root, "target");
        var folder = Directory.CreateDirectory(Path.Combine(path, "reports"));
        var nested = Directory.CreateDirectory(Path.Combine(folder.FullName, "archive"));
        await File.WriteAllTextAsync(Path.Combine(nested.FullName, "summary.txt"), "2026");
        await File.WriteAllTextAsync(Path.Combine(path, "private.txt"), "skip");
        var disk = new DiskSpaceCalculator().Calculate(new(path));
        _scan.ApplyScanResult(disk, TimeSpan.Zero, null, ScanNotes.ForTraversal(3));
        var selected = _scan.Roots[0].Children.Single(child => child.IsDirectory);
        var other = new DirectorySpace(Path.Combine(_root, "other"), null, default, default);
        _scan.ApplyScanResult(other, TimeSpan.Zero, null, ScanNotes.ForTraversal(7));
        _scan.SelectSingle(selected);
        if (multiple)
        {
            _scan.ToggleSelection(_scan.Roots[0]);
        }

        _picker.SavePath = Path.Combine(_root, "export.json");
        await _scan.ExportFullScanCommand.ExecuteAsync(null);

        Assert.That(_dialogs.LastErrorMessage, Is.Null);
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(_picker.SavePath));
        var saved = document.RootElement;
        var report = multiple
            ? saved.GetProperty("roots").EnumerateArray().Single(item => item.GetProperty("path").GetString() == folder.FullName)
            : saved;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.GetProperty("schema").GetInt32(), Is.EqualTo(2));
            Assert.That(report.GetProperty("path").GetString(), Is.EqualTo(folder.FullName));
            Assert.That(report.GetProperty("scan").GetProperty("parallelism").GetInt32(), Is.EqualTo(3));
            Assert.That(report.GetProperty("files").EnumerateArray().Single().GetProperty("path").GetString(), Is.EqualTo(@"archive\summary.txt"));
            Assert.That(saved.GetRawText(), Does.Not.Contain("private.txt"));
            Assert.That(_scan.Roots, Has.Count.EqualTo(2));
            Assert.That(_scan.ExportProgressPercent, Is.EqualTo(100));
            if (multiple)
            {
                var second = saved.GetProperty("roots").EnumerateArray().Single(item => item.GetProperty("path").GetString() == other.AbsolutePath);
                Assert.That(second.GetProperty("path").GetString(), Is.EqualTo(other.AbsolutePath));
                Assert.That(second.GetProperty("scan").GetProperty("parallelism").GetInt32(), Is.EqualTo(7));
            }
        }
    }

    [Test]
    public void Выбор_родителя_заменяет_вложенные_папки_а_пустой_выбор_не_сохраняется()
    {
        var root = new DirectorySpace(_root, null, default, default);
        var child = new DirectorySpace("target", root, default, default);
        child.Add(new("nested", child, default, default));
        root.Add(child);
        _scan.ApplyScanResult(root, TimeSpan.Zero, null, ScanNotes.ForTraversal(1));
        var dialog = new ScanExportDialogViewModel(_scan.Roots, []);
        var parent = dialog.Roots.Single();
        var branch = parent.Children.Single()!;
        Assert.That(dialog.TryAccept(), Is.False);
        branch.IsChecked = true;
        branch.IsExpanded = true;
        Assert.That(branch.Children.Single()!.CanSelect, Is.False);
        Assert.That(parent.IsChecked, Is.Null);
        parent.IsChecked = true;
        Assert.That(dialog.SelectedFolders().Single().Root, Is.SameAs(root));
        parent.IsChecked = false;
        Assert.That(dialog.ContinueCommand.CanExecute(null), Is.False);
        Assert.That(branch.CanSelect && branch.IsChecked == false, Is.True);
    }

    [Test]
    public async Task Замена_скана_при_выборе_файла_не_перезаписывает_прежний_файл()
    {
        ArrangeTree();
        var path = Path.Combine(_root, "export.json");
        await File.WriteAllTextAsync(path, "previous");
        _picker.SaveHandler = _ =>
        {
            ArrangeTree();
            return path;
        };
        await _scan.ExportFullScanCommand.ExecuteAsync(null);
        Assert.That(await File.ReadAllTextAsync(path), Is.EqualTo("previous"));
    }

    [Test]
    public async Task Отказ_в_выборе_файла_не_включает_состояние_экспорта()
    {
        ArrangeTree();
        var seenExportingDuringPicker = false;
        var seenExportingChange = false;

        _picker.SaveHandler = _ =>
        {
            seenExportingDuringPicker = _scan.IsExporting || _scan.IsBusy;
            return null;
        };

        _scan.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ScanViewModel.IsExporting))
            {
                seenExportingChange = true;
            }
        };

        await _scan.ExportFullScanCommand.ExecuteAsync(null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(seenExportingDuringPicker, Is.False);
            Assert.That(seenExportingChange, Is.False);
            Assert.That(_scan.IsExporting, Is.False);
            Assert.That(_scan.IsBusy, Is.False);
            Assert.That(_scan.StatusCaption, Is.Null);
            Assert.That(_scan.CancelCommand?.CanExecute(null), Is.False);
            Assert.That(_scan.ExportFullScanCommand.CanExecute(null), Is.True);
        }
    }

    [TestCase(true, TestName = "Отмена через команду статус-бара останавливает экспорт и удерживает навигацию")]
    [TestCase(false, TestName = "Отмена через кнопку оверлея останавливает экспорт и удерживает навигацию")]
    public async Task Отмена_экспорта_защищает_навигацию_целевой_файл_и_убирает_временный(bool viaPageStatus)
    {
        ArrangeTree();
        var targetFile = Path.Combine(_root, "export.json");
        await File.WriteAllTextAsync(targetFile, "existing-content");
        _picker.SavePath = targetFile;

        var changedProperties = new List<string?>();
        var navBlockedDuringExport = false;
        var settingsBlockedDuringExport = false;
        var selectBlockedDuringExport = false;
        var dockerBlockedDuringExport = false;
        var statusDuringExport = string.Empty;

        _scan.PropertyChanged += (_, args) =>
        {
            changedProperties.Add(args.PropertyName);

            if (args.PropertyName == nameof(ScanViewModel.IsExporting) && _scan.IsExporting)
            {
                statusDuringExport = _scan.StatusCaption ?? string.Empty;
                navBlockedDuringExport = !_shell.TryNavigate(SectionKey.Logs) && _shell.Selected?.Key == SectionKey.Scan;
                dockerBlockedDuringExport = !_shell.TryNavigate(SectionKey.Docker);

                _shell.OpenSettingsCommand.Execute(null);
                settingsBlockedDuringExport = _shell.Selected?.Key == SectionKey.Scan;

                var logsItem = _shell.Sections.First(static item => item.Key == SectionKey.Logs);
                _shell.SelectCommand.Execute(logsItem);
                selectBlockedDuringExport = _shell.Selected?.Key == SectionKey.Scan;

                if (viaPageStatus)
                {
                    _scan.CancelCommand!.Execute(null);
                }
                else
                {
                    _scan.CancelFullScanExportCommand.Execute(null);
                }
            }
        };

        await _scan.ExportFullScanCommand.ExecuteAsync(null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(statusDuringExport, Does.StartWith("Сохранение скана:"));
            Assert.That(navBlockedDuringExport, Is.True);
            Assert.That(dockerBlockedDuringExport, Is.True);
            Assert.That(_services.GetRequiredService<CleanupPageViewModel>().IsDockerActive, Is.False);
            Assert.That(settingsBlockedDuringExport, Is.True);
            Assert.That(selectBlockedDuringExport, Is.True);
            Assert.That(changedProperties, Does.Contain(nameof(ScanViewModel.CancelCommand)));
            Assert.That(changedProperties, Does.Contain(nameof(ScanViewModel.IsBusy)));
            Assert.That(changedProperties, Does.Contain(nameof(ScanViewModel.StatusCaption)));
            Assert.That(await File.ReadAllTextAsync(targetFile), Is.EqualTo("existing-content"));
            Assert.That(Directory.GetFiles(_root, "*.tmp"), Is.Empty);
            Assert.That(_scan.IsExporting, Is.False);
            Assert.That(_scan.IsBusy, Is.False);
            Assert.That(_scan.StatusCaption, Is.Null);
            Assert.That(_scan.CancelCommand?.CanExecute(null), Is.False);
            Assert.That(_scan.CancelFullScanExportCommand.CanExecute(null), Is.False);
            Assert.That(_shell.IsNavigationLocked, Is.False);
            Assert.That(_shell.TryNavigate(SectionKey.Logs), Is.True);
        }
    }

    [Test]
    public async Task Ошибка_записи_и_успешный_экспорт_восстанавливают_состояние_и_очищают_временные_файлы()
    {
        ArrangeTree();
        var targetFile = Path.Combine(_root, "export.json");
        _picker.SavePath = targetFile;

        await using (var lockStream = new FileStream(targetFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            await _scan.ExportFullScanCommand.ExecuteAsync(null);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_dialogs.LastErrorMessage, Is.Not.Null.And.Not.Empty);
            Assert.That(Directory.GetFiles(_root, "*.tmp"), Is.Empty);
            Assert.That(_scan.IsExporting, Is.False);
            Assert.That(_scan.IsBusy, Is.False);
            Assert.That(_scan.StatusCaption, Is.Null);
            Assert.That(_shell.IsNavigationLocked, Is.False);
        }

        await _scan.ExportFullScanCommand.ExecuteAsync(null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(File.Exists(targetFile), Is.True);
            Assert.That(new FileInfo(targetFile).Length, Is.GreaterThan(0));
            Assert.That(Directory.GetFiles(_root, "*.tmp"), Is.Empty);
            Assert.That(_scan.IsExporting, Is.False);
            Assert.That(_scan.IsBusy, Is.False);
            Assert.That(_scan.StatusCaption, Is.Null);
            Assert.That(_scan.CancelCommand?.CanExecute(null), Is.False);
        }
    }

    private void ArrangeTree()
    {
        var path = Path.Combine(_root, "target");
        var space = new DirectorySpace(path, null, DateTime.Now, DateTime.Now);
        var filePath = Path.Combine(path, "payload.bin");
        File.WriteAllBytes(filePath, new byte[128]);
        space.AddFile(new(filePath));

        _scan.ApplyScanResult(space, TimeSpan.FromSeconds(1), null, ScanNotes.ForTraversal(1));
    }
}
