using System.Globalization;
using System.Text;

namespace Mender.Hl7.V2.Ack;

/// <summary>Which acknowledgement to build in enhanced mode.</summary>
public enum AckKind
{
    /// <summary>Application acknowledgement: AA/AE/AR (driven by MSH-16 in enhanced mode).</summary>
    Application = 0,

    /// <summary>Commit (accept) acknowledgement: CA/CE/CR (driven by MSH-15). Only used in enhanced mode.</summary>
    Commit = 1,
}

/// <summary>Options for building one ACK.</summary>
public sealed class AckOptions
{
    /// <summary>Default options.</summary>
    public static AckOptions Default { get; } = new();

    /// <summary>Application or commit ACK. Ignored in original mode, which always uses AA/AE/AR.</summary>
    public AckKind Kind { get; init; } = AckKind.Application;

    /// <summary>Text for the error segment. Must not contain PHI.</summary>
    public string? ErrorText { get; init; }

    /// <summary>HL7 table 0357 error code. Default <c>207</c>.</summary>
    public string ErrorCode { get; init; } = Hl7ErrorCodes.ApplicationInternalError;

    /// <summary>Where the error is, written to ERR-2 (v2.5+) or ERR-1 (earlier).</summary>
    public Hl7Path? ErrorLocation { get; init; }

    /// <summary>MSH-10 of the ACK. A new ID when omitted.</summary>
    public string? ControlId { get; init; }

    /// <summary>
    /// When false (the default) the ACK is addressed from the MSH as received, so handler edits to MSH
    /// never misdirect it. When true the current (possibly edited) MSH is used.
    /// </summary>
    public bool UseEditedHeader { get; init; }
}

/// <summary>Builds acknowledgements.</summary>
public interface IAckFactory
{
    /// <summary>Builds an ACK for <paramref name="request"/>.</summary>
    Hl7Message Create(IReadOnlyHl7Message request, Hl7Outcome outcome, AckOptions? options = null);
}

/// <summary>
/// Builds version-correct ACKs: swaps sender and receiver, copies MSH-10 into MSA-2,
/// sets MSH-9 to <c>ACK^{event}^ACK</c> where the version supports it, and writes ERR in the
/// shape of the message version. Works on the generic model, so it needs no typed models.
/// </summary>
public sealed class AckFactory : IAckFactory
{
    private static readonly Hl7Path s_sendingApp = Hl7Path.Create("MSH", 3);
    private static readonly Hl7Path s_sendingFacility = Hl7Path.Create("MSH", 4);
    private static readonly Hl7Path s_receivingApp = Hl7Path.Create("MSH", 5);
    private static readonly Hl7Path s_receivingFacility = Hl7Path.Create("MSH", 6);
    private static readonly Hl7Path s_trigger = Hl7Path.Create("MSH", 9, component: 2);
    private static readonly Hl7Path s_controlId = Hl7Path.Create("MSH", 10);
    private static readonly Hl7Path s_processingId = Hl7Path.Create("MSH", 11);
    private static readonly Hl7Path s_versionId = Hl7Path.Create("MSH", 12);
    private static readonly Hl7Path s_acceptAckType = Hl7Path.Create("MSH", 15);
    private static readonly Hl7Path s_appAckType = Hl7Path.Create("MSH", 16);
    private static readonly Hl7Path s_charset = Hl7Path.Create("MSH", 18);

    private readonly TimeProvider _time;

    /// <summary>Creates a factory using the system clock.</summary>
    public AckFactory()
        : this(null)
    {
    }

    /// <summary>Creates a factory with a specific clock (useful for tests).</summary>
    public AckFactory(TimeProvider? timeProvider) => _time = timeProvider ?? TimeProvider.System;

    /// <summary>A shared factory using the system clock.</summary>
    public static AckFactory Default { get; } = new();

