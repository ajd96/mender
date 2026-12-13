using Mender.Hl7.V2;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Mender.Hl7.Transport.Mllp.Kestrel;

/// <summary>Runs MLLP on a Kestrel endpoint (design section 10, ADR-007).</summary>
/// <remarks>
/// Kestrel owns the socket: TLS (<c>UseHttps</c>), connection limits and address filtering are configured on Kestrel.
/// Each connection runs an <see cref="MllpConnectionProcessor"/>, so frames, ACKs, timeouts, logs and telemetry are
/// the same as on <see cref="MllpServer"/>.
/// </remarks>
public static class Hl7MllpListenOptionsExtensions
{
    /// <summary>
    /// Makes the endpoint an MLLP listener. Call it last on the endpoint: it handles the connection and calls no
    /// further middleware. Plain TCP is refused on a non-loopback endpoint unless TLS is configured first with
    /// <c>UseHttps</c> or <see cref="MllpKestrelOptions.AllowInsecureTransport"/> is set.
    /// </summary>
    /// <param name="listenOptions">The Kestrel endpoint.</param>
    /// <param name="handler">The message handler; null to resolve <see cref="IHl7MessageHandler"/> from the application's services.</param>
    /// <param name="configure">Configures the listener.</param>
    /// <returns>The endpoint, for chaining.</returns>
    public static ListenOptions UseHl7Mllp(this ListenOptions listenOptions, IHl7MessageHandler? handler = null, Action<MllpKestrelOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(listenOptions);
        var options = new MllpKestrelOptions();
        configure?.Invoke(options);
        var errors = options.Validate();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"Invalid MLLP options for '{options.Name}': " + string.Join(" ", errors));
        }

        var services = listenOptions.ApplicationServices;
        var tls = listenOptions.IsTls();
        if (!tls && !options.AllowInsecureTransport && !listenOptions.IsLoopback())
        {
            throw new InvalidOperationException(
                $"Invalid MLLP options for '{options.Name}': plain TCP is only allowed on loopback. Call UseHttps before UseHl7Mllp, or set AllowInsecureTransport on an isolated network.");
        }

        var resolved = handler ?? services.GetRequiredService<IHl7MessageHandler>();
        var logger = services.GetService<ILoggerFactory>()?.CreateLogger("Mender.Hl7.Transport.Mllp.Kestrel") ?? NullLogger.Instance;
        var processor = new MllpConnectionProcessor(
            options.ToConnectionOptions(),
            resolved,
            services.GetService<IHl7V2Parser>(),
            services.GetService<V2.Ack.IAckFactory>(),
            logger,
            services.GetService<TimeProvider>());
        KestrelLog.Endpoint(logger, options.Name, listenOptions.ToString() ?? string.Empty, tls);
        listenOptions.Use(_ => connection => RunAsync(processor, connection, logger));
        return listenOptions;
    }

    private static async Task RunAsync(MllpConnectionProcessor processor, ConnectionContext connection, ILogger logger)
    {
        var id = processor.Name + "-" + connection.ConnectionId;
        Hl7Telemetry.MllpActiveConnections.Add(1);
        KestrelLog.Connected(logger, id, connection.RemoteEndPoint?.ToString());
        try
        {
            await processor.ProcessAsync(connection.Transport.Input, connection.Transport.Output, id, connection.RemoteEndPoint, connection.ConnectionClosed).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (connection.ConnectionClosed.IsCancellationRequested)
        {
            // Peer closed or the server is stopping.
        }
#pragma warning disable CA1031 // A failing connection must never take down the endpoint.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            KestrelLog.ConnectionError(logger, ex, id);
        }
        finally
        {
            Hl7Telemetry.MllpActiveConnections.Add(-1);
            KestrelLog.Disconnected(logger, id);
        }
    }

    // Kestrel has no public TLS flag on an endpoint, but UseHttps switches its display scheme to https.
    private static bool IsTls(this ListenOptions listenOptions) =>
        listenOptions.ToString()?.StartsWith("https:", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsLoopback(this ListenOptions listenOptions) =>
        listenOptions.IPEndPoint is { } ip && System.Net.IPAddress.IsLoopback(ip.Address);
}
