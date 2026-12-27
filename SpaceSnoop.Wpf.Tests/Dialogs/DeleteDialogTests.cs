using KeepShell.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SpaceSnoop.Core;
using SpaceSnoop.Core.Domain;
using SpaceSnoop.Wpf.Bootstrap;
using SpaceSnoop.Wpf.Bootstrap.Storage;
using SpaceSnoop.Wpf.ViewModels.Dialogs;
using System.Runtime.CompilerServices;

namespace SpaceSnoop.Wpf.Tests;

[TestFixture]
public class DeleteDialogTests
{
    private const int RunRows = 120;

    private static readonly string[] Paths = [@"C:\a", @"C:\b", @"C:\c", @"C:\d", @"C:\e"];

    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), $"spacesnoop-delete-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Test]
    public void Длинная_причина_отказа_обрезана_многоточием()
    {
        var row = new DeleteRowViewModel(Space("объект"))
        {
            Error = new('я', 150),
        };

        using (Assert.EnterMultipleScope())
        {
            Assert.That(row.ErrorSummary, Has.Length.EqualTo(100));
            Assert.That(row.ErrorSummary, Does.EndWith("…"));
            Assert.That(row.ToolTipText, Does.Contain(new('я', 150)), "Подсказка обязана нести причину целиком.");
        }
    }

    [Test]
    public async Task Запрос_остановки_сразу_меняет_подпись_кнопки_отмены_и_уведомляет_привязку()
    {
        var dispatcher = new FakeUiDispatcher();
        DeleteProgressDialogViewModel? started = null;
        string? captionOnStop = null;
        var cancelRequestedOnStop = false;
        var changed = new List<string?>();
        var items = Items(RunRows, static _ => true).ToList();
        var trigger = new TriggerOnSizeRead(
            items[1].Name,
            items[1].Parent!,
            () =>
            {
                started!.RequestStop();
                cancelRequestedOnStop = started.CancelRequested;
                captionOnStop = started.CancelCaption;
            });

        items[1] = trigger;

        var dialog = Dialog(dispatcher, items);
        dialog.PropertyChanged += (_, args) =>
        {
            lock (changed)
            {
                changed.Add(args.PropertyName);
            }
        };

        dialog.RequestStop();
        var captionBeforeStart = dialog.CancelCaption;
        var cancelBeforeStart = dialog.CancelRequested;

        started = dialog;
        trigger.Armed = true;

        await dialog.StartCommand.ExecuteAsync(null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cancelBeforeStart, Is.False);
            Assert.That(captionBeforeStart, Is.EqualTo("Остановить удаление"));
            Assert.That(cancelRequestedOnStop, Is.True);
            Assert.That(captionOnStop, Is.EqualTo("Остановка запрошена…"), "Подпись кнопки отмены не обновилась сразу при запросе остановки.");
            Assert.That(changed, Does.Contain(nameof(DeleteProgressDialogViewModel.CancelRequested)));
            Assert.That(
                changed,
                Does.Contain(nameof(DeleteProgressDialogViewModel.CancelCaption)),
                "Привязка CancelCaption не получила PropertyChanged при смене CancelRequested.");
        }
    }

    [Test]
    public void Исключение_всех_строк_блокирует_запуск_и_закрывает_диалог()
    {
        var items = Items(2, static _ => true);

        foreach (var item in items)
        {
            item.Delete();
        }

        var dialog = Dialog(new(), items);
        bool? closeResult = null;
        dialog.RequestClose += (_, result) => closeResult = result;

        dialog.ExcludeCommand.Execute(null);
        dialog.ExcludeCommand.Execute(null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(items.Select(static item => item.IsDeleted), Is.All.False);
            Assert.That(dialog.Items, Is.Empty);
            Assert.That(dialog.StartCommand.CanExecute(null), Is.False);
            Assert.That(dialog.ExcludeCommand.CanExecute(null), Is.False);
            Assert.That(closeResult, Is.False);
        }
    }

    [Test]
    public async Task Исключение_строки_до_запуска_снимает_пометку_обновляет_сводку_и_не_удаляет_объект()
    {
        var items = Items(3, static _ => true);

        foreach (var item in items)
        {
            item.Delete();
        }

        var unmarked = new List<SpaceBase>();
        var dialog = Dialog(
            new(),
            items,
            unmark: item =>
            {
                item.Restore();
                unmarked.Add(item);
            });

        dialog.SelectNextCommand.Execute(null);
        dialog.ExcludeCommand.Execute(null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                unmarked,
                Is.EqualTo(
                    new[]
                    {
                        items[1],
                    }));

            Assert.That(items[1].IsDeleted, Is.False);
            Assert.That(
                dialog.Items.Select(static row => row.Space),
                Is.EqualTo(
                    new[]
                    {
                        items[0], items[2],
                    }));

            Assert.That(dialog.SelectedItem?.Space, Is.SameAs(items[2]));
            Assert.That(dialog.CountText, Is.EqualTo("0 / 2"));
            Assert.That(dialog.IntroText, Does.Contain("2 объекта"));
        }

        await dialog.StartCommand.ExecuteAsync(null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                dialog.DeletedItems,
                Is.EqualTo(
                    new[]
                    {
                        items[0], items[2],
                    }));

            Assert.That(Directory.Exists(items[0].AbsolutePath), Is.False);
            Assert.That(Directory.Exists(items[1].AbsolutePath), Is.True);
            Assert.That(Directory.Exists(items[2].AbsolutePath), Is.False);
        }
    }

    [Test]
    public void Исчезнувший_до_безвозвратного_удаления_путь_остаётся_пропажей()
    {
        var results = Run(
            new(
                static _ => true,
                chunk =>
                {
                    if (chunk[0] == @"C:\b")
                    {
                        throw new FileNotFoundException("Путь не найден", chunk[0]);
                    }
                },
                static _ =>
                {
                }),
            1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Status(results, 1), Is.EqualTo(DeleteItemStatus.Missing));
            Assert.That(results.Count(static result => result.Status == DeleteItemStatus.Removed), Is.EqualTo(4));
        }
    }

    [Test]
    public void Исчезнувший_путь_в_пачку_не_попадает_и_считается_пропажей()
    {
        var sent = new List<string>();

        var results = Run(
            new(
                path => path != @"C:\c",
                chunk => sent.AddRange(chunk),
                static _ =>
                {
                }),
            5);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(sent, Does.Not.Contain(@"C:\c"));
            Assert.That(Status(results, 2), Is.EqualTo(DeleteItemStatus.Missing));
            Assert.That(results.Count(static result => result.Status == DeleteItemStatus.Removed), Is.EqualTo(4));
        }
    }

    [TestCase(5, false, false)]
    [TestCase(5, true, true)]
    [TestCase(1, true, false)]
    public void Итог_пачки_называет_переигровку_по_одному(int chunkSize, bool chunkFails, bool retried)
    {
        var trace = new ChunkTrace();

        DeleteBatchCallbacks callbacks = new(
            static _ => true,
            _ =>
            {
                if (chunkFails)
                {
                    throw new IOException("пачка не прошла");
                }
            },
            static _ =>
            {
            });

        DeleteBatch.Run(Paths, chunkSize, callbacks, trace.Reports(), CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(trace.Finished, Has.Count.EqualTo(trace.Started.Count));
            Assert.That(trace.Finished.Select(static outcome => outcome.RetriedOneByOne), Is.All.EqualTo(retried));
            Assert.That(trace.Finished.Select(static outcome => outcome.ElapsedMs), Is.All.GreaterThanOrEqualTo(0));
        }
    }

    [TestCase(
        5,
        new[]
        {
            0,
        },
        new[]
        {
            4,
        })]
    [TestCase(
        2,
        new[]
        {
            0, 2, 4,
        },
        new[]
        {
            1, 3, 4,
        })]
    [TestCase(
        1,
        new[]
        {
            0, 1, 2, 3, 4,
        },
        new[]
        {
            0, 1, 2, 3, 4,
        })]
    public void Каждая_пачка_объявлена_парой_с_номером_и_диапазоном(int chunkSize, int[] firsts, int[] lasts)
    {
        var trace = new ChunkTrace();

        DeleteBatch.Run(
            Paths,
            chunkSize,
            new(
                static _ => true,
                static _ =>
                {
                },
                static _ =>
                {
                }),
            trace.Reports(),
            CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(trace.Started.Select(static chunk => chunk.Ordinal), Is.EqualTo(Enumerable.Range(1, firsts.Length)));
            Assert.That(trace.Started.Select(static chunk => chunk.Total), Is.All.EqualTo(firsts.Length));
            Assert.That(trace.Started.Select(static chunk => chunk.FirstIndex), Is.EqualTo(firsts));
            Assert.That(trace.Started.Select(static chunk => chunk.LastIndex), Is.EqualTo(lasts));
            Assert.That(trace.Finished.Select(static outcome => outcome.Chunk), Is.EqualTo(trace.Started), "Итог пачки разошёлся с её началом.");
            Assert.That(trace.Finished.Select(static outcome => outcome.RetriedOneByOne), Is.All.False);
        }
    }

    [Test]
    public async Task Отказ_всей_операции_записан_своим_событием_с_идентификатором_прогона()
    {
        var journal = Path.Combine(AppStorage.DataDirectory, AppInfo.DeletionLogFileName);
        var spy = new DeleteLogSpy();

        using (new FileStream(journal, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
        {
            var dialog = Dialog(new(), Items(3, static _ => false), logger: spy);

            await dialog.StartCommand.ExecuteAsync(null);
        }

        var started = spy.Entries.SingleOrDefault(entry => entry.Event == 1100);
        var failed = spy.Entries.SingleOrDefault(entry => entry.Event == 1108);

        Assert.That(
            failed,
            Is.Not.Null,
            $"Оборванный прогон записан событиями {string.Join(", ", spy.Entries.Select(static entry => entry.Event))} – своего события у отказа операции нет.");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                spy.Entries.Select(static entry => entry.Event),
                Has.No.Member(1101),
                "Отказ всей операции записан как отказ объекта – названный в записи путь к причине отношения не имеет.");

            Assert.That(failed!.Level, Is.EqualTo(LogLevel.Error), "Оборванный прогон записан не ошибкой.");
            Assert.That(failed.Failure, Is.InstanceOf<IOException>(), "В записи нет исключения, оборвавшего прогон.");

            Assert.That(
                failed.Fields.GetValueOrDefault("Run"),
                Is.EqualTo(started?.Fields.GetValueOrDefault("Run")).And.Not.Empty,
                "Отказ операции не назвал прогон – в журнале его не связать со стартом и итогом.");
        }
    }

    [Test]
    public async Task Отказ_каждого_объекта_не_надувает_счётчик_удалённого()
    {
        var dispatcher = new FakeUiDispatcher();
        var dialog = Dialog(dispatcher, Items(RunRows, static _ => false));

        await dialog.StartCommand.ExecuteAsync(null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(dialog.CountText, Is.EqualTo($"0 / {RunRows}"), "Отказы посчитаны удалёнными.");
            Assert.That(dialog.ProgressValue, Is.EqualTo(1d), "Полоса не дошла до конца, хотя обработаны все объекты.");
            Assert.That(dialog.HasErrors, Is.True);
            Assert.That(dialog.Items.Select(static row => row.State), Is.All.EqualTo(DeleteRowState.Failed));
        }
    }

    [Test]
    public void Отмена_во_время_последней_пачки_доезжает_отменой()
    {
        using var cancellation = new CancellationTokenSource();
        var results = new List<DeleteItemResult>();

        DeleteBatchCallbacks callbacks = new(
            static _ => true,
            _ => cancellation.Cancel(),
            static _ =>
            {
            });

        Assert.Throws<OperationCanceledException>(() => DeleteBatch.Run(
            Paths,
            5,
            callbacks,
            Progress(results),
            cancellation.Token));

        Assert.That(results.Select(static result => result.Status), Is.All.EqualTo(DeleteItemStatus.Removed));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Отмена_закрывает_пачку_ровно_одним_итогом(bool duringRetry)
    {
        using var cancellation = new CancellationTokenSource();
        var trace = new ChunkTrace();

        DeleteBatchCallbacks callbacks = new(
            static _ => true,
            _ =>
            {
                if (duringRetry)
                {
                    throw new IOException("пачка не прошла");
                }

                cancellation.Cancel();
            },
            _ => cancellation.Cancel());

        Assert.Throws<OperationCanceledException>(() => DeleteBatch.Run(
            Paths,
            2,
            callbacks,
            trace.Reports(),
            cancellation.Token));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(trace.Started, Has.Count.EqualTo(1), "Отмена сработала не на границе пачки.");
            Assert.That(trace.Finished, Has.Count.EqualTo(1), "Итог оборванной пачки потерян или задвоен.");
            Assert.That(trace.Finished[0].Chunk, Is.EqualTo(trace.Started[0]));
            Assert.That(trace.Finished[0].RetriedOneByOne, Is.EqualTo(duringRetry));
        }
    }

    [Test]
    public void Отмена_между_пачками_оставляет_остаток_нетронутым()
    {
        using var cancellation = new CancellationTokenSource();
        var sent = new List<string>();
        var results = new List<DeleteItemResult>();

        DeleteBatchCallbacks callbacks = new(
            static _ => true,
            chunk =>
            {
                sent.AddRange(chunk);
                cancellation.Cancel();
            },
            static _ =>
            {
            });

        Assert.Throws<OperationCanceledException>(() => DeleteBatch.Run(
            Paths,
            2,
            callbacks,
            Progress(results),
            cancellation.Token));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                sent,
                Is.EqualTo(
                    new[]
                    {
                        @"C:\a", @"C:\b",
                    }));

            Assert.That(results, Has.Count.EqualTo(2));
        }
    }

    [Test]
    public void Отмена_посреди_переигровки_возвращает_строки_в_ожидание()
    {
        using var cancellation = new CancellationTokenSource();
        var results = new List<DeleteItemResult>();

        DeleteBatchCallbacks callbacks = new(
            static _ => true,
            static _ => throw new IOException("пачка не прошла"),
            _ => cancellation.Cancel());

        Assert.Throws<OperationCanceledException>(() => DeleteBatch.Run(
            Paths,
            5,
            callbacks,
            Progress(results),
            cancellation.Token));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(results[0].Status, Is.EqualTo(DeleteItemStatus.Removed));
            Assert.That(results.Skip(1).Select(static result => result.Status), Is.All.EqualTo(DeleteItemStatus.None));
        }
    }

    [Test]
    public void Отмена_посреди_переигровки_не_теряет_унесённое_пачкой()
    {
        using var cancellation = new CancellationTokenSource();
        var gone = new HashSet<string>(StringComparer.Ordinal);
        var results = new List<DeleteItemResult>();

        DeleteBatchCallbacks callbacks = new(
            path => !gone.Contains(path),
            chunk =>
            {
                gone.Add(@"C:\a");
                gone.Add(@"C:\b");
                throw new IOException("часть объектов не удалилась");
            },
            path =>
            {
                if (path == @"C:\c")
                {
                    gone.Add(@"C:\d");
                    cancellation.Cancel();
                }
            });

        Assert.Throws<OperationCanceledException>(() => DeleteBatch.Run(
            Paths,
            5,
            callbacks,
            Progress(results),
            cancellation.Token));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Status(results, 0), Is.EqualTo(DeleteItemStatus.Removed));
            Assert.That(Status(results, 1), Is.EqualTo(DeleteItemStatus.Removed));
            Assert.That(Status(results, 2), Is.EqualTo(DeleteItemStatus.Removed));
            Assert.That(Status(results, 3), Is.EqualTo(DeleteItemStatus.Removed));
            Assert.That(Status(results, 4), Is.EqualTo(DeleteItemStatus.None));
        }
    }

    [Test]
    public async Task Отмена_смешанного_удаления_после_корзины_показывает_ноль_освобождено()
    {
        var previousChunk = DeleteOperationDiagnostics.RecycleChunk;
        var previousSingle = DeleteOperationDiagnostics.RecycleSingle;

        var recycledDir = Path.Combine(_root, "cancel-recycled");
        var permanentDir = Path.Combine(_root, "cancel-permanent");
        Directory.CreateDirectory(recycledDir);
        Directory.CreateDirectory(permanentDir);

        var recycledFile = Path.Combine(recycledDir, "r1.bin");
        var permFile = Path.Combine(permanentDir, "p1.bin");
        await File.WriteAllBytesAsync(recycledFile, new byte[320]);
        await File.WriteAllBytesAsync(permFile, new byte[88]);

        DeleteProgressDialogViewModel? started = null;
        DeleteOperationDiagnostics.RecycleChunk = paths =>
        {
            foreach (var path in paths)
            {
                File.Delete(path);
            }

            started!.RequestStop();
        };

        DeleteOperationDiagnostics.RecycleSingle = File.Delete;

        try
        {
            var rootSpace = new DirectorySpace(_root, null, DateTime.Now, DateTime.Now);
            var recDirSpace = new DirectorySpace("cancel-recycled", rootSpace, DateTime.Now, DateTime.Now);
            var permDirSpace = new DirectorySpace("cancel-permanent", rootSpace, DateTime.Now, DateTime.Now);
            var recSpace = recDirSpace.AddFile(new(recycledFile));
            var permSpace = permDirSpace.AddFile(new(permFile));
            rootSpace.Add(recDirSpace);
            rootSpace.Add(permDirSpace);

            using var monitor = TestDiagnostics.Monitor();
            var dialog = new DeleteProgressDialogViewModel(
                [recSpace, permSpace],
                false,
                monitor,
                new(monitor),
                new(new MemorySettings()),
                new FakeUiDispatcher(),
                NullLogger.Instance,
                withoutRecycleBin: new HashSet<SpaceBase>
                {
                    permSpace,
                });

            started = dialog;
            await dialog.StartCommand.ExecuteAsync(null);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(dialog.CancelRequested, Is.True);
                Assert.That(File.Exists(recycledFile), Is.False);
                Assert.That(File.Exists(permFile), Is.True);
                Assert.That(dialog.FreedCaption, Is.EqualTo("Освобождено"));
                Assert.That(dialog.FreedText, Is.EqualTo(SizeFormatter.Format(0)));
                Assert.That(dialog.StatusText, Is.EqualTo($"Отменено. В корзину: 1 из 1, безвозвратно: 0 из 1. Освобождено: {SizeFormatter.Format(0)}."));
            }
        }
        finally
        {
            DeleteOperationDiagnostics.RecycleChunk = previousChunk;
            DeleteOperationDiagnostics.RecycleSingle = previousSingle;
        }
    }

    [Test]
    public async Task Отменённое_удаление_оставляет_экран_согласованным()
    {
        const int stopAt = 3;

        var dispatcher = new FakeUiDispatcher();
        DeleteProgressDialogViewModel? started = null;
        var items = Items(RunRows, static _ => true).ToList();
        var trigger = new TriggerOnSizeRead(items[stopAt].Name, items[stopAt].Parent!, () => started!.RequestStop());
        items[stopAt] = trigger;

        var dialog = Dialog(dispatcher, items);
        started = dialog;
        trigger.Armed = true;

        await dialog.StartCommand.ExecuteAsync(null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(dispatcher.Timers[0].IsRunning, Is.False, "Таймер опроса пережил отмену.");
            Assert.That(dialog.StatusText, Does.StartWith("Отменено."), "Отмена не доехала до итога – проверять нечего.");
            Assert.That(dialog.CountText, Is.EqualTo($"{stopAt + 1} / {RunRows}"), "Счётчик разошёлся с числом закрытых строк.");

            Assert.That(
                dialog.Items.Take(stopAt + 1).Select(static row => row.State),
                Is.All.EqualTo(DeleteRowState.Done),
                "Оборванный слив потерял строки, которые успели удалиться.");

            Assert.That(
                dialog.Items.Skip(stopAt + 1).Select(static row => row.State),
                Is.All.EqualTo(DeleteRowState.Pending),
                "Нетронутые отменой строки показаны закрытыми.");
        }
    }

    [Test]
    public async Task Повторная_проверка_сохраняет_только_остаток_и_ждёт_подтверждения()
    {
        var items = Items(2, _ => true);
        var file = Path.Combine(items[1].AbsolutePath, "locked.bin");
        await File.WriteAllBytesAsync(file, new byte[17]);
        var dialog = Dialog(new(), items);
        await using (var held = File.OpenRead(file))
        {
            await dialog.StartCommand.ExecuteAsync(null);
        }

        Assert.That(dialog.CanRetry, Is.True);
        await dialog.RetryCommand.ExecuteAsync(null);
        var next = dialog.RetryRows!.Single();
        Assert.That(next.Space, Is.SameAs(items[1]));
        Assert.That(next.SizeBytes, Is.EqualTo(17));
        Assert.That(next.State, Is.EqualTo(DeleteRowState.Pending));
        Assert.That(File.Exists(file), Is.True);
    }

    [Test]
    public async Task Остановка_на_последнем_файле_снимает_выключение_даже_при_успехе()
    {
        var item = Items(1, _ => true).Single();
        DeleteProgressDialogViewModel? started = null;
        var trigger = new TriggerOnSizeRead(item.Name, item.Parent!, () => started!.Stop.AskCommand.Execute(null));
        started = Dialog(new(), [trigger]);
        started.Completion.Selected = CompletionAction.ShutDown;
        trigger.Armed = true;
        await started.StartCommand.ExecuteAsync(null);
        Assert.That(started.DeletedItems, Has.Count.EqualTo(1));
        Assert.That(started.Stop.IsConfirming, Is.False);
        Assert.That(started.Completion.Take(), Is.EqualTo(CompletionAction.None));
    }

    [Test]
    public void Потеря_доступа_при_проверке_не_считается_удалением()
    {
        var accessible = true;
        var results = new List<DeleteItemResult>();
        var callbacks = new DeleteBatchCallbacks(_ => accessible, _ => Assert.Fail(), _ => Assert.Fail(), _ =>
        {
            accessible = false;
            throw new IOException();
        });
        DeleteBatch.Run([Paths[0]], 1, callbacks, Progress(results), default);
        Assert.That(results.Single().Status, Is.EqualTo(DeleteItemStatus.Failed));
    }

    [TestCase(CompletionAction.None)]
    [TestCase(CompletionAction.CloseDialog)]
    [TestCase(CompletionAction.CloseApplication)]
    [TestCase(CompletionAction.Sleep)]
    [TestCase(CompletionAction.ShutDown)]
    public async Task Действие_готово_один_раз_только_после_полного_успеха(CompletionAction action)
    {
        var dialog = Dialog(new(), Items(2, _ => true));
        var closes = 0;
        dialog.RequestClose += (_, _) => closes++;
        Assert.That(dialog.Completion.Selected, Is.EqualTo(CompletionAction.None));
        dialog.Completion.Selected = action;
        await dialog.StartCommand.ExecuteAsync(null);
        Assert.That(closes, Is.EqualTo(action == CompletionAction.None ? 0 : 1));
        Assert.That(dialog.Completion.Take(), Is.EqualTo(action));
        Assert.That(dialog.Completion.Take(), Is.EqualTo(CompletionAction.None));

        var partial = Dialog(new(), Items(2, index => index == 0));
        partial.Completion.Selected = action;
        await partial.StartCommand.ExecuteAsync(null);
        Assert.That(partial.HasErrors, Is.True);
        Assert.That(partial.Completion.Take(), Is.EqualTo(CompletionAction.None));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Остановка_внутри_папки_сохраняет_необработанные_файлы(bool fast)
    {
        using var source = new CancellationTokenSource();
        var calls = 0;
        var folder = Items(1, _ => true)[0].AbsolutePath;
        for (var index = 0; index < 100; index++)
        {
            File.WriteAllText(Path.Join(folder, $"{index}.tmp"), "test");
        }

        var deletion = new PermanentDeletion(fast, _ =>
        {
            if (Interlocked.Increment(ref calls) == 30)
            {
                source.Cancel();
            }
        }, source.Token);
        Assert.Catch<OperationCanceledException>(() => deletion.Delete(folder));
        Assert.That(deletion.Files, Is.InRange(1, 99));
        Assert.That(Directory.GetFiles(folder), Has.Length.EqualTo(100 - deletion.Files));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Удаление_обходит_скрытые_файлы_и_не_заходит_в_ссылки(bool fast)
    {
        var path = Items(1, _ => true).Single().AbsolutePath;
        var nested = Directory.CreateDirectory(Path.Join(path, "inner")).FullName;
        var file = Path.Join(nested, "hidden.txt");
        await File.WriteAllTextAsync(file, "hidden");
        File.SetAttributes(file, FileAttributes.Hidden | FileAttributes.System);
        var scan = new DiskSpaceCalculator().Calculate(new DirectoryInfo(path));
        var outside = Directory.CreateDirectory(Path.Join(_root, "outside")).FullName;
        var kept = Path.Join(outside, "keep.txt");
        await File.WriteAllTextAsync(kept, "safe");
        await CreateJunction(Path.Join(nested, "link"), outside);

        var dialog = Dialog(new(), [scan]);
        dialog.Fast = fast;
        await dialog.StartCommand.ExecuteAsync(null);

        Assert.That(dialog.DeletedItems, Has.Count.EqualTo(1));
        Assert.That(dialog.FileProgress, Does.Contain("1"));
        Assert.That(Directory.Exists(path), Is.False);
        Assert.That(await File.ReadAllTextAsync(kept), Is.EqualTo("safe"));
    }

    [TestCase(StorageKind.Rotational, 7, false)]
    [TestCase(StorageKind.Rotational, 8, true)]
    [TestCase(StorageKind.Rotational, 2047, true)]
    [TestCase(StorageKind.Rotational, 2048, false)]
    [TestCase(StorageKind.SolidState, 1056, false)]
    [TestCase(StorageKind.Network, 1056, false)]
    [TestCase(StorageKind.None, 1056, false)]
    public void Тип_носителя_и_число_каталогов_определяют_расширение_очереди(
        StorageKind media, int directories, bool adaptive)
    {
        var deletion = new PermanentDeletion(true, static _ => { }, default, _ => media);
        Assert.That(deletion.UseAdaptiveQueue(_root, directories), Is.EqualTo(adaptive));
    }

    [TestCase(7, 8)]
    [TestCase(8, 12)]
    public void Очередь_восстанавливает_параллелизм_от_последней_задержки(int queued, int capacity)
    {
        var parallelism = new PermanentDeletion.QueueParallelism();
        Assert.That(parallelism.Limit, Is.EqualTo(8));
        Assert.That(parallelism.TryExpand(queued), Is.EqualTo(capacity > 8));
        Assert.That(parallelism.TryExpand(queued), Is.False);
        Assert.That(parallelism.Limit, Is.EqualTo(capacity));

        parallelism.ReportDelay(1000);
        parallelism.ReportDelay(1100);
        Assert.That(parallelism.Limit, Is.EqualTo(8));
        Assert.That(parallelism.TryRecover(1355), Is.False);
        Assert.That(parallelism.Limit, Is.EqualTo(8));
        Assert.That(parallelism.TryRecover(1356), Is.True);
        Assert.That(parallelism.Limit, Is.EqualTo(capacity));
        Assert.That(parallelism.TryRecover(1357), Is.False);
    }

    [Test]
    public void Рост_очереди_во_время_замедления_сохраняет_ограничение()
    {
        var parallelism = new PermanentDeletion.QueueParallelism();
        parallelism.ReportDelay(1);
        Assert.That(parallelism.TryExpand(20), Is.True);
        Assert.That(parallelism.Limit, Is.EqualTo(8));
        Assert.That(parallelism.TryRecover(257), Is.True);
        Assert.That(parallelism.Limit, Is.EqualTo(12));
    }

    [TestCase(true, 0, false)]
    [TestCase(true, 7, false)]
    [TestCase(true, 8, true)]
    [TestCase(false, 8, false)]
    public void Тип_диска_проверяется_только_для_расширения_очереди(bool fast, int folders, bool probeExpected)
    {
        var root = Items(1, _ => true).Single().AbsolutePath;
        for (var index = 0; index < folders; index++)
        {
            Directory.CreateDirectory(Path.Join(root, $"branch-{index}"));
        }

        var scan = new DiskSpaceCalculator().Calculate(new DirectoryInfo(root));
        var probes = new List<string>();
        var deletion = new PermanentDeletion(fast, static _ => { }, default, path =>
        {
            probes.Add(path);
            return StorageKind.Rotational;
        });

        deletion.Delete(root, scan);
        Assert.That(probes, Is.EqualTo(probeExpected ? new[] { root } : Array.Empty<string>()));
        Assert.That(Directory.Exists(root), Is.False);
    }

    [TestCase(0, 0)]
    [TestCase(48, 0)]
    [TestCase(32, 2)]
    [TestCase(1, 200)]
    [TestCase(48, 8)]
    public void Общая_очередь_дожидается_потомков_и_закрытия_обхода(int branches, int perBranch)
    {
        var root = Items(1, _ => true).Single().AbsolutePath;
        var count = 0;
        for (var index = 0; index < branches; index++)
        {
            var folder = Directory.CreateDirectory(Path.Join(root, $"branch-{index}", "nested")).FullName;
            if (perBranch > 0)
            {
                File.WriteAllText(Path.Join(root, $"root-{index}"), "root");
                count++;
            }

            for (var file = 0; file < perBranch; file++)
            {
                File.WriteAllText(Path.Join(folder, $"file-{file}"), "child");
                count++;
            }
        }

        var deletion = new PermanentDeletion(true, static _ => { }, default);
        deletion.Delete(root);
        Assert.That(deletion.Files, Is.EqualTo(count));
        Assert.That(Directory.Exists(root), Is.False);
        Assert.That(deletion.Current, Is.Null);
    }

    [TestCase(false, 0, true)]
    [TestCase(false, 2, true)]
    [TestCase(false, 3, false)]
    [TestCase(true, 4, true)]
    [TestCase(true, 15, true)]
    [TestCase(true, 16, false)]
    public async Task Плотность_дерева_влияет_только_на_распределение_работы(bool fast, int fileCount, bool sharedQueue)
    {
        var root = Items(1, _ => true).Single().AbsolutePath;
        var directory = Directory.CreateDirectory(Path.Join(root, "inner")).FullName;
        for (var i = 0; i < fileCount; i++)
        {
            await File.WriteAllTextAsync(Path.Join(directory, $"item-{i}"), "test");
        }

        var scan = new DiskSpaceCalculator().Calculate(new DirectoryInfo(root));
        var deletion = new PermanentDeletion(fast, static _ => { }, default);
        Assert.That(deletion.UseSharedQueue(scan), Is.EqualTo(sharedQueue));
        var dialog = Dialog(new(), [scan]);
        dialog.Fast = fast;
        await dialog.StartCommand.ExecuteAsync(null);
        Assert.That(dialog.DeletedItems.Single(), Is.SameAs(scan));
        Assert.That(Directory.Exists(root), Is.False);
    }

    [TestCase(true, true, true)]
    [TestCase(false, true, true)]
    [TestCase(true, true, false)]
    [TestCase(false, true, false)]
    [TestCase(true, false, false)]
    [TestCase(false, false, false)]
    public async Task Очередь_после_паузы_продолжается_или_возвращает_точный_остаток(bool cancel, bool fast, bool adaptive)
    {
        using var source = new CancellationTokenSource();
        using var resume = new ManualResetEventSlim();
        var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var root = Items(1, _ => true).Single().AbsolutePath;
        const int count = 120;
        var branches = fast ? 24 : count;
        for (var i = 0; i < count; i++)
        {
            var directory = Directory.CreateDirectory(Path.Join(root, $"branch-{i % branches}")).FullName;
            await File.WriteAllTextAsync(Path.Join(directory, $"item-{i}"), "test");
        }

        var scan = new DiskSpaceCalculator().Calculate(new DirectoryInfo(root));
        PermanentDeletion? deletion = null;
        deletion = new(fast, token =>
        {
            if (deletion!.Files > 0)
            {
                paused.TrySetResult();
                resume.Wait(token);
            }
        }, source.Token, _ => adaptive ? StorageKind.Rotational : StorageKind.SolidState);
        Assert.That(deletion.UseSharedQueue(scan), Is.True);
        var run = Task.Run(() => deletion.Delete(root, scan));
        var first = await Task.WhenAny(paused.Task, run);
        if (cancel)
        {
            await source.CancelAsync();
        }

        resume.Set();
        if (cancel)
        {
            await Assert.CatchAsync<OperationCanceledException>(() => run);
            Assert.That(deletion.Files, Is.InRange(1, count - 1));
            Assert.That(Directory.GetFiles(root, "*", SearchOption.AllDirectories), Has.Length.EqualTo(count - deletion.Files));
        }
        else
        {
            await run;
            Assert.That(deletion.Files, Is.EqualTo(count));
            Assert.That(Directory.Exists(root), Is.False);
        }

        Assert.That(first, Is.SameAs(paused.Task));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Очередь_проверяет_новые_файлы_и_ссылки_вместо_пустых_папок(bool fast)
    {
        var root = Items(1, _ => true).Single().AbsolutePath;
        var folders = Enumerable.Range(0, 32)
            .Select(i => Directory.CreateDirectory(Path.Join(root, $"branch-{i}")).FullName)
            .ToArray();
        var scan = new DiskSpaceCalculator().Calculate(new DirectoryInfo(root));
        var outside = Directory.CreateDirectory(Path.Join(_root, "outside")).FullName;
        var kept = Path.Join(outside, "keep.txt");
        await File.WriteAllTextAsync(kept, "safe");
        Directory.Delete(folders[^1], false);
        await CreateJunction(folders[^1], outside);
        foreach (var folder in folders[..^1])
        {
            await File.WriteAllTextAsync(Path.Join(folder, "file.txt"), "test");
        }

        var deletion = new PermanentDeletion(fast, static _ => { }, default);
        deletion.Delete(root, scan);

        Assert.That(scan.TotalFileCount, Is.Zero);
        Assert.That(deletion.Files, Is.EqualTo(folders.Length - 1));
        Assert.That(await File.ReadAllTextAsync(kept), Is.EqualTo("safe"));
        Assert.That(Directory.Exists(root), Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Остановка_при_удалении_пустых_папок_оставляет_остальные_на_диске(bool fast)
    {
        using var source = new CancellationTokenSource();
        var root = Items(1, _ => true).Single().AbsolutePath;
        const int count = 64;
        for (var index = 0; index < count; index++)
        {
            Directory.CreateDirectory(Path.Join(root, $"branch-{index}"));
        }

        var scan = new DiskSpaceCalculator().Calculate(new DirectoryInfo(root));
        PermanentDeletion? deletion = null;
        deletion = new(fast, _ =>
        {
            if (deletion!.Current is not null)
            {
                source.Cancel();
            }
        }, source.Token);

        Assert.Catch<OperationCanceledException>(() => deletion.Delete(root, scan));
        Assert.That(Directory.GetDirectories(root).Length, Is.InRange(1, count - 1));
        Assert.That(deletion.Files, Is.Zero);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Новый_файл_после_завершения_обхода_остаётся_в_папке(bool fast)
    {
        var root = Items(1, _ => true).Single().AbsolutePath;
        var folder = Directory.CreateDirectory(Path.Join(root, "nested")).FullName;
        File.WriteAllText(Path.Join(folder, "old.txt"), "old");
        var scan = new DiskSpaceCalculator().Calculate(new DirectoryInfo(root));
        var added = Path.Join(folder, "new.txt");
        PermanentDeletion? deletion = null;
        deletion = new(fast, _ =>
        {
            if (deletion!.Files == 1)
            {
                File.WriteAllText(added, "new");
            }
        }, default);

        Assert.Catch<IOException>(() => deletion.Delete(root, scan));
        Assert.That(File.ReadAllText(added), Is.EqualTo("new"));
        Assert.That(deletion.Files, Is.EqualTo(1));
    }

    [Test]
    public async Task Ошибка_ветки_оставляет_корень_и_не_мешает_следующему_объекту()
    {
        var items = Items(2, _ => true);
        var locked = Path.Join(Directory.CreateDirectory(Path.Join(items[0].AbsolutePath, "locked")).FullName, "keep.txt");
        await using var held = File.Create(locked);
        Directory.CreateDirectory(Path.Join(items[1].AbsolutePath, "empty"));
        var dialog = Dialog(new(), items);
        dialog.Fast = true;
        dialog.Completion.Selected = CompletionAction.ShutDown;
        await dialog.StartCommand.ExecuteAsync(null);

        Assert.That(File.Exists(locked), Is.True);
        Assert.That(dialog.Items[0].State, Is.EqualTo(DeleteRowState.Failed));
        Assert.That(Directory.Exists(items[1].AbsolutePath), Is.False);
        Assert.That(dialog.DeletedItems.Single(), Is.SameAs(items[1]));
        Assert.That(dialog.Completion.Take(), Is.EqualTo(CompletionAction.None));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Ошибка_безвозвратного_удаления_сохраняет_каталог_и_предупреждает_о_частичном_результате(bool fast)
    {
        var items = Items(1, _ => true);
        var file = Path.Combine(items[0].AbsolutePath, "locked.txt");
        await File.WriteAllTextAsync(file, "данные");
        using var holder = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        var dialog = Dialog(new(), items);
        dialog.Fast = fast;

        await dialog.StartCommand.ExecuteAsync(null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(dialog.DeletedItems, Is.Empty);
            Assert.That(Directory.Exists(items[0].AbsolutePath), Is.True);
            Assert.That(File.Exists(file), Is.True);
            Assert.That(dialog.Items[0].State, Is.EqualTo(DeleteRowState.Failed));
            Assert.That(dialog.StatusText, Does.StartWith("Завершено с ошибками.").And.Contain("могли быть удалены частично"));
        }
    }

    [Test]
    public void Пачка_из_одного_объекта_исчезнувшего_на_сбое_считается_удалённой()
    {
        var gone = new HashSet<string>(StringComparer.Ordinal);
        var singles = 0;

        var results = Run(
            new(
                path => !gone.Contains(path),
                chunk =>
                {
                    if (chunk[0] == @"C:\b")
                    {
                        gone.Add(chunk[0]);
                        throw new IOException("оборвалось");
                    }
                },
                _ => singles++),
            1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(singles, Is.Zero);
            Assert.That(results.Select(static result => result.Status), Is.All.EqualTo(DeleteItemStatus.Removed));
        }
    }

    [Test]
    public void Пачка_из_одного_объекта_ошибку_не_переигрывает()
    {
        var singles = 0;

        var results = Run(
            new(static _ => true, static _ => throw new IOException("не вышло"), _ => singles++),
            1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(singles, Is.Zero);
            Assert.That(results.Select(static result => result.Status), Is.All.EqualTo(DeleteItemStatus.Failed));
            Assert.That(results, Has.Count.EqualTo(5));
        }
    }

    [Test]
    public void Пачка_уходит_одним_вызовом_и_закрывает_все_строки()
    {
        var chunks = new List<int>();
        var singles = 0;

        var results = Run(
            new(static _ => true, chunk => chunks.Add(chunk.Count), _ => singles++),
            5);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                chunks,
                Is.EqualTo(
                    new[]
                    {
                        5,
                    }));

            Assert.That(singles, Is.Zero);
            Assert.That(results.Select(static result => result.Status), Is.All.EqualTo(DeleteItemStatus.Removed));
        }
    }

    [TestCase(0, 24, 4314, ExpectedResult = "объекты 1–25 из 4314")]
    [TestCase(3000, 3024, 4314, ExpectedResult = "объекты 3001–3025 из 4314")]
    [TestCase(4313, 4313, 4314, ExpectedResult = null)]
    public string? Подпись_называет_пачку_диапазоном_а_одиночную_оставляет_пути(int firstIndex, int lastIndex, int total)
    {
        return DeleteProgressDialogViewModel.DescribeBatch(firstIndex, lastIndex, total);
    }

    [TestCase(3, false, "это 3 объекта")]
    [TestCase(25, false, "это 25 объектов")]
    [TestCase(60, false, "это 25 объектов")]
    [TestCase(3, true, "внутри папки")]
    public void Подсказка_отмены_называет_пачку_которая_бывает(int count, bool permanent, string expected)
    {
        var dialog = Dialog(new(), Items(count, static _ => false), permanent);

        Assert.That(
            dialog.CancelHint,
            Does.Contain(expected),
            $"Помечено объектов: {count}, а подсказка отмены обещает другое: {dialog.CancelHint}");
    }

    [Test]
    public void Причина_отказа_доезжает_до_подсказки_строки()
    {
        var row = new DeleteRowViewModel(Space("объект"));
        var changed = new List<string?>();

        row.PropertyChanged += (_, arguments) => changed.Add(arguments.PropertyName);

        var before = row.ToolTipText;
        row.Error = "Файл занят другим процессом";

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.EqualTo(row.Path), "Без отказа в подсказке стоит путь.");
            Assert.That(row.ToolTipText, Does.StartWith(row.Path).And.Contains("Файл занят другим процессом"));
            Assert.That(changed, Does.Contain(nameof(DeleteRowViewModel.ToolTipText)));
            Assert.That(changed, Does.Contain(nameof(DeleteRowViewModel.ErrorSummary)));
        }
    }

    [TestCase("Отказано в доступе", ExpectedResult = "Отказано в доступе")]
    [TestCase("Первая строка\r\nвторая строка", ExpectedResult = "Первая строка")]
    [TestCase("   ", ExpectedResult = null)]
    public string? Причина_отказа_сжата_до_одной_строки(string error)
    {
        return new DeleteRowViewModel(Space("объект"))
        {
            Error = error,
        }.ErrorSummary;
    }

    [Test]
    public async Task Пульс_объявляет_идущую_пачку_и_гаснет_в_итоге()
    {
        const int stopAt = 3;

        var dispatcher = new FakeUiDispatcher();
        DeleteProgressDialogViewModel? started = null;
        var running = false;
        var follow = int.MinValue;
        string? caption = null;

        var items = Items(RunRows, static _ => true).ToList();

        var trigger = new TriggerOnSizeRead(
            items[stopAt].Name,
            items[stopAt].Parent!,
            () =>
            {
                dispatcher.Timers[0].Tick();
                running = started!.IsChunkRunning;
                follow = started.FollowIndex;
                caption = started.BatchCaption;
            });

        items[stopAt] = trigger;

        var dialog = Dialog(dispatcher, items);
        started = dialog;
        trigger.Armed = true;

        await dialog.StartCommand.ExecuteAsync(null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(running, Is.True, "Пачка шла, а пульс объявлен погасшим.");
            Assert.That(follow, Is.EqualTo(stopAt), "Следование показало не первую незакрытую строку пачки.");
            Assert.That(caption, Is.Null, "Пачка из одного объекта названа диапазоном вместо пути.");
            Assert.That(dialog.IsChunkRunning, Is.False, "Пульс пережил операцию.");
            Assert.That(dialog.FollowIndex, Is.EqualTo(-1), "Следовать больше не за чем, а индекс остался.");
            Assert.That(dialog.BatchCaption, Is.Null);
        }
    }

    [Test]
    public void Сбой_переигровки_у_исчезнувшего_пути_считается_удалённым()
    {
        var gone = new HashSet<string>(StringComparer.Ordinal);

        var results = Run(
            new(
                path => !gone.Contains(path),
                static _ => throw new IOException("пачка не прошла"),
                path =>
                {
                    if (path == @"C:\c")
                    {
                        gone.Add(path);
                        throw new IOException("оболочка оборвала вызов");
                    }
                }),
            5);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Status(results, 2), Is.EqualTo(DeleteItemStatus.Removed));
            Assert.That(results.Select(static result => result.Status), Is.All.EqualTo(DeleteItemStatus.Removed));
        }
    }

    [TestCase(
        new[]
        {
            DeleteRowState.Done, DeleteRowState.Failed, DeleteRowState.Deleting, DeleteRowState.Pending,
        },
        0,
        3,
        ExpectedResult = 2)]
    [TestCase(
        new[]
        {
            DeleteRowState.Pending, DeleteRowState.Pending, DeleteRowState.Pending,
        },
        1,
        2,
        ExpectedResult = 1)]
    [TestCase(
        new[]
        {
            DeleteRowState.Done, DeleteRowState.Done,
        },
        0,
        1,
        ExpectedResult = 1)]
    [TestCase(new DeleteRowState[0], 0, 0, ExpectedResult = -1)]
    public int Следование_показывает_первую_незакрытую_строку_пачки(DeleteRowState[] states, int firstIndex, int lastIndex)
    {
        return DeleteProgressDialogViewModel.FirstUnfinished(RowsWith(states), firstIndex, lastIndex);
    }

    [Test]
    public async Task Смешанное_удаление_учитывает_в_освобождено_только_безвозвратно_удалённое()
    {
        var previousChunk = DeleteOperationDiagnostics.RecycleChunk;
        var previousSingle = DeleteOperationDiagnostics.RecycleSingle;

        var recycledDir = Path.Combine(_root, "recycled");
        var permanentDir = Path.Combine(_root, "permanent");
        Directory.CreateDirectory(recycledDir);
        Directory.CreateDirectory(permanentDir);

        var recycledFile = Path.Combine(recycledDir, "r1.bin");
        var permOkFile = Path.Combine(permanentDir, "p1.bin");
        var permFailFile = Path.Combine(permanentDir, "p2.bin");
        await File.WriteAllBytesAsync(recycledFile, new byte[410]);
        await File.WriteAllBytesAsync(permOkFile, new byte[75]);
        await File.WriteAllBytesAsync(permFailFile, new byte[95]);

        DeleteOperationDiagnostics.RecycleChunk = paths =>
        {
            foreach (var path in paths)
            {
                File.Delete(path);
            }
        };

        DeleteOperationDiagnostics.RecycleSingle = File.Delete;

        try
        {
            var rootSpace = new DirectorySpace(_root, null, DateTime.Now, DateTime.Now);
            var recDirSpace = new DirectorySpace("recycled", rootSpace, DateTime.Now, DateTime.Now);
            var permDirSpace = new DirectorySpace("permanent", rootSpace, DateTime.Now, DateTime.Now);
            var recSpace = recDirSpace.AddFile(new(recycledFile));
            var permOkSpace = permDirSpace.AddFile(new(permOkFile));
            var permFailSpace = permDirSpace.AddFile(new(permFailFile));
            rootSpace.Add(recDirSpace);
            rootSpace.Add(permDirSpace);

            HashSet<SpaceBase> withoutRecycleBin = [permOkSpace, permFailSpace];

            var spy = new DeleteLogSpy();
            using var fullMonitor = TestDiagnostics.Monitor();
            var fullDialog = new DeleteProgressDialogViewModel(
                [recSpace, permOkSpace],
                false,
                fullMonitor,
                new(fullMonitor),
                new(new MemorySettings()),
                new FakeUiDispatcher(),
                spy,
                withoutRecycleBin: withoutRecycleBin);

            await fullDialog.StartCommand.ExecuteAsync(null);
            var finishedLog = spy.Entries.Single(entry => entry.Event == 1103);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(fullDialog.FreedCaption, Is.EqualTo("Освобождено"));
                Assert.That(fullDialog.FreedText, Is.EqualTo(SizeFormatter.Format(75)));
                Assert.That(fullDialog.StatusText, Is.EqualTo($"Готово. В корзину: 1 из 1, безвозвратно: 1 из 1. Освобождено: {SizeFormatter.Format(75)}."));
                Assert.That(finishedLog.Fields.GetValueOrDefault("FreedText"), Is.EqualTo(SizeFormatter.Format(75)));
            }

            // Повторное создание с частичным отказом: в корзину 1 (новая копия), безвозвратно 1 удалён и 1 заблокирован.
            await File.WriteAllBytesAsync(recycledFile, new byte[410]);
            await File.WriteAllBytesAsync(permOkFile, new byte[75]);
            using var lockStream = new FileStream(permFailFile, FileMode.Open, FileAccess.Read, FileShare.Read);

            using var partialMonitor = TestDiagnostics.Monitor();
            var partialDialog = new DeleteProgressDialogViewModel(
                [recSpace, permOkSpace, permFailSpace],
                false,
                partialMonitor,
                new(partialMonitor),
                new(new MemorySettings()),
                new FakeUiDispatcher(),
                NullLogger.Instance,
                withoutRecycleBin: withoutRecycleBin);

            await partialDialog.StartCommand.ExecuteAsync(null);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(partialDialog.HasErrors, Is.True);
                Assert.That(partialDialog.FreedText, Is.EqualTo(SizeFormatter.Format(75)));
                Assert.That(
                    partialDialog.StatusText,
                    Is.EqualTo($"Завершено с ошибками. В корзину: 1 из 1, безвозвратно: 1 из 2. Освобождено: {SizeFormatter.Format(75)}. Ошибок: 1."));
            }
        }
        finally
        {
            DeleteOperationDiagnostics.RecycleChunk = previousChunk;
            DeleteOperationDiagnostics.RecycleSingle = previousSingle;
        }
    }

    [Test]
    public async Task Удаление_объединяет_обновления_прогресса_и_показывает_исход_каждой_строки()
    {
        var dispatcher = new FakeUiDispatcher();
        var dialog = Dialog(dispatcher, Items(RunRows, static index => index % 2 == 0));
        var updates = Watch(dialog);

        await dialog.StartCommand.ExecuteAsync(null);

        var done = dialog.Items.Where(static (_, index) => index % 2 == 0).ToList();
        var failed = dialog.Items.Where(static (_, index) => index % 2 != 0).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                updates.Value,
                Is.Positive.And.LessThan(RunRows / 2),
                $"Экран обновился {updates.Value} раз на {RunRows} объектах.");

            Assert.That(dispatcher.Timers[0].IsRunning, Is.False, "Таймер опроса пережил операцию.");
            Assert.That(dialog.CountText, Is.EqualTo($"{RunRows / 2} / {RunRows}"), "Итоговый счёт до экрана не доехал.");
            Assert.That(done.Select(static row => row.State), Is.All.EqualTo(DeleteRowState.Done), "Единственный слив потерял удалённые строки.");
            Assert.That(failed.Select(static row => row.State), Is.All.EqualTo(DeleteRowState.Failed), "Единственный слив потерял отказавшие строки.");
            Assert.That(failed.Select(static row => row.Error), Is.All.EqualTo("Путь не найден"), "Единственный слив потерял текст ошибки строки.");
        }
    }

    [Test]
    public void Удалённое_упавшей_пачкой_остаётся_удалённым_а_не_пропажей()
    {
        var gone = new HashSet<string>(StringComparer.Ordinal);
        var singles = new List<string>();

        var results = Run(
            new(
                path => !gone.Contains(path),
                chunk =>
                {
                    gone.Add(chunk[0]);
                    gone.Add(chunk[1]);
                    throw new IOException("часть объектов не удалилась");
                },
                singles.Add),
            5);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                singles,
                Is.EqualTo(
                    new[]
                    {
                        @"C:\c", @"C:\d", @"C:\e",
                    }));

            Assert.That(results.Select(static result => result.Status), Is.All.EqualTo(DeleteItemStatus.Removed));
        }
    }

    [Test]
    public void Упавшая_пачка_переигрывается_пофайлово_и_называет_виноватого()
    {
        var singles = new List<string>();

        var results = Run(
            new(
                static _ => true,
                static _ => throw new IOException("пачка не прошла"),
                path =>
                {
                    singles.Add(path);

                    if (path == @"C:\d")
                    {
                        throw new UnauthorizedAccessException("файл занят");
                    }
                }),
            5);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(singles, Has.Count.EqualTo(5));
            Assert.That(Status(results, 3), Is.EqualTo(DeleteItemStatus.Failed));
            Assert.That(results[3].Failure?.Message, Is.EqualTo("файл занят"));
            Assert.That(results.Count(static result => result.Status == DeleteItemStatus.Removed), Is.EqualTo(4));
        }
    }

    private static StrongBox<int> Watch(DeleteProgressDialogViewModel dialog)
    {
        var updates = new StrongBox<int>(0);

        dialog.PropertyChanged += (_, arguments) =>
        {
            if (arguments.PropertyName == nameof(dialog.CountText))
            {
                updates.Value++;
            }
        };

        return updates;
    }

    private static DeleteProgressDialogViewModel Dialog(
        FakeUiDispatcher dispatcher,
        IReadOnlyList<SpaceBase> items,
        bool permanent = true,
        ILogger? logger = null,
        Action<SpaceBase>? unmark = null)
    {
        var monitor = TestDiagnostics.Monitor();

        return new(
            items,
            permanent,
            monitor,
            new(monitor),
            new(new MemorySettings()),
            dispatcher,
            logger ?? NullLogger.Instance,
            unmark);
    }

    private static async Task CreateJunction(string link, string target)
    {
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            "cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        { CreateNoWindow = true, UseShellExecute = false })!;
        await process.WaitForExitAsync();
        Assert.That(process.ExitCode, Is.Zero);
    }

    private IReadOnlyList<SpaceBase> Items(int count, Func<int, bool> create)
    {
        var root = new DirectorySpace(_root, null, DateTime.Now, DateTime.Now);
        var items = new List<SpaceBase>(count);

        for (var index = 0; index < count; index++)
        {
            var name = $"объект-{index:D4}";

            if (create(index))
            {
                Directory.CreateDirectory(Path.Combine(_root, name));
            }

            items.Add(new DirectorySpace(name, root, DateTime.Now, DateTime.Now));
        }

        return items;
    }

    private static DeleteItemStatus Status(List<DeleteItemResult> results, int index)
    {
        return results.Single(result => result.Index == index).Status;
    }

    private static DirectorySpace Space(string name)
    {
        var root = new DirectorySpace(@"C:\корень", null, DateTime.Now, DateTime.Now);

        return new(name, root, DateTime.Now, DateTime.Now);
    }

    private static List<DeleteRowViewModel> RowsWith(DeleteRowState[] states)
    {
        var rows = new List<DeleteRowViewModel>(states.Length);

        for (var index = 0; index < states.Length; index++)
        {
            rows.Add(
                new(Space($"объект-{index}"))
                {
                    State = states[index],
                });
        }

        return rows;
    }

    private static DeleteBatchProgress Progress(List<DeleteItemResult> results)
    {
        return new(
            static _ =>
            {
            },
            results.Add,
            static _ =>
            {
            },
            static _ =>
            {
            });
    }

    private static List<DeleteItemResult> Run(DeleteBatchCallbacks callbacks, int chunkSize)
    {
        var results = new List<DeleteItemResult>();

        DeleteBatch.Run(Paths, chunkSize, callbacks, Progress(results), CancellationToken.None);

        return results;
    }

    private sealed record DeleteLogEntry(int Event, LogLevel Level, Exception? Failure, IReadOnlyDictionary<string, string?> Fields);

    private sealed class DeleteLogSpy : ILogger
    {
        public List<DeleteLogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var fields = state as IReadOnlyList<KeyValuePair<string, object?>> ?? [];

            Entries.Add(
                new(
                    eventId.Id,
                    logLevel,
                    exception,
                    fields.ToDictionary(static field => field.Key, static field => field.Value?.ToString())));
        }
    }

    private sealed class ChunkTrace
    {
        public List<DeleteChunkInfo> Started { get; } = [];

        public List<DeleteChunkOutcome> Finished { get; } = [];

        public List<DeleteItemResult> Results { get; } = [];

        public DeleteBatchProgress Reports()
        {
            return new(
                static _ =>
                {
                },
                Results.Add,
                Started.Add,
                Finished.Add);
        }
    }

    private sealed class TriggerOnSizeRead(string name, SpaceBase parent, Action hook)
        : DirectorySpace(name, parent, DateTime.Now, DateTime.Now)
    {
        public bool Armed { get; set; }

        public override long TotalSize
        {
            get
            {
                if (Armed)
                {
                    Armed = false;
                    hook();
                }

                return base.TotalSize;
            }
        }
    }
}
