using System.Collections.Concurrent;
using Mender.Hl7.Transport.File;
using Mender.Hl7.Transport.Mllp;
using Mender.Hl7.V2;
using Mender.Hl7.V2.Ack;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Mender.Hl7.Hosting;

/// <summary>Runs one <see cref="MllpServer"/> for the lifetime of the host.</summary>
internal sealed class MllpServerHostedService : IHostedService, IAsyncDisposable
{
    private readonly string _name;
    private readonly Hl7ListenerRegistry _registry;
    private readonly MllpServer _server;

    public MllpServerHostedService(
        string name,
        MllpServerOptions options,
        IHl7MessageHandler handler,
        IHl7V2Parser parser,
        IAckFactory ackFactory,
        ILoggerFactory loggerFactory,
        TimeProvider timeProvider,
        Hl7ListenerRegistry registry)
    {
        _name = name;
        _registry = registry;
        _server = new MllpServer(options, handler, parser, ackFactory, loggerFactory.CreateLogger<MllpServer>(), timeProvider);
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _server.StartAsync(cancellationToken).ConfigureAwait(false);
        _registry.Register(_name, _server);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _registry.Unregister(_name);
        await _server.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync() => _server.DisposeAsync();
}

/// <summary>Tracks the hosted MLLP listeners, for health checks and diagnostics.</summary>
public sealed class Hl7ListenerRegistry
{
    private readonly ConcurrentDictionary<string, MllpServer> _servers = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, FileListener> _fileListeners = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _failedFileListeners = new(StringComparer.Ordinal);

    /// <summary>Running MLLP listeners by name.</summary>
    public IReadOnlyDictionary<string, MllpServer> Servers => _servers;

    /// <summary>Running file listeners by name.</summary>
    public IReadOnlyDictionary<string, FileListener> FileListeners => _fileListeners;

    /// <summary>File listeners that stopped because of an unexpected error. They stay here until the host restarts.</summary>
    public IReadOnlyCollection<string> FailedFileListeners => [.. _failedFileListeners.Keys];

    internal void Register(string name, MllpServer server) => _servers[name] = server;

    internal void Unregister(string name) => _servers.TryRemove(name, out _);

    internal void RegisterFile(string name, FileListener listener) => _fileListeners[name] = listener;

    internal void UnregisterFile(string name) => _fileListeners.TryRemove(name, out _);

    internal void MarkFileFailed(string name)
    {
        _fileListeners.TryRemove(name, out _);
        _failedFileListeners[name] = true;
    }
}

/// <summary>
/// Reports healthy when every hosted MLLP listener is accepting connections and no hosted file listener has failed.
/// Register with <c>services.AddHealthChecks().AddCheck&lt;Hl7ListenerHealthCheck&gt;("hl7")</c>.
/// </summary>
public sealed class Hl7ListenerHealthCheck : IHealthCheck
{
    private readonly Hl7ListenerRegistry _registry;

    /// <summary>Creates the health check.</summary>
    public Hl7ListenerHealthCheck(Hl7ListenerRegistry registry) => _registry = registry;

    /// <inheritdoc />
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, object>(StringComparer.Ordinal);
        var down = new List<string>();
        foreach (var (name, server) in _registry.Servers)
        {
            data[name] = server.IsRunning ? $"running, {server.ActiveConnections} connections" : "stopped";
            if (!server.IsRunning)
            {
                down.Add(name);
            }
        }

        foreach (var name in _registry.FileListeners.Keys)
        {
            data[name] = "running";
        }

        foreach (var name in _registry.FailedFileListeners)
        {
            data[name] = "failed";
            down.Add(name);
        }

        var result = down.Count == 0
            ? HealthCheckResult.Healthy("All HL7 listeners are running.", data)
            : HealthCheckResult.Unhealthy("Stopped HL7 listeners: " + string.Join(", ", down), data: data);
        return Task.FromResult(result);
    }
}
