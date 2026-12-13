using Microsoft.Extensions.Logging;

namespace Mender.Hl7.Transport.Mllp.Kestrel;

/// <summary>Source-generated log messages. None of them include message content.</summary>
internal static partial class KestrelLog
{
    [LoggerMessage(EventId = 1100, Level = LogLevel.Information, Message = "MLLP listener {Listener} configured on Kestrel endpoint {EndPoint} (TLS: {Tls})")]
    public static partial void Endpoint(ILogger logger, string listener, string endPoint, bool tls);

    [LoggerMessage(EventId = 1101, Level = LogLevel.Debug, Message = "Connection {ConnectionId} opened from {Remote}")]
    public static partial void Connected(ILogger logger, string connectionId, string? remote);

    [LoggerMessage(EventId = 1102, Level = LogLevel.Debug, Message = "Connection {ConnectionId} closed")]
    public static partial void Disconnected(ILogger logger, string connectionId);

    [LoggerMessage(EventId = 1103, Level = LogLevel.Warning, Message = "Connection {ConnectionId}: connection error")]
    public static partial void ConnectionError(ILogger logger, Exception exception, string connectionId);
}
