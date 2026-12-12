using System.Globalization;

namespace Mender.Hl7.V2;

/// <summary>
/// An HL7 v2 version identifier, as found in MSH-12.1 (for example <c>2.5.1</c>).
/// Unknown version strings are kept as they are.
/// </summary>
public readonly record struct Hl7Version : IComparable<Hl7Version>
{
    private readonly string? _value;

    /// <summary>Creates a version from its MSH-12 text.</summary>
    public Hl7Version(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        _value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>The version text, e.g. <c>2.5.1</c>. Empty for <see cref="Unknown"/>.</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>True when no version is known.</summary>
    public bool IsUnknown => string.IsNullOrEmpty(_value);

    /// <summary>True when this is one of the 15 versions the library supports.</summary>
    public bool IsSupported => Array.IndexOf(s_supported, Value) >= 0;

    /// <summary>No version, or MSH-12 was empty.</summary>
    public static Hl7Version Unknown => default;

#pragma warning disable CS1591
    public static Hl7Version V21 { get; } = new("2.1");
    public static Hl7Version V22 { get; } = new("2.2");
    public static Hl7Version V23 { get; } = new("2.3");
    public static Hl7Version V231 { get; } = new("2.3.1");
    public static Hl7Version V24 { get; } = new("2.4");
    public static Hl7Version V25 { get; } = new("2.5");
    public static Hl7Version V251 { get; } = new("2.5.1");
    public static Hl7Version V26 { get; } = new("2.6");
    public static Hl7Version V27 { get; } = new("2.7");
    public static Hl7Version V271 { get; } = new("2.7.1");
    public static Hl7Version V28 { get; } = new("2.8");
    public static Hl7Version V281 { get; } = new("2.8.1");
    public static Hl7Version V282 { get; } = new("2.8.2");
    public static Hl7Version V29 { get; } = new("2.9");
    public static Hl7Version V291 { get; } = new("2.9.1");
#pragma warning restore CS1591

    private static readonly string[] s_supported =
    [
        "2.1", "2.2", "2.3", "2.3.1", "2.4", "2.5", "2.5.1", "2.6", "2.7", "2.7.1", "2.8", "2.8.1", "2.8.2", "2.9", "2.9.1",
    ];

    /// <summary>All supported versions, oldest first.</summary>
    public static IReadOnlyList<Hl7Version> Supported { get; } = Array.ConvertAll(s_supported, v => new Hl7Version(v));

    /// <summary>
    /// Compares versions numerically (2.10 sorts after 2.9). Unknown sorts first.
    /// Non-numeric parts compare as text.
    /// </summary>
    public int CompareTo(Hl7Version other)
    {
        var a = Value.Split('.');
        var b = other.Value.Split('.');
        var n = Math.Max(a.Length, b.Length);
        for (var i = 0; i < n; i++)
        {
            var pa = i < a.Length ? a[i] : "0";
            var pb = i < b.Length ? b[i] : "0";
            var aIsNum = int.TryParse(pa, NumberStyles.None, CultureInfo.InvariantCulture, out var na);
            var bIsNum = int.TryParse(pb, NumberStyles.None, CultureInfo.InvariantCulture, out var nb);
            var c = aIsNum && bIsNum ? na.CompareTo(nb) : string.CompareOrdinal(pa, pb);
            if (c != 0)
            {
                return c;
            }
        }

        return 0;
    }

    /// <summary>True when this version is at least <paramref name="other"/>.</summary>
    public bool IsAtLeast(Hl7Version other) => !IsUnknown && CompareTo(other) >= 0;

#pragma warning disable CS1591
    public static bool operator <(Hl7Version left, Hl7Version right) => left.CompareTo(right) < 0;
    public static bool operator >(Hl7Version left, Hl7Version right) => left.CompareTo(right) > 0;
    public static bool operator <=(Hl7Version left, Hl7Version right) => left.CompareTo(right) <= 0;
    public static bool operator >=(Hl7Version left, Hl7Version right) => left.CompareTo(right) >= 0;
#pragma warning restore CS1591

    /// <summary>Returns the version text.</summary>
    public override string ToString() => IsUnknown ? "unknown" : Value;
}
