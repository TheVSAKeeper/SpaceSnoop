using KeepShell.Bootstrap;
using KeepShell.Testing;
using MahApps.Metro.IconPacks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SpaceSnoop.Core;
using SpaceSnoop.Core.Domain;
using SpaceSnoop.Core.UseCases;
using SpaceSnoop.Wpf.Bootstrap.Storage;
using SpaceSnoop.Wpf.Mcp;
using SpaceSnoop.Wpf.ViewModels;
using SpaceSnoop.Wpf.ViewModels.Dialogs;
using SpaceSnoop.Wpf.ViewModels.Sync;
using System.Text.Json;

namespace SpaceSnoop.Wpf.Tests;

[TestFixture]
[NonParallelizable]
public class SyncPlanFreshnessTests
{
    private string _root = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "spacesnoop-freshness", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "left"));
        Directory.CreateDirectory(Path.Combine(_root, "right"));
        File.WriteAllText(Path.Combine(_root, "left", "a.txt"), "данные");
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException exception)
        {
            TestContext.Out.WriteLine(exception.Message);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Безвозвратное_удаление_требует_предупреждения_в_показанном_подтверждении(bool warnBeforeConfirmation)
    {
        var left = Path.Combine(_root, "left");
        var right = Path.Combine(_root, "right");
        var target = Path.Combine(right, "extra.txt");
        await File.WriteAllTextAsync(target, "данные");

        var network = warnBeforeConfirmation;

        bool SupportsBin(string path)
        {
            return !network
                || (!string.Equals(path, right, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(path, target, StringComparison.OrdinalIgnoreCase));
        }

        var previousProbe = SyncPlanNarrative.SupportsRecycleBin;
        SyncPlanNarrative.SupportsRecycleBin = SupportsBin;
        try
        {
            var warningShown = false;
            var dialogs = new NoopDialogs(
                show: dialog =>
                {
                    if (dialog is not ConfirmDialogViewModel confirm)
                    {
                        return false;
                    }

                    warningShown = confirm.Warning?.Contains(SyncPlanNarrative.NetworkDeleteWarning, StringComparison.Ordinal) is true;
                    network = true;
                    confirm.ChooseCommand.Execute(confirm.Choices[^1]);
                    return true;
                });

            var page = CreatePage(dialogs, new(NullLogger<SyncEngine>.Instance, SupportsBin));
            var automation = (ISyncAutomation)page;
            automation.LeftPath = left;
            automation.RightPath = right;
            automation.Mode = SyncMode.LeftToRight;
            page.Setup.Mirror = true;
            await automation.CompareFromAutomationAsync(CancellationToken.None);

            await page.Operations.SyncCommand.ExecuteAsync(null);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(warningShown, Is.EqualTo(warnBeforeConfirmation));
                Assert.That(File.Exists(target), Is.EqualTo(!warnBeforeConfirmation));
            }
        }
        finally
        {
            SyncPlanNarrative.SupportsRecycleBin = previousProbe;
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Во_время_копирования_правка_действий_не_меняет_подтверждённый_набор_файлов(bool changeMode)
    {
        var left = Path.Combine(_root, "left");
        var right = Path.Combine(_root, "right");
        await File.WriteAllTextAsync(Path.Combine(left, "b.txt"), "данные");
        await File.WriteAllTextAsync(Path.Combine(left, "c.txt"), "данные");
        Directory.CreateDirectory(Path.Combine(left, "sub"));
        await File.WriteAllTextAsync(Path.Combine(left, "sub", "d.txt"), "данные");

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var logger = new SyncAppliedLogger(() =>
        {
            started.TrySetResult();
            release.Wait();
        });

        var page = CreatePage(sync: new(logger, static _ => true));
        var automation = (ISyncAutomation)page;
        automation.LeftPath = left;
        automation.RightPath = right;
        automation.Mode = SyncMode.LeftToRight;
        await automation.CompareFromAutomationAsync(CancellationToken.None);
        await page.Rows.PendingRebuild;

        var files = page.Operations.Result!.Root.Files;
        var included = page.Rows.Rows.Single(x => x.Name == files[1].Name);
        var excluded = page.Rows.Rows.Single(x => x.Name == files[2].Name);
        var folder = page.Rows.Rows.Single(x => x.Name == "sub");
        excluded.SkipCommand.Execute(null);
        Assert.That(files[2].Action, Is.EqualTo(SyncAction.Skip));

        List<bool> availability = [];
        included.CycleActionCommand.CanExecuteChanged += (_, _) => availability.Add(included.CycleActionCommand.CanExecute(null));
        var running = automation.SyncFromAutomationAsync(CancellationToken.None);

        try
        {
            Assert.That(await Task.WhenAny(started.Task, running), Is.SameAs(started.Task));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(included.SkipCommand.CanExecute(null), Is.False);
                Assert.That(excluded.CopyToRightCommand.CanExecute(null), Is.False);
                Assert.That(folder.DirSkipCommand.CanExecute(null), Is.False);
                Assert.That(page.Setup.CycleModeCommand.CanExecute(null), Is.False);
                Assert.That(folder.ToggleExpandCommand.CanExecute(null), Is.True);
                Assert.That(page.Session.CancelCommand.CanExecute(null), Is.True);
            }

            if (changeMode)
            {
                automation.Mode = SyncMode.RightToLeft;
            }
            else
            {
                included.SkipCommand.Execute(null);
                excluded.CopyToRightCommand.Execute(null);
                folder.DirSkipCommand.Execute(null);
            }
        }
        finally
        {
            release.Set();
            await running;
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                availability,
                Is.EqualTo(
                    new[]
                    {
                        false, true,
                    }));

            Assert.That(page.Setup.CycleModeCommand.CanExecute(null), Is.True);
            Assert.That(
                Directory.EnumerateFiles(right, "*", SearchOption.AllDirectories)
                    .Select(path => Path.GetRelativePath(right, path)),
                Is.EquivalentTo(
                    new[]
                    {
                        files[0].Name, files[1].Name, Path.Combine("sub", "d.txt"),
                    }));
        }
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public async Task Изменение_плана_или_корзины_при_том_же_объёме_отменяет_подтверждение(bool whileMeasuring, bool changeRecycle)
    {
        var left = Path.Combine(_root, "left");
        var right = Path.Combine(_root, "right");
        await File.WriteAllTextAsync(Path.Combine(left, "b.txt"), "другие");
        using var reader = whileMeasuring ? new BlockingVolumeReader(1_000_000) : null;
        ISettingsStore settings = new MemorySettings();
        settings.SetBool(SettingsKeys.SyncRecycleOverwritten, true);
        var shown = false;
        SyncViewModel? page = null;

        void ChangePlan()
        {
            if (changeRecycle)
            {
                settings.SetBool(SettingsKeys.SyncRecycleOverwritten, false);
                return;
            }

            var files = page!.Operations.Result!.Root.Files;
            (files[0].Action, files[1].Action) = (files[1].Action, files[0].Action);
            page.Rows.NotifyActionsChanged();
        }

        page = CreatePage(
            new(
                show: dialog =>
                {
                    if (dialog is not ConfirmDialogViewModel confirm)
                    {
                        return false;
                    }

                    shown = true;
                    if (!whileMeasuring)
                    {
                        ChangePlan();
                    }

                    confirm.ChooseCommand.Execute(confirm.Choices[^1]);
                    return true;
                }),
            settings: settings);

        var automation = (ISyncAutomation)page;
        automation.LeftPath = left;
        automation.RightPath = right;
        automation.Mode = SyncMode.LeftToRight;
        await automation.CompareFromAutomationAsync(CancellationToken.None);
        var comparison = page.Operations.Result!;
        comparison.Root.Files[1].Action = SyncAction.Skip;
        page.Rows.NotifyActionsChanged();
        var original = comparison.CountPlannedActions();

        var syncing = page.Operations.SyncCommand.ExecuteAsync(null);
        if (reader is not null)
        {
            reader.WaitEntered();
            ChangePlan();
            reader.Release();
        }

        await syncing;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(original.NewCopies, Is.EqualTo(1));
            Assert.That(comparison.CountPlannedActions(), Is.EqualTo(original));
            Assert.That(shown, Is.EqualTo(!whileMeasuring));
            Assert.That(Directory.EnumerateFiles(right), Is.Empty);
        }
    }

    [Test]
    public async Task Исполненный_план_повторно_не_запускается()
    {
        var page = await RunSyncAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(page.Operations.PlanFreshness, Is.EqualTo(SyncPlanFreshness.Applied));
            Assert.That(page.Operations.SyncCommand.CanExecute(null), Is.False);
            Assert.That(File.Exists(Path.Combine(_root, "right", "a.txt")), Is.True);
        }

        await Assert.ThrowsAsync<SyncPlanStaleException>(() => ((ISyncAutomation)page).SyncFromAutomationAsync(CancellationToken.None));
    }

    [Test]
    public async Task Новое_сравнение_возвращает_плану_исполнимость()
    {
        var page = await RunSyncAsync();

        await File.WriteAllTextAsync(Path.Combine(_root, "left", "b.txt"), "ещё данные");
        await ((ISyncAutomation)page).CompareFromAutomationAsync(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(page.Operations.PlanFreshness, Is.EqualTo(SyncPlanFreshness.Fresh));
            Assert.That(page.Operations.SyncCommand.CanExecute(null), Is.True);
        }
    }

    [Test]
    public async Task Отмена_сетевого_зеркалирования_сохраняет_частичный_отчёт_и_помечает_план_частичным()
    {
        var left = Path.Combine(_root, "left");
        var right = Path.Combine(_root, "right");
        File.Delete(Path.Combine(left, "a.txt"));
        await File.WriteAllTextAsync(Path.Combine(right, "01.txt"), "payload");
        await File.WriteAllTextAsync(Path.Combine(right, "02.txt"), "payload");
        await File.WriteAllTextAsync(Path.Combine(right, "03.txt"), "payload");

        SyncViewModel? page = null;

        bool SupportsBin(string path)
        {
            if (Path.GetFileName(path) == "02.txt" && !File.Exists(Path.Combine(right, "01.txt")))
            {
                page?.Session.CancelCommand.Execute(null);
            }

            return false;
        }

        var previousProbe = SyncPlanNarrative.SupportsRecycleBin;
        SyncPlanNarrative.SupportsRecycleBin = SupportsBin;

        try
        {
            var dialogs = new NoopDialogs(
                show: dialog =>
                {
                    if (dialog is not ConfirmDialogViewModel confirm)
                    {
                        return false;
                    }

                    confirm.ChooseCommand.Execute(confirm.Choices[^1]);
                    return true;
                });

            page = CreatePage(dialogs, new(NullLogger<SyncEngine>.Instance, SupportsBin));
            var automation = (ISyncAutomation)page;
            automation.LeftPath = left;
            automation.RightPath = right;
            automation.Mode = SyncMode.LeftToRight;
            page.Setup.Mirror = true;

            await automation.CompareFromAutomationAsync(CancellationToken.None);
            await page.Operations.SyncCommand.ExecuteAsync(null);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(page.Session.LastOperationCancelled, Is.True);
                Assert.That(page.Operations.LastReport, Is.Not.Null);
                Assert.That(page.Operations.LastReport!.Cancelled, Is.True);
                Assert.That(page.Operations.LastReport.DeletedCount, Is.EqualTo(1));
                Assert.That(page.Operations.PlanFreshness, Is.EqualTo(SyncPlanFreshness.PartiallyApplied));
                Assert.That(Directory.GetFiles(right), Has.Length.EqualTo(2));
            }
        }
        finally
        {
            SyncPlanNarrative.SupportsRecycleBin = previousProbe;
        }
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task Отмена_сразу_после_последнего_действия_согласует_отчёт_план_и_статус_страницы(bool deleteInsteadOfCopy, bool verify)
    {
        var left = Path.Combine(_root, "left");
        var right = Path.Combine(_root, "right");

        if (deleteInsteadOfCopy)
        {
            File.Delete(Path.Combine(left, "a.txt"));
            await File.WriteAllTextAsync(Path.Combine(right, "last.txt"), "payload");
        }

        SyncViewModel? page = null;
        var previousProbe = SyncPlanNarrative.SupportsRecycleBin;
        SyncPlanNarrative.SupportsRecycleBin = static _ => false;

        try
        {
            var dialogs = new NoopDialogs(
                show: dialog =>
                {
                    if (dialog is not ConfirmDialogViewModel confirm)
                    {
                        return false;
                    }

                    confirm.ChooseCommand.Execute(confirm.Choices[^1]);
                    return true;
                });

            var logger = new SyncAppliedLogger(() => page?.Session.CancelCommand.Execute(null));
            page = CreatePage(dialogs, new(logger, static _ => false));
            var automation = (ISyncAutomation)page;
            automation.LeftPath = left;
            automation.RightPath = right;
            automation.Mode = SyncMode.LeftToRight;
            page.Setup.Mirror = deleteInsteadOfCopy;
            page.Setup.Verify = verify;

            await automation.CompareFromAutomationAsync(CancellationToken.None);
            await page.Operations.SyncCommand.ExecuteAsync(null);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(page.Session.LastOperationCancelled, Is.True);
                Assert.That(page.Operations.LastReport, Is.Not.Null);
                Assert.That(page.Operations.LastReport!.Cancelled, Is.True);
                Assert.That(page.Operations.LastReport.Verified, Is.False);
                Assert.That(page.Operations.LastReport.SuccessCount, Is.EqualTo(1));
                Assert.That(page.Operations.PlanFreshness, Is.EqualTo(SyncPlanFreshness.PartiallyApplied));
                Assert.That(page.Operations.LastVerifyState, Is.EqualTo(verify ? SyncVerifyState.Interrupted : SyncVerifyState.None));
                Assert.That(page.SummaryText, Does.StartWith("Отменено"));
                Assert.That(page.SummaryText, Does.Not.Contain("Готово"));
                Assert.That(page.StatusCaption, Does.StartWith("Отменено"));
                Assert.That(page.StatusCaption, Does.Contain("План исполнен частично (отменён"));
            }
        }
        finally
        {
            SyncPlanNarrative.SupportsRecycleBin = previousProbe;
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task План_сменившийся_за_замер_места_не_доходит_до_подтверждения(bool replaceResult)
    {
        using var reader = new BlockingVolumeReader(1_000_000);
        var compare = new CompareDirectoriesUseCase(NullLogger<DirectoryComparer>.Instance);
        var request = new CompareDirectoriesRequest(Path.Combine(_root, "left"), Path.Combine(_root, "right"), string.Empty, SyncMode.LeftToRight, SyncWinner.Newest, false);
        var result = compare.Execute(request, CancellationToken.None);
        var ledger = new SyncLedgerViewModel(
            new(new MemorySettings(), new NoopDialogs(), NullLogger.Instance),
            () => new(PackIconLucideKind.ArrowRight, "слева направо", false));

        ledger.Update(result, false);

        Assume.That(result.CountPlannedActions().RequiredRightBytes, Is.GreaterThan(0));

        var confirmation = ledger.BuildSyncConfirmationAsync(result, new("Сверить хеши", ConfirmChoiceKind.Secondary));
        reader.WaitEntered();

        if (replaceResult)
        {
            ledger.Update(compare.Execute(request, CancellationToken.None), false);
        }
        else
        {
            result.Root.Files.Single().Action = SyncAction.Skip;
        }

        reader.Release();

        Assert.That(await confirmation, Is.Null);
    }

    [Test]
    public async Task Правка_исключений_во_время_синхронизации_сбрасывает_сравнение_только_по_её_завершении()
    {
        var page = CreatePage();
        var automation = (ISyncAutomation)page;
        automation.LeftPath = Path.Combine(_root, "left");
        automation.RightPath = Path.Combine(_root, "right");
        automation.Mode = SyncMode.LeftToRight;

        await automation.CompareFromAutomationAsync(CancellationToken.None);

        var keptWhileBusy = false;
        page.Session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SyncSessionViewModel.IsBusy) && page.Session.IsBusy)
            {
                page.Setup.Exclusions = "*.txt";
                keptWhileBusy = page.Operations.Result is not null;
            }
        };

        var run = await automation.SyncFromAutomationAsync(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(keptWhileBusy, Is.True);
            Assert.That(run?.Report.SuccessCount, Is.EqualTo(1));
            Assert.That(page.Operations.Result, Is.Null);
        }
    }

    [Test]
    public async Task Правка_исключений_во_время_сравнения_отбрасывает_его_результат()
    {
        var page = CreatePage();
        var automation = (ISyncAutomation)page;
        automation.LeftPath = Path.Combine(_root, "left");
        automation.RightPath = Path.Combine(_root, "right");
        page.Session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SyncSessionViewModel.IsBusy) && page.Session.IsBusy)
            {
                page.Setup.Exclusions = "*.txt";
            }
        };

        await automation.CompareFromAutomationAsync(CancellationToken.None);

        Assert.That(page.Operations.Result, Is.Null);
    }

    [Test]
    public async Task При_смене_режима_список_перестраивается_только_при_смене_статуса()
    {
        var page = CreatePage();
        var root = new DirectoryComparison("root", string.Empty);
        root.Files.Add(
            new("a.txt", "a.txt")
            {
                Status = ComparisonStatus.Modified,
                LeftSize = 10,
                RightSize = 20,
            });

        root.Files.Add(
            new("b.txt", "b.txt")
            {
                Status = ComparisonStatus.RightOnly,
                RightSize = 30,
            });

        page.Operations.AdoptComparison(new("L", "R", root));
        await page.Rows.PendingRebuild;
        var resets = 0;
        page.Rows.Rows.CollectionChanged += (_, _) => resets++;
        var statisticsChanges = 0;
        page.Ledger.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(page.Ledger.ModifiedCount))
            {
                statisticsChanges++;
            }
        };

        var selected = page.Rows.Rows.Single(x => x.Name == "b.txt");
        page.Rows.SelectedRow = selected;

        page.Setup.Mirror = true;
        await page.Rows.PendingRebuild;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(resets, Is.Zero);
            Assert.That(page.Rows.SelectedRow, Is.SameAs(selected));
            Assert.That(selected.Action, Is.EqualTo(SyncAction.DeleteRight));
            Assert.That(page.Ledger.SyncIsDestructive, Is.True);
            Assert.That(statisticsChanges, Is.Zero);
        }

        page.Setup.SelectedModeIndex = 2;
        await page.Rows.PendingRebuild;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(resets, Is.EqualTo(1));
            Assert.That(page.Ledger.ConflictCount, Is.EqualTo(1));
            Assert.That(page.Operations.SyncCommand.CanExecute(null), Is.False);
        }

        page.Operations.ResolveAllSkipCommand.Execute(null);
        await page.Rows.PendingRebuild;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(resets, Is.EqualTo(1));
            Assert.That(page.Operations.HasPending, Is.False);
            Assert.That(page.Operations.SyncCommand.CanExecute(null), Is.True);
            Assert.That(statisticsChanges, Is.EqualTo(1));
        }

        page.Rows.Rows.Single(x => x.Name == "b.txt").SkipCommand.Execute(null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(page.Ledger.SyncIsPrimary, Is.False);
            Assert.That(page.Operations.SyncCommand.CanExecute(null), Is.False);
            Assert.That(statisticsChanges, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Сетевое_удаление_из_автоматизации_возвращает_причину_отказа_без_диалога()
    {
        var left = Path.Combine(_root, "left");
        var right = Path.Combine(_root, "right");
        var target = Path.Combine(right, "extra.txt");
        await File.WriteAllTextAsync(target, "данные");

        var dialogs = new NoopDialogs();
        var sync = new ExecuteSyncUseCase(
            NullLogger<SyncEngine>.Instance,
            path => !string.Equals(path, target, StringComparison.OrdinalIgnoreCase));

        var page = CreatePage(dialogs, sync);
        var automation = (ISyncAutomation)page;
        automation.LeftPath = left;
        automation.RightPath = right;
        automation.Mode = SyncMode.LeftToRight;
        page.Setup.Mirror = true;
        await automation.CompareFromAutomationAsync(CancellationToken.None);

        var failure = await Assert.ThrowsAsync<SyncPlanStaleException>(() => automation.SyncFromAutomationAsync(CancellationToken.None));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(failure!.Message, Does.Contain("корзину Windows"));
            Assert.That(dialogs.LastErrorMessage, Is.Null);
            Assert.That(page.Operations.PlanFreshness, Is.EqualTo(SyncPlanFreshness.Interrupted));
            Assert.That(File.Exists(target), Is.True);
        }
    }

    [Test]
    public async Task Смена_режима_не_возвращает_исполненному_плану_исполнимость()
    {
        var page = await RunSyncAsync();

        page.Operations.ReapplyMode();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(page.Operations.PlanFreshness, Is.EqualTo(SyncPlanFreshness.Applied));
            Assert.That(page.Operations.SyncCommand.CanExecute(null), Is.False);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Смена_сравнения_или_действий_в_диалоге_сохранения_не_портит_старый_файл(bool replaceResult)
    {
        var picker = new FakeFilePicker();
        var dialogs = new NoopDialogs();
        var page = CreatePage(dialogs, picker: picker);
        var root = new DirectoryComparison("root", string.Empty);
        root.Files.Add(
            new("a.txt", "a.txt")
            {
                Status = ComparisonStatus.LeftOnly,
                LeftSize = 10,
            });

        page.Operations.AdoptComparison(new("L", "R", root));
        var destination = Path.Combine(_root, "comparison.json");
        await File.WriteAllTextAsync(destination, "предыдущий отчёт");
        picker.SaveHandler = _ =>
        {
            if (replaceResult)
            {
                page.Operations.ClearComparison();
            }
            else
            {
                root.Files[0].Action = SyncAction.Skip;
                page.Rows.NotifyActionsChanged();
            }

            return destination;
        };

        await page.Export.ExportComparisonCommand.ExecuteAsync(null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await File.ReadAllTextAsync(destination), Is.EqualTo("предыдущий отчёт"));
            Assert.That(dialogs.LastErrorMessage, Is.Null);
            Assert.That(Directory.EnumerateFiles(_root, "*.tmp"), Is.Empty);
        }
    }

    [Test]
    public async Task Хеширование_не_возвращает_исполненному_плану_исполнимость()
    {
        var page = await RunSyncAsync();

        await page.Operations.HashCommand.ExecuteAsync(null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(page.Operations.PlanFreshness, Is.EqualTo(SyncPlanFreshness.Applied));
            Assert.That(page.Operations.SyncCommand.CanExecute(null), Is.False);
        }
    }

    [Test]
    public async Task Экспорт_сравнения_заменяет_файл_только_после_успешной_записи()
    {
        var destination = Path.Combine(_root, "comparison.json");
        var dialogs = new NoopDialogs();
        var page = CreatePage(
            dialogs,
            picker: new()
            {
                SavePath = destination,
            });

        var root = new DirectoryComparison("root", string.Empty);
        root.Files.Add(
            new("отчёт.txt", "отчёт.txt")
            {
                Status = ComparisonStatus.LeftOnly,
                LeftSize = 10,
            });

        page.Operations.AdoptComparison(new("L", "R", root));
        await File.WriteAllTextAsync(destination, "предыдущий отчёт");

        await using (var locked = File.Open(destination, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await page.Export.ExportComparisonCommand.ExecuteAsync(null);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(dialogs.LastErrorMessage, Is.Not.Empty);
            Assert.That(await File.ReadAllTextAsync(destination), Is.EqualTo("предыдущий отчёт"));
            Assert.That(Directory.EnumerateFiles(_root, "*.tmp"), Is.Empty);
        }

        await page.Export.ExportComparisonCommand.ExecuteAsync(null);

        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(destination));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.RootElement.GetProperty("entries")[0].GetProperty("path").GetString(), Is.EqualTo("отчёт.txt"));
            Assert.That(Directory.EnumerateFiles(_root, "*.tmp"), Is.Empty);
        }
    }

    private async Task<SyncViewModel> RunSyncAsync()
    {
        var page = CreatePage();
        var automation = (ISyncAutomation)page;
        automation.LeftPath = Path.Combine(_root, "left");
        automation.RightPath = Path.Combine(_root, "right");
        automation.Mode = SyncMode.LeftToRight;

        await automation.CompareFromAutomationAsync(CancellationToken.None);

        Assert.That(page.Operations.SyncCommand.CanExecute(null), Is.True);

        await automation.SyncFromAutomationAsync(CancellationToken.None);

        return page;
    }

    private static SyncViewModel CreatePage(
        NoopDialogs? dialogs = null,
        ExecuteSyncUseCase? sync = null,
        FakeFilePicker? picker = null,
        ISettingsStore? settings = null)
    {
        settings ??= new MemorySettings();
        dialogs ??= new();
        var shell = new ShellPreferences(settings);

        return new(
            settings,
            dialogs,
            new(settings),
            new(settings),
            NullLogger<SyncViewModel>.Instance,
            new(NullLogger<DirectoryComparer>.Instance),
            sync ?? new(NullLogger<SyncEngine>.Instance),
            new(new(), shell),
            new(TestDiagnostics.Monitor()),
            picker ?? new FakeFilePicker(),
            new FakeUiDispatcher(),
            new FakeAppNavigator(),
            git: new NoGitRepository());
    }

    private sealed class SyncAppliedLogger(Action onApplied) : ILogger<SyncEngine>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (eventId.Id == 1510)
            {
                onApplied();
            }
        }
    }
}
