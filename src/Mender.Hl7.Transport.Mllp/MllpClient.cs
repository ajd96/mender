using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Mender.Hl7.V2;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Mender.Hl7.Transport.Mllp;

/// <summary>Sends v2 messages over MLLP and returns the ACK.</summary>
public interface IMllpClient : IAsyncDisposable
{
    /// <summary>
    /// Sends one message and waits for its ACK. Connection failures before the message was sent are retried;
    /// failures after it may have been sent are returned (code <c>MLLP-0002</c>) unless
    /// <see cref="MllpClientOptions.RetryAfterSend"/> is on, because a retry could duplicate the message.
    /// </summary>
    ValueTask<Result<Hl7Message>> SendAndReceiveAckAsync(IReadOnlyHl7Message message, CancellationToken cancellationToken = default);
}

/// <summary>Diagnostic codes raised by the MLLP client.</summary>
public static class MllpDiagnosticCodes
{
#pragma warning disable CS1591
    public const string SendFailed = "MLLP-0001";
    public const string DeliveryUnknown = "MLLP-0002";
    public const string CircuitOpen = "MLLP-0003";
    public const string AckMismatch = "MLLP-0004";
    public const string AckUnparseable = "MLLP-0005";
#pragma warning restore CS1591
}

/// <summary>
/// An MLLP client with persistent pooled connections, ACK correlation on MSH-10, jittered retries,
/// a connect timeout and a circuit breaker. Thread-safe.
/// </summary>
public sealed class MllpClient : IMllpClient
{
    private readonly MllpClientOptions _options;
    private readonly IHl7V2Parser _parser;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _slots;
    private readonly ConcurrentBag<Connection> _idle = [];
    private int _consecutiveFailures;
    private long _circuitOpenUntil;
    private bool _disposed;

    /// <summary>Creates a client. Throws <see cref="ArgumentException"/> for invalid options.</summary>
    public MllpClient(MllpClientOptions options, IHl7V2Parser? parser = null, ILogger<MllpClient>? logger = null, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var errors = options.Validate();
        if (errors.Count > 0)
        {
            throw new ArgumentException($"Invalid MLLP client options for '{options.Name}': " + string.Join(" ", errors), nameof(options));
        }

        _options = options;
        _parser = parser ?? Hl7V2Parser.Default;
        _logger = logger ?? NullLogger<MllpClient>.Instance;
        _time = timeProvider ?? TimeProvider.System;
        _slots = new SemaphoreSlim(options.MaxConnections, options.MaxConnections);
    }

    /// <inheritdoc />
    public async ValueTask<Result<Hl7Message>> SendAndReceiveAckAsync(IReadOnlyHl7Message message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Volatile.Read(ref _circuitOpenUntil) > _time.GetTimestamp())
        {
            return Fail(MllpDiagnosticCodes.CircuitOpen, "The circuit breaker is open after repeated failures.");
        }

        var encoding = Hl7CharacterSets.ResolveForMessage(message) ?? _options.DefaultEncoding;
        var payload = encoding.GetBytes(message.ToEr7String());
        var controlId = message.ControlId;

