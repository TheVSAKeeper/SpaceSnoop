using System.ComponentModel;

namespace SpaceSnoop.Wpf.ViewModels.Settings;

public sealed partial class AgentModelSelector : ObservableObject
{
    private readonly AgentPreferences _preferences;
    private readonly AgentBackends _backends;
    private readonly ILogger<AgentModelSelector> _logger;

    private readonly Dictionary<AgentBackendKind, IReadOnlyList<AgentModelOption>> _catalogs = [];

    private readonly Dictionary<AgentBackendKind, AgentModelCatalogStatus> _statuses = [];
    private readonly Dictionary<AgentBackendKind, string> _catalogPaths = [];
    private readonly Func<IAgentBackend, CancellationToken, Task<AgentModelCatalog>> _load;
    private CancellationTokenSource? _request;
    private Task _pending = Task.CompletedTask;
    private bool _suppressSync;

    [ObservableProperty]
    private string? _catalogHint;

    [ObservableProperty]
    private IReadOnlyList<AgentModelOption> _modelOptions = [];

    [ObservableProperty]
    private AgentModelOption _selectedModel = AgentModels.CliDefault;

    [ObservableProperty]
    private IReadOnlyList<AgentEffortOption> _effortOptions = [];

    [ObservableProperty]
    private AgentEffortOption _selectedEffort = AgentModels.EffortDefault;

    [ObservableProperty]
    private bool _isLoadingModels;

    public AgentModelSelector(AgentPreferences preferences, AgentBackends backends, ILogger<AgentModelSelector> logger)
        : this(preferences, backends, logger, static (backend, token) => Task.Run(() => backend.LoadModelCatalog(token), token))
    {
    }

    internal AgentModelSelector(
        AgentPreferences preferences,
        AgentBackends backends,
        ILogger<AgentModelSelector> logger,
        Func<IAgentBackend, CancellationToken, Task<AgentModelCatalog>> load)
    {
        _load = load;
        _preferences = preferences;
        _backends = backends;
        _logger = logger;
        _preferences.PropertyChanged += OnPreferencesChanged;
        Sync();
    }

    public Task EnsureModelsAsync()
    {
        return _statuses.GetValueOrDefault(_preferences.Backend) == AgentModelCatalogStatus.Available
            ? Task.CompletedTask
            : ReloadModelsAsync();
    }

    [RelayCommand]
    private Task ReloadModelsAsync()
    {
        if (_request is null)
        {
            _pending = LoadModelsAsync();
        }

        return _pending;
    }

    private async Task LoadModelsAsync()
    {
        var backend = _backends.Current;
        _catalogPaths[backend.Kind] = _preferences.CliPath;
        using var request = new CancellationTokenSource();
        _request = request;
        IsLoadingModels = true;
        try
        {
            var catalog = await _load(backend, request.Token);
            if (request.IsCancellationRequested)
            {
                return;
            }

            _statuses[backend.Kind] = catalog.Status;
            if (catalog.Status == AgentModelCatalogStatus.Available)
            {
                _catalogs[backend.Kind] = catalog.Models;
                _logger.AgentModelsLoaded(backend.DisplayName, catalog.Models.Count);
            }
            else if (catalog.Status == AgentModelCatalogStatus.Empty)
            {
                _catalogs.Remove(backend.Kind);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            if (!request.IsCancellationRequested)
            {
                _statuses[backend.Kind] = AgentModelCatalogStatus.Unavailable;
                _logger.AgentModelsFailed(exception, backend.DisplayName);
            }
        }
        finally
        {
            if (_request == request)
            {
                _request = null;
                IsLoadingModels = false;
                Sync();
            }
        }
    }

    private string? DescribeCatalog(AgentBackendKind backend)
    {
        if (!_statuses.TryGetValue(backend, out var status))
        {
            return null;
        }

        var hint = status switch
        {
            AgentModelCatalogStatus.Available => null,
            AgentModelCatalogStatus.Empty => Strings.Settings_Agent_ModelsEmpty,
            AgentModelCatalogStatus.CliNotFound => Strings.Settings_Agent_ModelsNoCli,
            AgentModelCatalogStatus.SignInRequired => Strings.Settings_Agent_ModelsSignIn,
            AgentModelCatalogStatus.TimedOut => Strings.Settings_Agent_ModelsTimeout,
            _ => Strings.Settings_Agent_ModelsUnavailable,
        };

        return hint is not null && _catalogs.ContainsKey(backend) ? $"{hint} {Strings.Settings_Agent_ModelsStale}" : hint;
    }

    partial void OnSelectedModelChanged(AgentModelOption value)
    {
        if (!_suppressSync)
        {
            _preferences.Model = value.Id;
        }
    }

    partial void OnSelectedEffortChanged(AgentEffortOption value)
    {
        if (!_suppressSync)
        {
            _preferences.Effort = value.Id;
        }
    }

    private void OnPreferencesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_suppressSync)
        {
            return;
        }

        if (e.PropertyName is nameof(AgentPreferences.Backend) or nameof(AgentPreferences.CliPath))
        {
            var previous = _request;
            _request = null;
            IsLoadingModels = false;
            previous?.Cancel();
            if (_catalogPaths.TryGetValue(_preferences.Backend, out var path)
                && !string.Equals(path, _preferences.CliPath, StringComparison.Ordinal))
            {
                _catalogPaths.Remove(_preferences.Backend);
                _statuses.Remove(_preferences.Backend);
                _catalogs.Remove(_preferences.Backend);
            }

            Sync();
        }
        else if (e.PropertyName is nameof(AgentPreferences.Model) or nameof(AgentPreferences.Effort))
        {
            Sync();
        }
    }

    private void Sync()
    {
        _suppressSync = true;

        var backend = _preferences.Backend;
        CatalogHint = DescribeCatalog(backend);
        var model = _preferences.Model.Trim();

        List<AgentModelOption> models = [AgentModels.CliDefault, .. Catalog(backend)];

        if (model.Length > 0 && !models.Exists(option => string.Equals(option.Id, model, StringComparison.OrdinalIgnoreCase)))
        {
            models.Add(new(model, model, Strings.Settings_Agent_CustomModel));
        }

        ModelOptions = models;
        SelectedModel = models.Find(option => string.Equals(option.Id, model, StringComparison.OrdinalIgnoreCase)) ?? AgentModels.CliDefault;

        var efforts = AgentModels.EffortsFor(SelectedModel, backend);
        var effort = _preferences.Effort.Trim();

        EffortOptions = efforts;
        SelectedEffort = efforts.FirstOrDefault(option => string.Equals(option.Id, effort, StringComparison.OrdinalIgnoreCase)) ?? AgentModels.EffortDefault;

        if (!string.Equals(SelectedEffort.Id, effort, StringComparison.Ordinal))
        {
            _preferences.Effort = SelectedEffort.Id;
        }

        _suppressSync = false;
    }

    private IReadOnlyList<AgentModelOption> Catalog(AgentBackendKind backend)
    {
        return _catalogs.TryGetValue(backend, out var loaded) ? loaded : AgentModels.For(backend);
    }
}
