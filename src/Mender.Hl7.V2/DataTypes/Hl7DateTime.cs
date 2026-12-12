using System.Globalization;
using System.Text;

namespace Mender.Hl7.V2;

/// <summary>Precision of an HL7 date/time value.</summary>
public enum Hl7DateTimePrecision
{
#pragma warning disable CS1591
    Year = 4,
    Month = 6,
    Day = 8,
    Hour = 10,
    Minute = 12,
    Second = 14,
    FractionalSecond = 15,
#pragma warning restore CS1591
}

/// <summary>
/// An HL7 DTM (and TS.1) value, <c>YYYY[MM[DD[HH[MM[SS[.S[S[S[S]]]]]]]]][+/-ZZZZ]</c>,
/// keeping its precision and offset so it is written back exactly as it was read.
/// </summary>
public readonly struct Hl7DateTime : IEquatable<Hl7DateTime>
{
    private readonly string _fraction;

    private Hl7DateTime(int year, int month, int day, int hour, int minute, int second, string fraction, TimeSpan? offset, Hl7DateTimePrecision precision)
    {
        Year = year;
        Month = month;
        Day = day;
        Hour = hour;
        Minute = minute;
        Second = second;
        _fraction = fraction;
        Offset = offset;
        Precision = precision;
    }

    /// <summary>A date with day precision.</summary>
    public Hl7DateTime(int year, int month, int day)
        : this(Validate(year, month, day, 0, 0, 0), month, day, 0, 0, 0, string.Empty, null, Hl7DateTimePrecision.Day)
    {
    }

    /// <summary>A date and time with minute precision.</summary>
    public Hl7DateTime(int year, int month, int day, int hour, int minute, TimeSpan? offset = null)
        : this(Validate(year, month, day, hour, minute, 0), month, day, hour, minute, 0, string.Empty, offset, Hl7DateTimePrecision.Minute)
    {
    }

    /// <summary>A date and time with second precision.</summary>
    public Hl7DateTime(int year, int month, int day, int hour, int minute, int second, TimeSpan? offset = null)
        : this(Validate(year, month, day, hour, minute, second), month, day, hour, minute, second, string.Empty, offset, Hl7DateTimePrecision.Second)
    {
    }

#pragma warning disable CS1591
    public int Year { get; }
    public int Month { get; }
    public int Day { get; }
    public int Hour { get; }
    public int Minute { get; }
    public int Second { get; }
#pragma warning restore CS1591

    /// <summary>Fractional-second digits as written (1 to 4 digits), or empty.</summary>
    public string Fraction => _fraction ?? string.Empty;

    /// <summary>UTC offset, when the value carried one.</summary>
    public TimeSpan? Offset { get; }

    /// <summary>How precise the value is.</summary>
    public Hl7DateTimePrecision Precision { get; }

    /// <summary>Creates a value from a <see cref="DateTimeOffset"/> with second precision and its offset.</summary>
    public static Hl7DateTime FromDateTimeOffset(DateTimeOffset value, Hl7DateTimePrecision precision = Hl7DateTimePrecision.Second)
    {
        var fraction = precision == Hl7DateTimePrecision.FractionalSecond
            ? (value.Ticks % TimeSpan.TicksPerSecond / 1000).ToString("D4", CultureInfo.InvariantCulture)
            : string.Empty;
        return new Hl7DateTime(value.Year, value.Month, value.Day, value.Hour, value.Minute, value.Second, fraction, value.Offset, precision);
    }

    /// <summary>Parses DTM text. Returns false for invalid text or out-of-range parts.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out Hl7DateTime value)
    {
        value = default;
        text = text.Trim();
        TimeSpan? offset = null;
        var sign = text.IndexOfAny('+', '-');
        if (sign >= 0)
        {
            var off = text[(sign + 1)..];
            if (off.Length != 4
                || !int.TryParse(off[..2], NumberStyles.None, CultureInfo.InvariantCulture, out var oh)
                || !int.TryParse(off[2..], NumberStyles.None, CultureInfo.InvariantCulture, out var om)
                || oh > 14 || om > 59)
            {
                return false;
            }

            var span = new TimeSpan(oh, om, 0);
            offset = text[sign] == '-' ? -span : span;
            text = text[..sign];
        }

        var fraction = string.Empty;
        var dot = text.IndexOf('.');
        if (dot >= 0)
        {
            var f = text[(dot + 1)..];
            if (f.Length is < 1 or > 4 || !IsDigits(f) || dot != 14)
            {
                return false;
            }

            fraction = new string(f);
            text = text[..dot];
        }

        if (!IsDigits(text) || text.Length is not (4 or 6 or 8 or 10 or 12 or 14))
        {
            return false;
        }

        var year = Part(text, 0, 4);
        var month = text.Length >= 6 ? Part(text, 4, 2) : 1;
        var day = text.Length >= 8 ? Part(text, 6, 2) : 1;
        var hour = text.Length >= 10 ? Part(text, 8, 2) : 0;
        var minute = text.Length >= 12 ? Part(text, 10, 2) : 0;
        var second = text.Length >= 14 ? Part(text, 12, 2) : 0;
        if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) || hour > 23 || minute > 59 || second > 59)
        {
            return false;
        }

        var precision = fraction.Length > 0 ? Hl7DateTimePrecision.FractionalSecond : (Hl7DateTimePrecision)text.Length;
        value = new Hl7DateTime(year, month, day, hour, minute, second, fraction, offset, precision);
        return true;
    }

    /// <summary>Parses DTM text. Throws <see cref="FormatException"/> when invalid.</summary>
    public static Hl7DateTime Parse(ReadOnlySpan<char> text) =>
        TryParse(text, out var value) ? value : throw new FormatException("The text is not a valid HL7 date/time.");

    /// <summary>Converts to a <see cref="DateTimeOffset"/>, using <paramref name="assumedOffset"/> (default UTC) when the value had none.</summary>
    public DateTimeOffset ToDateTimeOffset(TimeSpan? assumedOffset = null)
    {
        var ticks = 0L;
        if (Fraction.Length > 0)
        {
            ticks = long.Parse(Fraction.PadRight(7, '0'), CultureInfo.InvariantCulture);
        }

        return new DateTimeOffset(Year, Month, Day, Hour, Minute, Second, Offset ?? assumedOffset ?? TimeSpan.Zero).AddTicks(ticks);
    }

    /// <summary>Writes the value at its own precision, e.g. <c>20240501</c> or <c>202405011230+0100</c>.</summary>
    public override string ToString()
    {
        if (Year == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(24);
        var inv = CultureInfo.InvariantCulture;
        sb.Append(Year.ToString("D4", inv));
        if (Precision >= Hl7DateTimePrecision.Month)
        {
            sb.Append(Month.ToString("D2", inv));
        }

        if (Precision >= Hl7DateTimePrecision.Day)
        {
            sb.Append(Day.ToString("D2", inv));
        }

        if (Precision >= Hl7DateTimePrecision.Hour)
        {
            sb.Append(Hour.ToString("D2", inv));
        }

        if (Precision >= Hl7DateTimePrecision.Minute)
        {
            sb.Append(Minute.ToString("D2", inv));
        }

        if (Precision >= Hl7DateTimePrecision.Second)
        {
            sb.Append(Second.ToString("D2", inv));
        }

        if (Precision == Hl7DateTimePrecision.FractionalSecond && Fraction.Length > 0)
        {
            sb.Append('.').Append(Fraction);
        }

        if (Offset is { } o)
        {
            sb.Append(o < TimeSpan.Zero ? '-' : '+');
            var abs = o.Duration();
            sb.Append(abs.Hours.ToString("D2", inv)).Append(abs.Minutes.ToString("D2", inv));
        }

        return sb.ToString();
    }

    /// <inheritdoc />
    public bool Equals(Hl7DateTime other) => string.Equals(ToString(), other.ToString(), StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Hl7DateTime other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(ToString());

#pragma warning disable CS1591
    public static bool operator ==(Hl7DateTime left, Hl7DateTime right) => left.Equals(right);
    public static bool operator !=(Hl7DateTime left, Hl7DateTime right) => !left.Equals(right);
#pragma warning restore CS1591

    private static int Validate(int year, int month, int day, int hour, int minute, int second)
    {
        // Throws ArgumentOutOfRangeException for impossible dates and times.
        _ = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified);
        return year;
    }

    private static int Part(ReadOnlySpan<char> text, int start, int length) =>
        int.Parse(text.Slice(start, length), NumberStyles.None, CultureInfo.InvariantCulture);

    private static bool IsDigits(ReadOnlySpan<char> text)
    {
        foreach (var c in text)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>Helpers for the HL7 NM (numeric) data type.</summary>
public static class Hl7Numeric
{
    /// <summary>
    /// Parses NM text (optional leading sign, digits, optional decimal point) into a <see cref="decimal"/>,
    /// which keeps the written scale (for example <c>1.50</c> stays <c>1.50</c>).
    /// </summary>
    public static bool TryParse(ReadOnlySpan<char> text, out decimal value)
    {
        text = text.Trim();
        if (text.IsEmpty)
        {
            value = 0;
            return false;
        }

        return decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>Formats a number as NM text with invariant culture.</summary>
    public static string Format(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}
