using Microsoft.Extensions.Logging.Abstractions;
using SpaceSnoop.Core;
using KeepShell.Testing;
using SpaceSnoop.Wpf.ViewModels.Dialogs;
using SpaceSnoop.Wpf.ViewModels.Scan;
using System.Security.Cryptography;

namespace SpaceSnoop.Wpf.Tests;

[TestFixture]
public class DeferredDeletionTests
{
    private string _root = null!;
    private string _folder = null!;
    private string _path = null!;
    private string _store = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Directory.CreateTempSubdirectory("ss-deferred-").FullName;
        _store = Path.Join(_root, "list.dat");
        _folder = Directory.CreateDirectory(Path.Join(_root, "files")).FullName;
        _path = Path.Join(_folder, "a.bin");
        File.WriteAllText(_path, "1234");
    }

    [TearDown]
    public void TearDown()
    {
        Directory.Delete(_root, true);
    }

    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(false, false)]
    public async Task Проверка_при_удалении_отличает_подмену_того_же_размера_и_времени(bool directory, bool changed)
    {
        var list = new DeferredDeletion(_store);
        list.Save([Row(directory)], default);
        var reopened = new DeferredDeletion(_store);
        var saved = reopened.Read();
        using var monitor = TestDiagnostics.Monitor();
        var dialog = new DeleteProgressDialogViewModel(
            saved.Select(item => item.ForReview()).ToArray(), true, monitor, new(monitor),
            new(new MemorySettings()), new FakeUiDispatcher(), NullLogger.Instance)
        {
            Deferred = saved.ToDictionary(item => item.Path, StringComparer.Ordinal),
            Fast = true,
            Completion = { Selected = CompletionAction.Sleep },
        };

        Assert.That(dialog.IsIdle, Is.True);
        Assert.That(dialog.Items.Single().Path, Is.EqualTo(directory ? _folder : _path));
        if (changed)
        {
            var time = File.GetLastWriteTimeUtc(_path);
            File.WriteAllText(_path, "4321");
            File.SetLastWriteTimeUtc(_path, time);
        }

        await dialog.StartCommand.ExecuteAsync(null);
        reopened.RemoveDeleted(saved, dialog.DeletedItems);
        Assert.That(dialog.HasErrors, Is.EqualTo(changed), dialog.StatusText);
        Assert.That(File.Exists(_path), Is.EqualTo(changed));
        Assert.That(reopened.Exists, Is.EqualTo(changed));
        Assert.That(dialog.Completion.Take(), Is.EqualTo(changed ? CompletionAction.None : CompletionAction.Sleep));
        if (changed)
        {
            await dialog.RetryCommand.ExecuteAsync(null);
            Assert.That(dialog.RetryRows!.Single().State, Is.EqualTo(DeleteRowState.Failed));
            Assert.That(File.Exists(_path), Is.True);
        }
    }

    [Test]
    public void Добавленная_пустая_папка_блокирует_удаление_и_отмена_сохраняет_список()
    {
        var store = new DeferredDeletion(_store);
        store.Save([Row(true)], default);
        var item = store.Read().Single();
        Directory.CreateDirectory(Path.Join(_folder, "new"));
        Assert.Throws<IOException>(() => DeferredDeletion.Verify(item, default, _ => { }));
        Assert.Throws<OperationCanceledException>(() => store.Save([Row(true)], new CancellationToken(true)));
        Assert.That(store.Read().Single(), Is.EqualTo(item));
        store.Forget();
        Assert.That(File.Exists(_path), Is.True);
    }

    [Test]
    public void Дубликат_отклонён_до_сохранения_и_старый_список_не_заменяется()
    {
        var store = new DeferredDeletion(_store);
        Assert.Throws<IOException>(() => store.Save([Row(true), Row(true)], default));
        Assert.That(store.Exists, Is.False);
        store.Save([Row(false)], default);
        Assert.Throws<IOException>(() => store.Save([Row(true)], default));
        Assert.That(store.Read().Single().Path, Is.EqualTo(_path));
    }

    [Test]
    public void Изменённый_список_не_загружается()
    {
        var store = new DeferredDeletion(_store);
        store.Save([Row(false)], default);
        var data = File.ReadAllBytes(_store);
        data[data.Length / 2] ^= 1;
        File.WriteAllBytes(_store, data);
        Assert.Catch<CryptographicException>(() => store.Read());
        Assert.That(File.Exists(_path), Is.True);
    }

    private DeleteRowViewModel Row(bool directory)
    {
        var tree = new DiskSpaceCalculator().Calculate(new DirectoryInfo(_folder));
        return new(directory ? tree : tree.Files.Single());
    }
}
