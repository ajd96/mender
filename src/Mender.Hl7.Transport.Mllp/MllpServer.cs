using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipelines;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Mender.Hl7.V2;
using Mender.Hl7.V2.Ack;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Mender.Hl7.Transport.Mllp;

/// <summary>
/// An MLLP listener. Each connection reads frames through a <see cref="PipeReader"/>, parses each message,
/// calls the handler, and writes the ACK. Messages on one connection are handled in order, and the next
/// frame is not read until the current one is acknowledged, which gives natural backpressure.
/// </summary>
public sealed class MllpServer : IAsyncDisposable
{
    private readonly MllpServerOptions _options;
    private readonly IHl7MessageHandler _handler;
    private readonly IHl7V2Parser _parser;
    private readonly IAckFactory _ackFactory;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, Task> _connections = new();
    private readonly HashSet<IPAddress> _allowed = [];
    private Socket? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;
    private SemaphoreSlim? _slots;
    private long _connectionCounter;

    /// <summary>Creates a server. Call <see cref="StartAsync"/> to begin listening.</summary>
    public MllpServer(
        MllpServerOptions options,
        IHl7MessageHandler handler,
        IHl7V2Parser? parser = null,
        IAckFactory? ackFactory = null,
        ILogger<MllpServer>? logger = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(handler);
        _options = options;
        _handler = handler;
        _parser = parser ?? Hl7V2Parser.Default;
        _time = timeProvider ?? TimeProvider.System;
        _ackFactory = ackFactory ?? new AckFactory(_time);
        _logger = logger ?? NullLogger<MllpServer>.Instance;
    }

    /// <summary>Listener name.</summary>
    public string Name => _options.Name;

    /// <summary>The bound address and port, once started. Useful with port 0.</summary>
    public IPEndPoint? LocalEndPoint => _listener?.LocalEndPoint as IPEndPoint;

    /// <summary>True while accepting connections.</summary>
    public bool IsRunning => _acceptLoop is { IsCompleted: false };

    /// <summary>Open connections.</summary>
    public int ActiveConnections => _connections.Count;

