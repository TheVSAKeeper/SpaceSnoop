using KeepShell.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using SpaceSnoop.Wpf.Agent;
using SpaceSnoop.Wpf.Bootstrap.Storage;
using SpaceSnoop.Wpf.ViewModels.Settings;

namespace SpaceSnoop.Wpf.Tests;

[TestFixture]
public class AgentModelSelectorTests
{
    [Test]
    public void Выбор_модели_из_списка_пишется_в_настройки()
    {
        var settings = new MemorySettings();
        var preferences = new AgentPreferences(settings);
        var selector = Selector(preferences);

        selector.SelectedModel = selector.ModelOptions.First(option => option.Id == "sonnet");

        Assert.That(settings.GetStringValue(SettingsKeys.AgentModel(AgentBackendKind.Claude)), Is.EqualTo("sonnet"));
    }

    [Test]
    public void Выбор_уровня_пишется_в_ключ_своего_бэкенда()
    {
        var settings = new MemorySettings();
        var preferences = new AgentPreferences(settings)
        {
            Backend = AgentBackendKind.Codex,
        };

        var selector = Selector(preferences);

        selector.SelectedEffort = selector.EffortOptions.First(option => option.Id == "ultra");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(settings.GetStringValue(SettingsKeys.AgentEffort(AgentBackendKind.Codex)), Is.EqualTo("ultra"));
            Assert.That(settings.GetStringValue(SettingsKeys.AgentEffort(AgentBackendKind.Claude)), Is.Null);
        }
    }

    [Test]
    public void Слаг_вне_каталога_становится_отдельным_пунктом_списка()
    {
        var preferences = new AgentPreferences(new MemorySettings())
        {
            Model = "claude-opus-5-мой",
        };

        var selector = Selector(preferences);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(selector.SelectedModel.Id, Is.EqualTo("claude-opus-5-мой"));
            Assert.That(selector.SelectedModel.Hint, Is.EqualTo("Задана вручную"));
        }
    }

    [Test]
    public void Смена_бэкенда_переставляет_список_моделей()
    {
        var preferences = new AgentPreferences(new MemorySettings());
        var selector = Selector(preferences);

        var claude = selector.ModelOptions.Select(option => option.Id).ToArray();
        preferences.Backend = AgentBackendKind.Codex;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(claude, Does.Contain("sonnet"));
            Assert.That(selector.ModelOptions.Select(option => option.Id), Does.Not.Contain("sonnet"));
            Assert.That(selector.SelectedModel, Is.EqualTo(AgentModels.CliDefault));
        }
    }

    [Test]
    public void Уровень_недоступный_бэкенду_сбрасывается_в_умолчание()
    {
        var settings = new MemorySettings();
        settings.SetValue(SettingsKeys.AgentEffort(AgentBackendKind.Claude), "ultra");

        var preferences = new AgentPreferences(settings);
        var selector = Selector(preferences);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(selector.SelectedEffort, Is.EqualTo(AgentModels.EffortDefault));
            Assert.That(preferences.Effort, Is.Empty);
            Assert.That(settings.GetStringValue(SettingsKeys.AgentEffort(AgentBackendKind.Claude)), Is.Empty);
        }
    }

    [TestCase(AgentModelCatalogStatus.CliNotFound)]
    [TestCase(AgentModelCatalogStatus.SignInRequired)]
    [TestCase(AgentModelCatalogStatus.TimedOut)]
    [TestCase(AgentModelCatalogStatus.Unavailable)]
    [TestCase(AgentModelCatalogStatus.Empty)]
    public async Task Повторный_запрос_сохраняет_ручной_выбор_и_объясняет_ответ(AgentModelCatalogStatus status)
    {
        var preferences = new AgentPreferences(new MemorySettings()) { Backend = AgentBackendKind.OpenCode, Model = "manual" };
        using var backends = new AgentBackends(preferences, NullLoggerFactory.Instance);
        var available = new AgentModelCatalog(AgentModelCatalogStatus.Available, [new("remote", "Remote", "")]);
        var next = available;
        var selector = new AgentModelSelector(preferences, backends, NullLogger<AgentModelSelector>.Instance, (_, _) => Task.FromResult(next));
        await selector.EnsureModelsAsync();
        Assert.That(selector.CatalogHint, Is.Null);
        next = new(status, []);
        await selector.ReloadModelsCommand.ExecuteAsync(null);
        Assert.That(selector.CatalogHint, Is.Not.Null.And.Not.Empty);
        var stale = status != AgentModelCatalogStatus.Empty;
        Assert.That(selector.CatalogHint!.Contains(Localization.Strings.Settings_Agent_ModelsStale, StringComparison.Ordinal), Is.EqualTo(stale));
        Assert.That(selector.ModelOptions.Any(option => option.Id == "remote"), Is.EqualTo(stale));
        Assert.That(selector.SelectedModel.Id, Is.EqualTo("manual"));
        Assert.That(preferences.Model, Is.EqualTo("manual"));
        next = available;
        await selector.EnsureModelsAsync();
        Assert.That(selector.CatalogHint, Is.Null);
        Assert.That(selector.ModelOptions.Any(option => option.Id == "remote"), Is.True);
    }

    [Test]
    public async Task Последний_каталог_сохраняется_при_возврате_к_тому_же_пути_CLI()
    {
        var preferences = new AgentPreferences(new MemorySettings()) { CliPath = @"C:\fixture\first.exe" };
        using var backends = new AgentBackends(preferences, NullLoggerFactory.Instance);
        var available = new AgentModelCatalog(AgentModelCatalogStatus.Available, [new("remote", "Remote", "")]);
        var selector = new AgentModelSelector(preferences, backends, NullLogger<AgentModelSelector>.Instance,
            (_, _) => Task.FromResult(available));
        await selector.EnsureModelsAsync();
        preferences.Backend = AgentBackendKind.OpenCode;
        Assert.That(selector.ModelOptions.Any(option => option.Id == "remote"), Is.False);
        preferences.Backend = AgentBackendKind.Claude;
        Assert.That(selector.ModelOptions.Any(option => option.Id == "remote"), Is.True);
        preferences.CliPath = @"C:\fixture\second.exe";
        Assert.That(selector.ModelOptions.Any(option => option.Id == "remote"), Is.False);
    }

    [Test]
    public async Task Ответ_отменённого_запроса_после_возврата_к_CLI_игнорируется()
    {
        var preferences = new AgentPreferences(new MemorySettings());
        using var backends = new AgentBackends(preferences, NullLoggerFactory.Instance);
        var old = new TaskCompletionSource<AgentModelCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = new TaskCompletionSource<AgentModelCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken first = default;
        var selector = new AgentModelSelector(preferences, backends, NullLogger<AgentModelSelector>.Instance, (_, token) =>
        {
            if (first.CanBeCanceled)
            {
                return current.Task;
            }

            first = token;
            return old.Task;
        });
        var pending = selector.EnsureModelsAsync();
        Assert.That(selector.EnsureModelsAsync(), Is.SameAs(pending));
        preferences.Backend = AgentBackendKind.OpenCode;
        preferences.Backend = AgentBackendKind.Claude;
        Assert.That(first.IsCancellationRequested, Is.True);
        var second = selector.EnsureModelsAsync();
        old.SetResult(new(AgentModelCatalogStatus.Available, [new("old", "Old", "")]));
        await pending;
        Assert.That(selector.IsLoadingModels, Is.True);
        current.SetResult(new(AgentModelCatalogStatus.TimedOut, []));
        await second;
        Assert.That(selector.ModelOptions.Any(option => option.Id == "old"), Is.False);
        Assert.That(selector.CatalogHint, Is.EqualTo(Localization.Strings.Settings_Agent_ModelsTimeout));
        Assert.That(selector.IsLoadingModels, Is.False);
    }

    private static AgentModelSelector Selector(AgentPreferences preferences)
    {
        var backends = new AgentBackends(preferences, NullLoggerFactory.Instance);

        return new(preferences, backends, NullLogger<AgentModelSelector>.Instance);
    }
}
