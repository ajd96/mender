namespace Mender.Hl7;

/// <summary>
/// Masks values that may contain protected health information (PHI) before they reach logs,
/// traces, diagnostics or the change log.
/// </summary>
public interface IPhiRedactor
{
    /// <summary>Returns a safe representation of <paramref name="value"/>.</summary>
    /// <param name="value">The sensitive value.</param>
    /// <param name="category">Optional hint such as a path (<c>PID-5</c>) or a data class.</param>
    string Redact(ReadOnlySpan<char> value, string? category = null);
}

/// <summary>
/// The default redactor: replaces every value with a fixed marker that shows only its length.
/// </summary>
public sealed class MaskingPhiRedactor : IPhiRedactor
{
    /// <summary>Shared instance.</summary>
    public static MaskingPhiRedactor Instance { get; } = new();

    /// <inheritdoc />
    public string Redact(ReadOnlySpan<char> value, string? category = null) =>
        value.IsEmpty ? string.Empty : $"[REDACTED:{value.Length}]";
}
