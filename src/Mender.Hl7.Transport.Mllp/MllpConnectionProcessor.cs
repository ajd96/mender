using System.Buffers;
using System.Diagnostics;
using System.IO.Pipelines;
using System.Net;
using System.Text;
using Mender.Hl7.V2;
using Mender.Hl7.V2.Ack;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Mender.Hl7.Transport.Mllp;

/// <summary>Per-connection settings for <see cref="MllpConnectionProcessor"/>.</summary>
public sealed class MllpConnectionOptions
{
    /// <summary>Listener name, used in logs, traces, metrics and <see cref="Hl7InboundContext.Listener"/>.</summary>
    public string Name { get; set; } = "mllp";

    /// <summary>Largest frame accepted; a larger frame closes the connection.</summary>
    public int MaxFrameBytes { get; set; } = 16 * 1024 * 1024;

    /// <summary>How long a connection may be idle between frames before it is closed.</summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>How long a started frame may take to complete before the connection is closed.</summary>
    public TimeSpan FrameTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Parser options for inbound messages.</summary>
    public Hl7ParseOptions ParseOptions { get; set; } = new();

    /// <summary>Encoding for ACKs when MSH-18 names none.</summary>
    public Encoding DefaultEncoding { get; set; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Returns configuration problems; empty when the options are valid.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Name))
        {
            errors.Add("Name is required.");
        }

        if (MaxFrameBytes <= 0)
        {
            errors.Add("MaxFrameBytes must be positive.");
        }

        if (IdleTimeout <= TimeSpan.Zero || FrameTimeout <= TimeSpan.Zero)
        {
            errors.Add("Timeouts must be positive.");
        }

        if (ParseOptions is null || DefaultEncoding is null)
        {
            errors.Add("ParseOptions and DefaultEncoding are required.");
        }

        return errors;
    }
}

/// <summary>
/// Runs the MLLP exchange on one connection that is already open: reads frames, parses each message, calls the
/// handler and writes the ACK. Messages are handled in order, and the next frame is not read until the current one
/// is acknowledged. <see cref="MllpServer"/> uses it on its own sockets; hosts such as Kestrel use it on theirs.
/// </summary>
public sealed class MllpConnectionProcessor
{
    private readonly MllpConnectionOptions _options;
    private readonly IHl7MessageHandler _handler;
    private readonly IHl7V2Parser _parser;
    private readonly IAckFactory _ackFactory;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;

    /// <summary>Creates a processor. Throws <see cref="ArgumentException"/> for invalid options.</summary>
    public MllpConnectionProcessor(
        MllpConnectionOptions options,
        IHl7MessageHandler handler,
        IHl7V2Parser? parser = null,
        IAckFactory? ackFactory = null,
        ILogger? logger = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(handler);
        var errors = options.Validate();
        if (errors.Count > 0)
        {
            throw new ArgumentException("Invalid MLLP connection options: " + string.Join(" ", errors), nameof(options));
        }

        _options = options;
        _handler = handler;
        _parser = parser ?? Hl7V2Parser.Default;
        _time = timeProvider ?? TimeProvider.System;
        _ackFactory = ackFactory ?? new AckFactory(_time);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>The listener name.</summary>
    public string Name => _options.Name;

    /// <summary>
    /// Handles frames until the peer closes the connection, a timeout or oversize frame closes it, or
    /// <paramref name="cancellationToken"/> is cancelled. Does not complete the reader or writer.
    /// </summary>
    /// <param name="reader">The connection's input.</param>
    /// <param name="writer">The connection's output.</param>
    /// <param name="connectionId">An id for logs and <see cref="Hl7InboundContext.ConnectionId"/>.</param>
    /// <param name="remote">The peer's address, if known.</param>
    /// <param name="cancellationToken">Stops processing.</param>
    public async Task ProcessAsync(PipeReader reader, PipeWriter writer, string connectionId, EndPoint? remote, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(connectionId);
        var remoteText = remote?.ToString();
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
                    MllpLog.Timeout(_logger, connectionId);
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
                        MllpLog.Discarded(_logger, connectionId, discarded);
                    }

                    if (status == MllpFrameStatus.Incomplete)
                    {
                        break;
                    }

                    if (status == MllpFrameStatus.FrameTooLarge)
                    {
                        MllpLog.FrameTooLarge(_logger, connectionId, _options.MaxFrameBytes);
                        close = true;
                        break;
                    }

                    var ack = await ProcessFrameAsync(payload, connectionId, remoteText, cancellationToken).ConfigureAwait(false);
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

    private async Task<byte[]?> ProcessFrameAsync(ReadOnlySequence<byte> payload, string id, string? remote, CancellationToken cancellationToken)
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
            result = await _handler.HandleAsync(new Hl7InboundContext(message, _options.Name, id, remote), cancellationToken).ConfigureAwait(false);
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
}
