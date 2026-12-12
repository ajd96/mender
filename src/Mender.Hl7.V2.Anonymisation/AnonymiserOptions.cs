namespace Mender.Hl7.V2.Anonymisation;

/// <summary>Options for <see cref="Anonymiser"/>.</summary>
public sealed class AnonymiserOptions
{
    /// <summary>Creates options with the key that drives pseudonyms and date offsets.</summary>
    public AnonymiserOptions(AnonymisationKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Key = key;
    }

    /// <summary>The secret key. Load it from configuration secrets (ADR-019).</summary>
    public AnonymisationKey Key { get; }

    /// <summary>
    /// The non-issuable range that NHS-number-shaped pseudonyms (any ten-digit result) are drawn from, with a
    /// valid Modulus 11 check digit. Only set a range that information governance has confirmed is never issued.
    /// When null (the default), ten-digit pseudonyms get an invalid check digit so they cannot match a real person.
    /// </summary>
    public NhsNumberRange? NhsNumberRange { get; init; }

    /// <summary>The largest date shift, in days, either way. The offset is never zero. Default 365.</summary>
    public int MaxDateShiftDays
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 36_500);
            field = value;
        }
    } = 365;

    /// <summary>The path whose first non-empty value identifies the patient for date offsets. Default <c>PID-3.1</c>, read before any rule runs.</summary>
    public string PatientIdentifierPath { get; init; } = "PID-3.1";

    /// <summary>True (the default) to fail any message whose output still holds a checked original value.</summary>
    public bool LeakCheck { get; init; } = true;

    /// <summary>Words shorter than this are not leak-checked, because they match too much unrelated text. Default 3.</summary>
    public int MinimumLeakWordLength
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            field = value;
        }
    } = 3;
}

/// <summary>An inclusive range of ten-digit NHS-number-shaped values that are never issued to patients.</summary>
public sealed record NhsNumberRange
{
    /// <summary>Creates a range.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A bound is not ten digits, the bounds are reversed, or the range holds fewer than 1,000 numbers.</exception>
    public NhsNumberRange(long first, long last)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(first, 1_000_000_000L);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(last, 9_999_999_999L);
        if (last - first < 999)
        {
            throw new ArgumentOutOfRangeException(nameof(last), "The range must hold at least 1,000 numbers.");
        }

        First = first;
        Last = last;
    }

    /// <summary>The lowest value.</summary>
    public long First { get; }

    /// <summary>The highest value.</summary>
    public long Last { get; }
}
