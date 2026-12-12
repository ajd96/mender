namespace Mender.Hl7;

/// <summary>How serious a diagnostic is.</summary>
public enum Hl7DiagnosticSeverity
{
    /// <summary>Informational only; processing is unaffected.</summary>
    Information = 0,

    /// <summary>Something non-conformant was accepted (lenient mode) or a policy warned.</summary>
    Warning = 1,

    /// <summary>Processing could not complete as requested.</summary>
    Error = 2,
}

/// <summary>
/// A problem found while parsing, editing, validating or transporting a message.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Message"/> is a fixed description that never contains field values, so diagnostics
/// can be logged safely. Values that help debugging go in <see cref="SensitiveArguments"/>,
/// which <see cref="ToString"/> never prints.
/// </para>
/// <para><see cref="Code"/> values are stable, for example <c>HL7V2-PARSE-0001</c>.</para>
/// </remarks>
/// <param name="Code">Stable diagnostic code.</param>
/// <param name="Severity">Severity.</param>
/// <param name="Message">Fixed description without any message content.</param>
/// <param name="Location">Optional location such as a segment or path (<c>PID-3[2].1</c>). Never contains values.</param>
public sealed record Hl7Diagnostic(string Code, Hl7DiagnosticSeverity Severity, string Message, string? Location = null)
{
    /// <summary>
    /// Optional values that may contain protected health information. Never logged by <see cref="ToString"/>.
    /// </summary>
    public IReadOnlyDictionary<string, string?>? SensitiveArguments { get; init; }

    /// <summary>Creates an error diagnostic.</summary>
    public static Hl7Diagnostic Error(string code, string message, string? location = null) =>
        new(code, Hl7DiagnosticSeverity.Error, message, location);

    /// <summary>Creates a warning diagnostic.</summary>
    public static Hl7Diagnostic Warning(string code, string message, string? location = null) =>
        new(code, Hl7DiagnosticSeverity.Warning, message, location);

    /// <summary>Creates an informational diagnostic.</summary>
    public static Hl7Diagnostic Info(string code, string message, string? location = null) =>
        new(code, Hl7DiagnosticSeverity.Information, message, location);

    /// <summary>Returns a PHI-free description: code, severity, location and message.</summary>
    public override string ToString() =>
        Location is null
            ? $"{Code} {Severity}: {Message}"
            : $"{Code} {Severity} at {Location}: {Message}";
}
