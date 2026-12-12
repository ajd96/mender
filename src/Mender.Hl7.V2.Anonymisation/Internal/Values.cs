using System.Globalization;

namespace Mender.Hl7.V2.Anonymisation.Internal;

/// <summary>Date and postcode handling on value text.</summary>
internal static class Values
{
    /// <summary>
    /// Shifts an HL7 date or timestamp by whole days, keeping its precision: the date part (YYYY, YYYYMM or
    /// YYYYMMDD) changes and everything after it (time, fraction, offset) is kept as written.
    /// </summary>
    public static bool TryShiftDate(string text, int days, out string shifted)
    {
        shifted = string.Empty;
        var digits = LeadingDigits(text);
        int year, month = 7, day = 1;
        int length;
        if (digits >= 8)
        {
            length = 8;
        }
        else if (digits == 6)
        {
            length = 6;
            day = 15;
        }
        else if (digits == 4)
        {
            length = 4;
        }
        else
        {
            return false;
        }

        year = int.Parse(text.AsSpan(0, 4), CultureInfo.InvariantCulture);
        if (length >= 6)
        {
            month = int.Parse(text.AsSpan(4, 2), CultureInfo.InvariantCulture);
        }

        if (length == 8)
        {
            day = int.Parse(text.AsSpan(6, 2), CultureInfo.InvariantCulture);
        }

        if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        DateOnly date;
        try
        {
            date = new DateOnly(year, month, day).AddDays(days);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }

        var format = length switch { 8 => "yyyyMMdd", 6 => "yyyyMM", _ => "yyyy" };
        shifted = date.ToString(format, CultureInfo.InvariantCulture) + text[length..];
        return true;
    }

    /// <summary>The year of an HL7 date or timestamp.</summary>
    public static bool TryYear(string text, out string year)
    {
        year = string.Empty;
        if (LeadingDigits(text) < 4)
        {
            return false;
        }

        year = text[..4];
        return true;
    }

    /// <summary>The date part (YYYYMMDD) of a full date, for the leak check; null when the value has less precision.</summary>
    public static string? DatePart(string text) => LeadingDigits(text) >= 8 ? text[..8] : null;

    /// <summary>
    /// The outward code of a UK postcode: everything before the inward code, which is a digit and two
    /// letters at the end. Spaces and case are normalised.
    /// </summary>
    public static bool TryOutwardCode(string text, out string outward)
    {
        outward = string.Empty;
        var compact = NormalisePostcode(text);
        if (compact.Length is < 5 or > 7 ||
            !char.IsAsciiLetter(compact[0]) ||
            !char.IsAsciiDigit(compact[^3]) ||
            !char.IsAsciiLetter(compact[^2]) ||
            !char.IsAsciiLetter(compact[^1]) ||
            !compact.All(char.IsAsciiLetterOrDigit))
        {
            return false;
        }

        outward = compact[..^3];
        return true;
    }

    /// <summary>Upper case with spaces removed.</summary>
    public static string NormalisePostcode(string text) =>
        string.Concat(text.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();

    private static int LeadingDigits(string text)
    {
        var count = 0;
        while (count < text.Length && char.IsAsciiDigit(text[count]))
        {
            count++;
        }

        return count;
    }
}