    /// <summary>Validates the options, binds and starts accepting. Throws <see cref="InvalidOperationException"/> for invalid options.</summary>
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_listener is not null)
        {
            throw new InvalidOperationException("The server is already started.");
        }

        var errors = _options.Validate();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"Invalid MLLP server options for '{_options.Name}': " + string.Join(" ", errors));
        }

        _options.TryGetBindAddress(out var address);
        _allowed.Clear();
        foreach (var a in _options.AllowedRemoteAddresses)
        {
            _allowed.Add(Normalize(IPAddress.Parse(a)));
        }

        var endpoint = new IPEndPoint(address!, _options.Port);
        var listener = new Socket(endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            if (endpoint.AddressFamily == AddressFamily.InterNetworkV6 && endpoint.Address.Equals(IPAddress.IPv6Any))
            {
                listener.DualMode = true;
            }

            listener.Bind(endpoint);
            listener.Listen(_options.Backlog);
        }
        catch
        {
            listener.Dispose();
            throw;
        }

        _listener = listener;
        _cts = new CancellationTokenSource();
        _slots = new SemaphoreSlim(_options.MaxConnections, _options.MaxConnections);
        var token = _cts.Token;
        _acceptLoop = Task.Run(() => AcceptLoopAsync(token), CancellationToken.None);
        MllpLog.Started(_logger, _options.Name, LocalEndPoint?.ToString() ?? endpoint.ToString(), _options.Tls);
        return Task.CompletedTask;
    }

    /// <summary>Stops accepting, closes connections and waits for in-flight messages to finish.</summary>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts is null)
        {
            return;
        }

        await cts.CancelAsync().ConfigureAwait(false);
        _listener?.Dispose();
        try
        {
            if (_acceptLoop is not null)
            {
                await _acceptLoop.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            await Task.WhenAll(_connections.Values).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Stop requested to give up waiting.
        }
        finally
        {
            cts.Dispose();
            _listener = null;
            _acceptLoop = null;
            MllpLog.Stopped(_logger, _options.Name);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        var listener = _listener!;
        var slots = _slots!;
        while (!cancellationToken.IsCancellationRequested)
        {
            Socket client;
            try
            {
                client = await listener.AcceptAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException ex)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                MllpLog.AcceptFailed(_logger, ex, _options.Name);
                continue;
            }

            var remote = client.RemoteEndPoint as IPEndPoint;
            if (_allowed.Count > 0 && (remote is null || !_allowed.Contains(Normalize(remote.Address))))
            {
                MllpLog.RemoteNotAllowed(_logger, remote?.ToString());
                client.Dispose();
                continue;
            }

            if (!slots.Wait(0, CancellationToken.None))
            {
                MllpLog.ConnectionLimit(_logger, remote?.ToString(), _options.MaxConnections);
                client.Dispose();
                continue;
            }

            var id = $"{_options.Name}-{Interlocked.Increment(ref _connectionCounter)}";
            var task = HandleConnectionAsync(client, id, remote, cancellationToken);
            _connections[id] = task;
            _ = task.ContinueWith(
                completed =>
                {
                    _connections.TryRemove(id, out _);
                    slots.Release();
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private async Task HandleConnectionAsync(Socket socket, string id, IPEndPoint? remote, CancellationToken cancellationToken)
    {
        await Task.Yield();
        Hl7Telemetry.MllpActiveConnections.Add(1);
        socket.NoDelay = true;
        Stream stream = new NetworkStream(socket, ownsSocket: true);
        try
        {
            if (_options.Tls == TlsMode.Required)
            {
                var ssl = new SslStream(stream, leaveInnerStreamOpen: false);
                stream = ssl;
                using var handshake = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                handshake.CancelAfter(_options.HandshakeTimeout);
                await ssl.AuthenticateAsServerAsync(
                    new SslServerAuthenticationOptions
                    {
                        ServerCertificate = _options.ServerCertificate,
                        ClientCertificateRequired = _options.RequireClientCertificate,
                        CertificateRevocationCheckMode = _options.CheckCertificateRevocation ? X509RevocationMode.Online : X509RevocationMode.NoCheck,
                        RemoteCertificateValidationCallback = _options.ClientCertificateValidator,
                        EnabledSslProtocols = SslProtocols.None, // operating system default: TLS 1.2 and 1.3
                    },
                    handshake.Token).ConfigureAwait(false);
            }

            MllpLog.Connected(_logger, id, remote?.ToString());
            var reader = PipeReader.Create(stream, new StreamPipeReaderOptions(leaveOpen: true));
            var writer = PipeWriter.Create(stream, new StreamPipeWriterOptions(leaveOpen: true));
            try
            {
                await ProcessConnectionAsync(reader, writer, id, remote, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await reader.CompleteAsync().ConfigureAwait(false);
                await writer.CompleteAsync().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Server stopping.
        }
        catch (AuthenticationException ex)
        {
            MllpLog.TlsFailed(_logger, ex, id);
        }
        catch (OperationCanceledException ex)
        {
            MllpLog.TlsFailed(_logger, ex, id);
        }
#pragma warning disable CA1031 // A failing connection must never take down the listener.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            MllpLog.ConnectionError(_logger, ex, id);
        }
        finally
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            Hl7Telemetry.MllpActiveConnections.Add(-1);
            MllpLog.Disconnected(_logger, id);
        }
    }

    private async Task ProcessConnectionAsync(PipeReader reader, PipeWriter writer, string id, IPEndPoint? remote, CancellationToken cancellationToken)
    {
        long pending = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            ReadResult result;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(pending > 0 ? _options.FrameTimeout : _options.IdleTimeout);
                try
                {
                    result = await reader.ReadAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    MllpLog.Timeout(_logger, id);
                    return;
                }
            }

            var buffer = result.Buffer;
            var close = false;
            try
            {
                while (true)
                {
                    var status = MllpFraming.TryReadFrame(ref buffer, _options.MaxFrameBytes, out var payload, out var discarded);
                    if (discarded > 0)
                    {
                        MllpLog.Discarded(_logger, id, discarded);
                    }

                    if (status == MllpFrameStatus.Incomplete)
                    {
                        break;
                    }

                    if (status == MllpFrameStatus.FrameTooLarge)
                    {
                        MllpLog.FrameTooLarge(_logger, id, _options.MaxFrameBytes);
                        close = true;
                        break;
                    }

                    var ack = await ProcessFrameAsync(payload, id, remote, cancellationToken).ConfigureAwait(false);
                    if (ack is not null)
                    {
                        MllpFraming.WriteFrame(writer, ack);
                        var flush = await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
                        if (flush.IsCompleted)
                        {
                            close = true;
                            break;
                        }
                    }
                }

                pending = buffer.Length;
            }
            finally
            {
                reader.AdvanceTo(buffer.Start, buffer.End);
            }

            if (close || result.IsCompleted)
            {
                return;
            }
        }
    }

    private async Task<byte[]?> ProcessFrameAsync(ReadOnlySequence<byte> payload, string id, IPEndPoint? remote, CancellationToken cancellationToken)
    {
        var started = _time.GetTimestamp();
        using var activity = Hl7Telemetry.ActivitySource.StartActivity("hl7.mllp.receive", ActivityKind.Server);
        activity?.SetTag("hl7.listener", _options.Name);

        var parsed = _parser.Parse(payload, _options.ParseOptions);
        if (!parsed.IsSuccess)
        {
            var code = parsed.Diagnostics.Count > 0 ? parsed.Diagnostics[^1].Code : "unknown";
            MllpLog.ParseFailed(_logger, id, code);
            activity?.SetStatus(ActivityStatusCode.Error, code);
            return null;
        }

        using var message = parsed.Value;
        activity?.SetTag("hl7.message_type", message.MessageType);
        activity?.SetTag("hl7.version", message.Version.ToString());

        HandlerResult result;
        try
        {
            result = await _handler.HandleAsync(new Hl7InboundContext(message, _options.Name, id, remote?.ToString()), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // A handler failure must become an error ACK, whatever it is.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            MllpLog.HandlerFailed(_logger, ex, id, message.MessageType);
            result = HandlerResult.Error("Application internal error.");
        }

        var kind = AckFactory.IsEnhancedMode(message) ? AckKind.Commit : AckKind.Application;
        if (result.CustomAck is null && !AckFactory.ShouldSendAck(message, kind, result.Outcome))
        {
            return null;
        }

        byte[] bytes;
        if (result.CustomAck is { } custom)
        {
            bytes = Encode(custom);
        }
        else
        {
            using var ack = _ackFactory.Create(message, result.Outcome, new AckOptions
            {
                Kind = kind,
                ErrorText = result.ErrorText,
                ErrorCode = result.ErrorCode,
            });
            bytes = Encode(ack);
        }

        Hl7Telemetry.MllpProcessingDuration.Record(
            _time.GetElapsedTime(started).TotalMilliseconds,
            new KeyValuePair<string, object?>("hl7.listener", _options.Name));
        return bytes;
    }

    private byte[] Encode(IReadOnlyHl7Message message)
    {
        var encoding = Hl7CharacterSets.ResolveForMessage(message) ?? _options.DefaultEncoding;
        return encoding.GetBytes(message.ToEr7String());
    }

    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
