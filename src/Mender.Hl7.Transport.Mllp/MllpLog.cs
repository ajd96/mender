using Microsoft.Extensions.Logging;

namespace Mender.Hl7.Transport.Mllp;

/// <summary>Source-generated log messages. None of them include message content.</summary>
internal static partial class MllpLog
{
    [LoggerMessage(EventId = 1000, Level = LogLevel.Information, Message = "MLLP listener {Listener} started on {EndPoint} (TLS: {Tls})")]
    public static partial void Started(ILogger logger, string listener, string endPoint, TlsMode tls);

    [LoggerMessage(EventId = 1001, Level = LogLevel.Information, Message = "MLLP listener {Listener} stopped")]
    public static partial void Stopped(ILogger logger, string listener);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Debug, Message = "Connection {ConnectionId} opened from {Remote}")]
    public static partial void Connected(ILogger logger, string connectionId, string? remote);

    [LoggerMessage(EventId = 1003, Level = LogLevel.Debug, Message = "Connection {ConnectionId} closed")]
    public static partial void Disconnected(ILogger logger, string connectionId);

    [LoggerMessage(EventId = 1004, Level = LogLevel.Warning, Message = "Connection from {Remote} refused: address not allowed")]
    public static partial void RemoteNotAllowed(ILogger logger, string? remote);

    [LoggerMessage(EventId = 1005, Level = LogLevel.Warning, Message = "Connection from {Remote} refused: connection limit {Limit} reached")]
    public static partial void ConnectionLimit(ILogger logger, string? remote, int limit);

    [LoggerMessage(EventId = 1006, Level = LogLevel.Warning, Message = "Connection {ConnectionId}: TLS handshake failed")]
    public static partial void TlsFailed(ILogger logger, Exception exception, string connectionId);

    [LoggerMessage(EventId = 1007, Level = LogLevel.Information, Message = "Connection {ConnectionId}: idle or frame timeout, closing")]
    public static partial void Timeout(ILogger logger, string connectionId);

    [LoggerMessage(EventId = 1008, Level = LogLevel.Warning, Message = "Connection {ConnectionId}: discarded {Bytes} bytes outside a frame")]
    public static partial void Discarded(ILogger logger, string connectionId, long bytes);

    [LoggerMessage(EventId = 1009, Level = LogLevel.Warning, Message = "Connection {ConnectionId}: frame exceeds {Limit} bytes, closing")]
    public static partial void FrameTooLarge(ILogger logger, string connectionId, int limit);

    [LoggerMessage(EventId = 1010, Level = LogLevel.Warning, Message = "Connection {ConnectionId}: message could not be parsed ({Code}); no ACK sent")]
    public static partial void ParseFailed(ILogger logger, string connectionId, string code);

    [LoggerMessage(EventId = 1011, Level = LogLevel.Error, Message = "Connection {ConnectionId}: handler failed for {MessageType}; sending error ACK")]
    public static partial void HandlerFailed(ILogger logger, Exception exception, string connectionId, string messageType);

    [LoggerMessage(EventId = 1012, Level = LogLevel.Warning, Message = "Connection {ConnectionId}: connection error")]
    public static partial void ConnectionError(ILogger logger, Exception exception, string connectionId);

    [LoggerMessage(EventId = 1013, Level = LogLevel.Warning, Message = "MLLP listener {Listener}: accept failed")]
    public static partial void AcceptFailed(ILogger logger, Exception exception, string listener);

    [LoggerMessage(EventId = 2000, Level = LogLevel.Warning, Message = "MLLP client {Client}: attempt {Attempt} to {Host}:{Port} failed")]
    public static partial void SendAttemptFailed(ILogger logger, Exception exception, string client, int attempt, string host, int port);

    [LoggerMessage(EventId = 2001, Level = LogLevel.Warning, Message = "MLLP client {Client}: circuit opened after {Failures} consecutive failures")]
    public static partial void CircuitOpened(ILogger logger, string client, int failures);
}
