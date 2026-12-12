using Microsoft.Extensions.Logging;

namespace Mender.Hl7.Transport.File;

/// <summary>Source-generated log messages. None include message content or file names, which senders choose and may hold identifiers.</summary>
internal static partial class FileLog
{
    [LoggerMessage(EventId = 3000, Level = LogLevel.Information, Message = "File listener {Listener} started")]
    public static partial void Started(ILogger logger, string listener);

    [LoggerMessage(EventId = 3001, Level = LogLevel.Information, Message = "File listener {Listener} stopped")]
    public static partial void Stopped(ILogger logger, string listener);

    [LoggerMessage(EventId = 3002, Level = LogLevel.Information, Message = "File listener {Listener}: file {FileId} processed, {Accepted} of {Messages} messages accepted ({Outcome})")]
    public static partial void Processed(ILogger logger, string listener, string fileId, int accepted, int messages, FileOutcome outcome);

    [LoggerMessage(EventId = 3003, Level = LogLevel.Error, Message = "File listener {Listener}: handler failed for {MessageType} in file {FileId}")]
    public static partial void HandlerFailed(ILogger logger, Exception exception, string listener, string messageType, string fileId);

    [LoggerMessage(EventId = 3004, Level = LogLevel.Warning, Message = "File listener {Listener}: a file could not be read or moved; it will be retried")]
    public static partial void IoFailed(ILogger logger, Exception exception, string listener);

    [LoggerMessage(EventId = 3005, Level = LogLevel.Warning, Message = "File listener {Listener}: the file watcher failed; falling back to polling")]
    public static partial void WatcherFailed(ILogger logger, Exception exception, string listener);

    [LoggerMessage(EventId = 3006, Level = LogLevel.Warning, Message = "File listener {Listener}: scan failed")]
    public static partial void ScanFailed(ILogger logger, Exception exception, string listener);
}
