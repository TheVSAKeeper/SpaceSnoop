using Microsoft.Extensions.Logging.Abstractions;
using KeepShell.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace SpaceSnoop.Wpf.Agent;

public sealed class AgentBackends : IDisposable
{
    private readonly AgentPreferences _preferences;
    private readonly string _workspaceRoot;
    private readonly ILoggerFactory _loggerFactory;
    private readonly Lock _gate = new();
    private readonly Dictionary<AgentBackendKind, Entry> _entries = [];

    private PerformanceMonitor? _monitor;

    internal Task PendingSample { get; private set; } = Task.CompletedTask;

    public IReadOnlyList<IAgentBackend> All => [.. AgentBackendChoice.Order.Select(Get)];

    public IAgentBackend Current => Get(_preferences.Backend);

    public AgentBackends(AgentPreferences preferences, ILoggerFactory loggerFactory, PerformanceMonitor? monitor = null)
        : this(preferences, Path.Combine(AppStorage.DataDirectory, "agents"), loggerFactory, monitor)
    {
    }

    internal AgentBackends(AgentPreferences preferences, string workspaceRoot, ILoggerFactory? loggerFactory = null, PerformanceMonitor? monitor = null)
    {
        _preferences = preferences;
        _workspaceRoot = workspaceRoot;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _monitor = monitor;
        if (_monitor is not null)
        {
            _monitor.Updated += OnMonitorUpdated;
        }
    }

    public void PrepareWorkspace(AgentBackendKind kind)
    {
        kind = Normalize(kind);
        var directory = Directory.CreateDirectory(Workspace(kind));
        if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException(Strings.Agent_Error_WorkdirLink);
        }

        using var identity = WindowsIdentity.GetCurrent();
        var owner = identity.User ?? throw new InvalidOperationException(Strings.Agent_Error_UnknownUser);
        var security = new DirectorySecurity();
        security.SetOwner(owner);
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(
            new(
                owner,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));

        directory.SetAccessControl(security);

        if (kind == AgentBackendKind.Antigravity)
        {
            // TODO: убрать очистку после поставки пакета, который сам восстанавливает осиротевший MCP-конфиг и отвергает ссылки.
            var configDirectory = Path.Combine(directory.FullName, ".agents");
            if (Path.Exists(configDirectory))
            {
                if ((File.GetAttributes(configDirectory) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException(Strings.Agent_Error_McpDirLink);
                }

                File.Delete(Path.Combine(configDirectory, "mcp_config.json"));
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_monitor is not null)
            {
                _monitor.Updated -= OnMonitorUpdated;
                _monitor.ReportChildProcesses(null);
                _monitor = null;
            }

            foreach (var entry in _entries.Values)
            {
                (entry.Backend as IDisposable)?.Dispose();
            }

            _entries.Clear();
        }
    }

    private void OnMonitorUpdated(object? sender, EventArgs args)
    {
        lock (_gate)
        {
            if (_monitor is null || _entries.Count == 0 || !PendingSample.IsCompleted)
            {
                return;
            }

            // All создаёт даже неиспользуемые агенты. Для замера нужны только уже созданные.
            var backends = _entries.Values.Select(static entry => entry.Backend).ToArray();
            PendingSample = Task.Run(() => SampleProcesses(backends));
        }
    }

    private void SampleProcesses(IAgentBackend[] backends)
    {
        List<ChildProcessEntry>? items = null;
        foreach (var backend in backends)
        {
            var (count, bytes) = backend.CaptureProcessMemory();
            if (count > 0)
            {
                (items ??= []).Add(new(backend.CliName, count, bytes));
            }
        }

        items?.Sort(static (left, right) => right.PrivateBytes.CompareTo(left.PrivateBytes));
        var usage = items is null ? null : new ChildProcessUsage(DateTime.UtcNow,
            items.Sum(static item => item.Count), items.Sum(static item => item.PrivateBytes), items);
        lock (_gate)
        {
            _monitor?.ReportChildProcesses(usage);
        }
    }

    private IAgentBackend Get(AgentBackendKind kind)
    {
        kind = Normalize(kind);

        lock (_gate)
        {
            var path = _preferences.CliPathFor(kind);
            if (_entries.TryGetValue(kind, out var entry))
            {
                if (entry.CliPath == path)
                {
                    return entry.Backend;
                }

                (entry.Backend as IDisposable)?.Dispose();
            }

            var options = new AgentExecutionOptions
            {
                ExecutablePath = path,
                WorkingDirectory = Workspace(kind),
                Timeout = TimeSpan.FromMinutes(2),
            };

            IAgentBackend backend = kind switch
            {
                AgentBackendKind.Claude => new ClaudeAgentBackend(options, _loggerFactory.CreateLogger<ClaudeAgentBackend>()),
                AgentBackendKind.Codex => new CodexAgentBackend(options, _loggerFactory.CreateLogger<CodexAgentBackend>()),
                AgentBackendKind.OpenCode => new OpenCodeAgentBackend(options, _loggerFactory.CreateLogger<OpenCodeAgentBackend>()),
                AgentBackendKind.Antigravity => new AntigravityAgentBackend(options),
                _ => throw new InvalidOperationException(Strings.Agent_Error_UnknownBackend),
            };

            _entries[kind] = new(path, backend);
            return backend;
        }
    }

    private string Workspace(AgentBackendKind kind)
    {
        return Path.Combine(_workspaceRoot, kind.ToString().ToLowerInvariant());
    }

    private static AgentBackendKind Normalize(AgentBackendKind kind)
    {
        return AgentBackendChoice.Order.Contains(kind)
            ? kind
            : AppDefaults.AgentBackendDefault;
    }

    private sealed record Entry(string CliPath, IAgentBackend Backend);
}