        await _slots.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                Connection? connection = null;
                var sent = false;
                try
                {
                    connection = _idle.TryTake(out var idle) ? idle : await ConnectAsync(cancellationToken).ConfigureAwait(false);
                    MllpFraming.WriteFrame(connection.Writer, payload);
                    sent = true;
                    await connection.Writer.FlushAsync(cancellationToken).ConfigureAwait(false);

                    var ack = await ReadAckAsync(connection, cancellationToken).ConfigureAwait(false);
                    if (!ack.IsSuccess)
                    {
                        connection.Dispose();
                        connection = null;
                        RecordFailure();
                        return Result<Hl7Message>.Failure([
                            .. ack.Diagnostics,
                            Hl7Diagnostic.Error(MllpDiagnosticCodes.AckUnparseable, "The ACK could not be parsed."),
                        ]);
                    }

                    if (_options.ValidateAckControlId && ack.Value.Get("MSA-2").Text != controlId)
                    {
                        ack.Value.Dispose();
                        connection.Dispose();
                        connection = null;
                        RecordFailure();
                        return Fail(MllpDiagnosticCodes.AckMismatch, "MSA-2 of the ACK does not match MSH-10 of the message.");
                    }

                    _idle.Add(connection);
                    connection = null;
                    RecordSuccess();
                    return ack;
                }
                catch (Exception ex) when (IsTransient(ex) && !cancellationToken.IsCancellationRequested)
                {
                    connection?.Dispose();
                    RecordFailure();
                    MllpLog.SendAttemptFailed(_logger, ex, _options.Name, attempt + 1, _options.Host, _options.Port);
                    if (sent && !_options.RetryAfterSend)
                    {
                        return Fail(MllpDiagnosticCodes.DeliveryUnknown, "The connection failed after the message was sent; it may have been delivered.");
                    }

                    if (attempt >= _options.MaxRetries)
                    {
                        return Fail(MllpDiagnosticCodes.SendFailed, "The message could not be sent after retrying.");
                    }

                    await Task.Delay(Backoff(attempt), _time, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _slots.Release();
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _disposed = true;
        while (_idle.TryTake(out var connection))
        {
            connection.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    private async Task<Connection> ConnectAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.ConnectTimeout);
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(_options.Host, _options.Port, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            socket.Dispose();
            throw new TimeoutException("The connection attempt timed out.");
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        Stream stream = new NetworkStream(socket, ownsSocket: true);
        if (_options.Tls == TlsMode.Required)
        {
            var ssl = new SslStream(stream, leaveInnerStreamOpen: false);
            try
            {
                await ssl.AuthenticateAsClientAsync(
                    new SslClientAuthenticationOptions
                    {
                        TargetHost = _options.TargetHost ?? _options.Host,
                        ClientCertificates = _options.ClientCertificates,
                        RemoteCertificateValidationCallback = _options.ServerCertificateValidator,
                        CertificateRevocationCheckMode = _options.CheckCertificateRevocation ? X509RevocationMode.Online : X509RevocationMode.NoCheck,
                        EnabledSslProtocols = SslProtocols.None,
                    },
                    timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                await ssl.DisposeAsync().ConfigureAwait(false);
                throw new TimeoutException("The TLS handshake timed out.");
            }
            catch
            {
                await ssl.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            stream = ssl;
        }

        return new Connection(stream);
    }

    private async Task<Result<Hl7Message>> ReadAckAsync(Connection connection, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.AckTimeout);
        while (true)
        {
            ReadResult result;
            try
            {
                result = await connection.Reader.ReadAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("No ACK arrived within the timeout.");
            }

            var buffer = result.Buffer;
            Result<Hl7Message>? parsed = null;
            var tooLarge = false;
            try
            {
                var status = MllpFraming.TryReadFrame(ref buffer, _options.MaxFrameBytes, out var payload, out _);
                if (status == MllpFrameStatus.Frame)
                {
                    parsed = _parser.Parse(payload, _options.ParseOptions);
                }
                else if (status == MllpFrameStatus.FrameTooLarge)
                {
                    tooLarge = true;
                }
            }
            finally
            {
                connection.Reader.AdvanceTo(buffer.Start, buffer.End);
            }

            if (tooLarge)
            {
                throw new IOException("The ACK frame exceeds the size limit.");
            }

            if (parsed is { } p)
            {
                return p;
            }

            if (result.IsCompleted)
            {
                throw new IOException("The connection closed before an ACK arrived.");
            }
        }
    }

    private TimeSpan Backoff(int attempt)
    {
        var baseMs = _options.RetryBaseDelay.TotalMilliseconds * Math.Pow(2, attempt);
        var jitter = Random.Shared.NextDouble() * baseMs * 0.5;
        return TimeSpan.FromMilliseconds(Math.Min(baseMs + jitter, 30_000));
    }

    private void RecordSuccess() => Interlocked.Exchange(ref _consecutiveFailures, 0);

    private void RecordFailure()
    {
        var failures = Interlocked.Increment(ref _consecutiveFailures);
        if (failures >= _options.CircuitBreakerThreshold)
        {
            var until = _time.GetTimestamp() + (long)(_options.CircuitBreakerDuration.TotalSeconds * _time.TimestampFrequency);
            Volatile.Write(ref _circuitOpenUntil, until);
            Interlocked.Exchange(ref _consecutiveFailures, 0);
            MllpLog.CircuitOpened(_logger, _options.Name, failures);
        }
    }

    private static bool IsTransient(Exception ex) =>
        ex is IOException or SocketException or TimeoutException or AuthenticationException or ObjectDisposedException;

    private static Result<Hl7Message> Fail(string code, string message) =>
        Result<Hl7Message>.Failure(Hl7Diagnostic.Error(code, message));

    private sealed class Connection : IDisposable
    {
        private readonly Stream _stream;

        public Connection(Stream stream)
        {
            _stream = stream;
            Reader = PipeReader.Create(stream, new StreamPipeReaderOptions(leaveOpen: true));
            Writer = PipeWriter.Create(stream, new StreamPipeWriterOptions(leaveOpen: true));
        }

        public PipeReader Reader { get; }

        public PipeWriter Writer { get; }

        public void Dispose()
        {
            Reader.Complete();
            Writer.Complete();
            _stream.Dispose();
        }
    }
}
