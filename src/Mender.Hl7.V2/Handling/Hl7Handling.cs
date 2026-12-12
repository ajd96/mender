namespace Mender.Hl7.V2;

/// <summary>What a receiver did with a message. Maps to ACK codes AA/AE/AR (or CA/CE/CR).</summary>
public enum Hl7Outcome
{
    /// <summary>Accepted: AA, or CA in enhanced mode.</summary>
    Accept = 0,

    /// <summary>Error while processing; the sender may retry: AE, or CE.</summary>
    Error = 1,

    /// <summary>Rejected; the sender should not retry as-is: AR, or CR.</summary>
    Reject = 2,
}

/// <summary>The result returned by an <see cref="IHl7MessageHandler"/>.</summary>
public sealed class HandlerResult
{
    private HandlerResult(Hl7Outcome outcome, string? errorText, string errorCode, IReadOnlyHl7Message? customAck)
    {
        Outcome = outcome;
        ErrorText = errorText;
        ErrorCode = errorCode;
        CustomAck = customAck;
    }

    /// <summary>The outcome.</summary>
    public Hl7Outcome Outcome { get; }

    /// <summary>Text for the ACK's error segment. Must not contain PHI.</summary>
    public string? ErrorText { get; }

    /// <summary>HL7 table 0357 error code for the ERR segment. Default <c>207</c> (application internal error).</summary>
    public string ErrorCode { get; }

    /// <summary>An ACK built by the handler, sent instead of the generated one.</summary>
    public IReadOnlyHl7Message? CustomAck { get; }

    /// <summary>Accept the message.</summary>
    public static HandlerResult Accept() => new(Hl7Outcome.Accept, null, Hl7ErrorCodes.ApplicationInternalError, null);

    /// <summary>Report an error; the sender may retry.</summary>
    public static HandlerResult Error(string? errorText = null, string errorCode = Hl7ErrorCodes.ApplicationInternalError) =>
        new(Hl7Outcome.Error, errorText, errorCode, null);

    /// <summary>Reject the message.</summary>
    public static HandlerResult Reject(string? errorText = null, string errorCode = Hl7ErrorCodes.ApplicationInternalError) =>
        new(Hl7Outcome.Reject, errorText, errorCode, null);

    /// <summary>Send this ACK instead of the generated one.</summary>
    public static HandlerResult WithAck(IReadOnlyHl7Message ack, Hl7Outcome outcome = Hl7Outcome.Accept)
    {
        ArgumentNullException.ThrowIfNull(ack);
        return new(outcome, null, Hl7ErrorCodes.ApplicationInternalError, ack);
    }
}

/// <summary>Everything a handler knows about an inbound message.</summary>
public sealed class Hl7InboundContext
{
    /// <summary>Creates a context.</summary>
    public Hl7InboundContext(Hl7Message message, string listener, string connectionId, string? remoteEndPoint)
    {
        ArgumentNullException.ThrowIfNull(message);
        Message = message;
        Listener = listener;
        ConnectionId = connectionId;
        RemoteEndPoint = remoteEndPoint;
    }

    /// <summary>The parsed message. Owned by the transport and disposed after the ACK is sent: clone it to keep it.</summary>
    public Hl7Message Message { get; }

    /// <summary>Name of the listener that received the message.</summary>
    public string Listener { get; }

    /// <summary>Identifier of the connection or file that carried the message.</summary>
    public string ConnectionId { get; }

    /// <summary>Remote address, when known.</summary>
    public string? RemoteEndPoint { get; }

    /// <summary>Warnings from parsing.</summary>
    public IReadOnlyList<Hl7Diagnostic> ParseDiagnostics => Message.Diagnostics;
}

/// <summary>Processes inbound messages for a listener.</summary>
public interface IHl7MessageHandler
{
    /// <summary>Handles one message and says how to acknowledge it.</summary>
    ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken cancellationToken);
}

/// <summary>HL7 table 0357 (message error condition) codes.</summary>
public static class Hl7ErrorCodes
{
#pragma warning disable CS1591
    public const string Success = "0";
    public const string SegmentSequenceError = "100";
    public const string RequiredFieldMissing = "101";
    public const string DataTypeError = "102";
    public const string TableValueNotFound = "103";
    public const string ValueTooLong = "104";
    public const string UnsupportedMessageType = "200";
    public const string UnsupportedEventCode = "201";
    public const string UnsupportedProcessingId = "202";
    public const string UnsupportedVersionId = "203";
    public const string UnknownKeyIdentifier = "204";
    public const string DuplicateKeyIdentifier = "205";
    public const string ApplicationRecordLocked = "206";
    public const string ApplicationInternalError = "207";
#pragma warning restore CS1591

    /// <summary>Returns the table 0357 description for a code.</summary>
    public static string Describe(string code) => code switch
    {
        Success => "Message accepted",
        SegmentSequenceError => "Segment sequence error",
        RequiredFieldMissing => "Required field missing",
        DataTypeError => "Data type error",
        TableValueNotFound => "Table value not found",
        ValueTooLong => "Value too long",
        UnsupportedMessageType => "Unsupported message type",
        UnsupportedEventCode => "Unsupported event code",
        UnsupportedProcessingId => "Unsupported processing id",
        UnsupportedVersionId => "Unsupported version id",
        UnknownKeyIdentifier => "Unknown key identifier",
        DuplicateKeyIdentifier => "Duplicate key identifier",
        ApplicationRecordLocked => "Application record locked",
        _ => "Application internal error",
    };
}