    /// <inheritdoc />
    public Hl7Message Create(IReadOnlyHl7Message request, Hl7Outcome outcome, AckOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        options ??= AckOptions.Default;
        var header = !options.UseEditedHeader && request is Hl7Message concrete ? concrete.OriginalHeader : request;
        var version = header.Version;
        var d = header.Delimiters;
        var commit = IsEnhancedMode(header) && options.Kind == AckKind.Commit;
        var code = AckCode(outcome, commit);

        var trigger = header.Get(s_trigger).Text;
        string messageType;
        if (version.IsAtLeast(Hl7Version.V231))
        {
            messageType = trigger.Length > 0 ? $"ACK^{trigger}^ACK" : "ACK^^ACK";
        }
        else if (version.IsAtLeast(Hl7Version.V23) && trigger.Length > 0)
        {
            messageType = $"ACK^{trigger}";
        }
        else
        {
            messageType = "ACK";
        }

        var builder = Hl7MessageBuilder.Create(
            version,
            messageType,
            controlId: options.ControlId,
            delimiters: d,
            timestamp: _time.GetLocalNow());

        CopyRaw(builder, header, s_receivingApp, "MSH-3");
        CopyRaw(builder, header, s_receivingFacility, "MSH-4");
        CopyRaw(builder, header, s_sendingApp, "MSH-5");
        CopyRaw(builder, header, s_sendingFacility, "MSH-6");
        CopyRaw(builder, header, s_processingId, "MSH-11");
        CopyRaw(builder, header, s_versionId, "MSH-12");
        CopyRaw(builder, header, s_charset, "MSH-18");

        var requestControlId = header.Get(s_controlId).Text;
        var preV25 = !version.IsAtLeast(Hl7Version.V25);
        builder.AddSegment("MSA", msa =>
        {
            msa.Set("1", code).Set("2", requestControlId);
            if (outcome != Hl7Outcome.Accept && preV25 && !string.IsNullOrEmpty(options.ErrorText))
            {
                msa.Set("3", options.ErrorText);
            }
        });

        if (outcome != Hl7Outcome.Accept)
        {
            var description = Hl7ErrorCodes.Describe(options.ErrorCode);
            builder.AddSegment("ERR", err =>
            {
                if (preV25)
                {
                    // ERR-1 (ELD): segment ^ sequence ^ field ^ code&text&HL70357
                    var eld = new StringBuilder();
                    AppendLocation(eld, options.ErrorLocation, d, includeRepetitionAndComponents: false);
                    eld.Append(d.Component)
                        .Append(Hl7Escaping.Escape(options.ErrorCode, d)).Append(d.SubComponent)
                        .Append(Hl7Escaping.Escape(description, d)).Append(d.SubComponent)
                        .Append("HL70357");
                    err.Set("1", eld.ToString(), EscapeMode.Raw);
                }
                else
                {
                    if (options.ErrorLocation is not null)
                    {
                        var erl = new StringBuilder();
                        AppendLocation(erl, options.ErrorLocation, d, includeRepetitionAndComponents: true);
                        err.Set("2", erl.ToString(), EscapeMode.Raw);
                    }

                    var cwe = Hl7Escaping.Escape(options.ErrorCode, d) + d.Component + Hl7Escaping.Escape(description, d) + d.Component + "HL70357";
                    err.Set("3", cwe, EscapeMode.Raw);
                    err.Set("4", "E");
                    if (!string.IsNullOrEmpty(options.ErrorText))
                    {
                        err.Set("8", options.ErrorText);
                    }
                }
            });
        }

        var ack = builder.Build();
        Hl7Telemetry.AcksSent.Add(1, new KeyValuePair<string, object?>("hl7.ack.code", code));
        return ack;
    }

    /// <summary>True when MSH-15 or MSH-16 has a value (enhanced acknowledgement mode).</summary>
    public static bool IsEnhancedMode(IReadOnlyHl7Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return message.Get(s_acceptAckType).HasValue || message.Get(s_appAckType).HasValue;
    }

    /// <summary>
    /// Whether an ACK of <paramref name="kind"/> should be sent for <paramref name="outcome"/>.
    /// Original mode always sends an application ACK. Enhanced mode follows MSH-15 (commit) or MSH-16
    /// (application): AL always, NE never, ER only on error or reject, SU only on success. Empty means AL.
    /// </summary>
    public static bool ShouldSendAck(IReadOnlyHl7Message request, AckKind kind, Hl7Outcome outcome)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IsEnhancedMode(request))
        {
            return kind == AckKind.Application;
        }

        var type = request.Get(kind == AckKind.Commit ? s_acceptAckType : s_appAckType).Text.Trim().ToUpperInvariant();
        return type switch
        {
            "NE" => false,
            "ER" => outcome != Hl7Outcome.Accept,
            "SU" => outcome == Hl7Outcome.Accept,
            _ => true,
        };
    }

    /// <summary>The MSA-1 code for an outcome: AA/AE/AR, or CA/CE/CR for a commit ACK.</summary>
    public static string AckCode(Hl7Outcome outcome, bool commit) => (outcome, commit) switch
    {
        (Hl7Outcome.Accept, false) => "AA",
        (Hl7Outcome.Error, false) => "AE",
        (Hl7Outcome.Reject, false) => "AR",
        (Hl7Outcome.Accept, true) => "CA",
        (Hl7Outcome.Error, true) => "CE",
        _ => "CR",
    };

    private static void CopyRaw(Hl7MessageBuilder builder, IReadOnlyHl7Message header, Hl7Path from, string to)
    {
        var raw = header.Get(from).Raw;
        if (raw.Length > 0)
        {
            builder.SetRaw(to, raw);
        }
    }

    private static void AppendLocation(StringBuilder sb, Hl7Path? location, EncodingCharacters d, bool includeRepetitionAndComponents)
    {
        if (location is null)
        {
            sb.Append(d.Component).Append(d.Component);
            return;
        }

        var inv = CultureInfo.InvariantCulture;
        sb.Append(location.SegmentId)
            .Append(d.Component).Append(location.EffectiveSegmentOccurrence.ToString(inv))
            .Append(d.Component).Append(location.Field.ToString(inv));
        if (!includeRepetitionAndComponents)
        {
            return;
        }

        if (location.Repetition > 0 || location.Component > 0)
        {
            sb.Append(d.Component).Append(Math.Max(location.Repetition, 1).ToString(inv));
        }

        if (location.Component > 0)
        {
            sb.Append(d.Component).Append(location.Component.ToString(inv));
            if (location.SubComponent > 0)
            {
                sb.Append(d.Component).Append(location.SubComponent.ToString(inv));
            }
        }
    }
}
