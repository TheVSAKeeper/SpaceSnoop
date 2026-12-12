using KeepShell.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using SpaceSnoop.Core;
using SpaceSnoop.Core.Domain;
using SpaceSnoop.Wpf.Bootstrap.Schedule;
using SpaceSnoop.Wpf.ViewModels.Dialogs;
using SpaceSnoop.Wpf.ViewModels.Overview;
using SpaceSnoop.Wpf.ViewModels.Sync;

namespace SpaceSnoop.Wpf.Tests;

[NonParallelizable]
public class OverviewConfirmationTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task Изменение_пути_в_открытом_диалоге_отменяет_запуск_до_предпроверки(bool batch)
    {
        OverviewRowViewModel? target = null;
        var dialogs = new NoopDialogs(
            show: _ =>
            {
                target!.Profile.Left = string.Empty;
                return true;
            });

        var overview = CreateOverview(dialogs);
        target = overview.Rows.Rows[0];
        var originalStatus = target.Status;
        var comparison = target.Comparison;
        var previous = SyncPlanNarrative.SupportsRecycleBin;
        SyncPlanNarrative.SupportsRecycleBin = _ => true;

        try
        {
            await Start(overview, batch);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(dialogs.ShowCount, Is.EqualTo(1));
                Assert.That(target.Status, Is.EqualTo(originalStatus));
                Assert.That(target.Comparison, Is.SameAs(comparison));
            }
        }
        finally
        {
            SyncPlanNarrative.SupportsRecycleBin = previous;
        }
    }

    [TestCase(false, "comparison")]
    [TestCase(true, "comparison")]
    [TestCase(false, "mode")]
    [TestCase(true, "selection")]
    [TestCase(true, "replace")]
    [TestCase(true, "cancel")]
    [TestCase(false, "cancel")]
    [TestCase(true, "reload")]
    [Apartment(ApartmentState.STA)]
    public void Перемены_во_время_подготовки_не_оставляют_устаревший_запрос(bool batch, string change)
    {
        VisualTestHost.Run(() => CheckPlanChangeAsync(batch, change));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Подтверждение_сохраняет_план_и_предупреждения_выбранных_профилей(bool batch)
    {
        ConfirmDialogViewModel? confirmation = null;
        var dialogs = new NoopDialogs(
            show: model =>
            {
                confirmation = (ConfirmDialogViewModel)model;
                return false;
            });

        var overview = CreateOverview(dialogs);
        var previous = SyncPlanNarrative.SupportsRecycleBin;
        SyncPlanNarrative.SupportsRecycleBin = _ => false;

        try
        {
            await Start(overview, batch);
            Assert.That(confirmation, Is.Not.Null);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(confirmation!.Choices[^1].IsDestructive, Is.True);
                Assert.That(confirmation.Warning, Does.Contain(SyncPlanNarrative.NetworkDeleteWarning));
                Assert.That(confirmation.Warning, Does.Contain("Снимки"));
                Assert.That(confirmation.Warning, Does.Not.Contain("Архив"));
                Assert.That(confirmation.HasSummary, Is.True);
                Assert.That(ConfirmDialogViewModel.AsText(confirmation.Lines), Does.Contain("безвозвратно"));
            }
        }
        finally
        {
            SyncPlanNarrative.SupportsRecycleBin = previous;
        }
    }

    private static async Task CheckPlanChangeAsync(bool batch, string change)
    {
        var dialogs = new NoopDialogs();
        var settings = new MemorySettings();
        var overview = CreateOverview(dialogs, settings);
        var row = overview.Rows.Rows[0];
        var previous = SyncPlanNarrative.SupportsRecycleBin;
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SyncPlanNarrative.SupportsRecycleBin = _ =>
        {
            entered.TrySetResult();
            release.Wait();
            return true;
        };

        try
        {
            var command = Start(overview, batch);

            try
            {
                using (Assert.EnterMultipleScope())
                {
                    Assert.That(await Task.WhenAny(entered.Task, command), Is.SameAs(entered.Task));

                    Assert.That(overview.IsBusy, Is.True);
                    Assert.That(overview.IsExecuting, Is.False);
                    Assert.That(overview.Batch.CompareAllCommand.CanExecute(null), Is.False);
                }

                switch (change)
                {
                    case "comparison":
                        row.Comparison = null;
                        break;

                    case "cancel":
                        overview.CancelCommand.Execute(null);
                        break;

                    case "reload":
                        SyncProfileStore.Save(
                            settings,
                            [
                                new()
                                {
                                    Id = "three",
                                    Name = "Новый профиль",
                                },
                            ]);

                        break;

                    case "mode":
                        row.SelectedModeIndex = 1;
                        break;

                    case "selection":
                        row.IncludeInBatch = false;
                        break;

                    case "replace":
                        row.IncludeInBatch = false;
                        overview.Rows.Rows[1].IncludeInBatch = true;
                        Assert.That(overview.Rows.Rows.Single(item => item.IncludeInBatch), Is.SameAs(overview.Rows.Rows[1]));
                        break;
                }
            }
            finally
            {
                release.Set();
                await command;
            }

            using (Assert.EnterMultipleScope())
            {
                Assert.That(dialogs.ShowCount, Is.Zero);
                Assert.That(overview.IsBusy, Is.False);
                Assert.That(overview.Batch.ShowStop, Is.False);
            }

            if (change == "cancel")
            {
                await Start(overview, batch);
                Assert.That(dialogs.ShowCount, Is.EqualTo(1));
            }
        }
        finally
        {
            SyncPlanNarrative.SupportsRecycleBin = previous;
        }
    }

    private static Task Start(OverviewViewModel overview, bool batch)
    {
        return batch
            ? overview.Batch.SyncAllCommand.ExecuteAsync(null)
            : overview.Batch.SyncRowCommand.ExecuteAsync(overview.Rows.Rows[0]);
    }

    private static OverviewViewModel CreateOverview(NoopDialogs dialogs, MemorySettings? settings = null)
    {
        settings ??= new();
        SyncProfileStore.Save(
            settings,
            [
                new()
                {
                    Id = "one",
                    Name = "Снимки",
                    Left = @"C:\src",
                    Right = @"D:\copy",
                    Mirror = true,
                },
                new()
                {
                    Id = "two",
                    Name = "Архив",
                    Left = @"C:\docs",
                    Right = @"D:\docs",
                    SkipInBatch = true,
                },
            ]);

        var overview = new OverviewViewModel(
            settings,
            dialogs,
            new(new(), new(settings)),
            NullLogger<OverviewViewModel>.Instance,
            new(NullLogger<DirectoryComparer>.Instance),
            new(NullLogger<SyncEngine>.Instance),
            new FakeAppNavigator());

        foreach (var row in overview.Rows.Rows)
        {
            var root = new DirectoryComparison("", "");
            root.SubDirectories.Add(
                new("hidden", "hidden")
                {
                    LeftIncomplete = true,
                });

            root.Files.Add(
                new("extra", "extra")
                {
                    Action = SyncAction.DeleteRight,
                    Status = ComparisonStatus.RightOnly,
                    RightSize = 123,
                });

            row.Comparison = new(row.Left, row.Right, root);
        }

        return overview;
    }
}
