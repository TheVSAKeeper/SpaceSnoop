using KeepShell.Diagnostics;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Windows.Input;

namespace SpaceSnoop.Wpf.Diagnostics;

public sealed partial class BindingDiagnosticsCard(IUiDispatcher dispatcher) : ObservableObject, IDiagnosticsCard, IDiagnosticsBundleSource, IDisposable
{
    private readonly Lock _gate = new();
    private BindingErrorSink? _sink;
    private SourceLevels _previousLevel;
    private Report? _report;

    public string Title => Strings.Diag_Bindings_Title;

    public DiagnosticsCardState State => _report switch
    {
        null => DiagnosticsCardState.Unknown,
        { Count: > 0 } => DiagnosticsCardState.Warning,
        _ => DiagnosticsCardState.Ok,
    };

    public IReadOnlyList<DiagnosticsCardRow> Rows => _report is { } report
        ? [new(Strings.Diag_Bindings_Errors, report.Count.ToString(CultureInfo.CurrentCulture))]
        : [new(Strings.Diag_Bindings_Status, CaptureStatus)];

    private string CaptureStatus => _sink is null ? Strings.Diag_Bindings_Idle : Strings.Diag_Bindings_Recording;

    public ICommand Command => ToggleCommand;

    public string CommandCaption => _sink is null ? Strings.Diag_Bindings_Start : Strings.Diag_Bindings_Stop;

    public void SetActive(bool active)
    {
        // Сбор продолжается при переходе на проверяемую страницу.
    }

    [RelayCommand]
    private void Toggle()
    {
        lock (_gate)
        {
            if (_sink is null)
            {
                _previousLevel = PresentationTraceSources.DataBindingSource.Switch.Level;
                _sink = BindingErrorSink.Attach();
                _report = null;
            }
            else
            {
                Stop();
            }
        }

        Refresh();
    }

    public IEnumerable<DiagnosticsEntry> Collect()
    {
        Report? report;
        bool recording;
        lock (_gate)
        {
            recording = _sink is not null;
            Stop();
            report = _report;
        }

        if (recording)
        {
            dispatcher.Invoke(Refresh);
        }

        return report is null ? [] : [new("binding-errors.json", JsonSerializer.Serialize(report))];
    }

    public void Dispose()
    {
        lock (_gate)
        {
            Stop();
        }
    }

    private void Stop()
    {
        if (_sink is not { } sink)
        {
            return;
        }

        sink.Dispose();
        _sink = null;
        var source = PresentationTraceSources.DataBindingSource;
        if (source.Switch.Level == SourceLevels.Error && !source.Listeners.OfType<BindingErrorSink>().Any())
        {
            source.Switch.Level = _previousLevel;
        }

        // Трассировка WPF может содержать значения полей. Сохраняем только категории из закрытого набора.
        _report = new(sink.Count, [.. sink.RecentErrors.Select(static error => Category(error.Message))]);
    }

    private static string Category(string message)
    {
        if (message.Contains("path error", StringComparison.OrdinalIgnoreCase))
        {
            return "path";
        }

        return message.Contains("convert", StringComparison.OrdinalIgnoreCase) ? "conversion" : "other";
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(CommandCaption));
    }

    private sealed record Report(int Count, string[] RecentCategories);
}
