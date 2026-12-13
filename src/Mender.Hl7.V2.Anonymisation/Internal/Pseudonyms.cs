using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Mender.Hl7.V2.Anonymisation.Internal;

/// <summary>Keyed, shape-keeping pseudonyms and per-patient date offsets.</summary>
internal sealed class Pseudonyms(AnonymisationKey key, NhsNumberRange? nhsRange)
{
    private const int HashLength = 32;

    /// <summary>
    /// The pseudonym for a value: each digit becomes a digit, each letter a letter of the same case, and other
    /// characters are kept. A ten-digit result is NHS-number-shaped and handled by <see cref="NhsNumber"/>.
    /// </summary>
    public string Pseudonymise(string value)
    {
        if (value.Length == 10 && value.All(char.IsAsciiDigit))
        {
            return NhsNumber(value);
        }

        var stream = new KeyStream(this, "pseudonym", value);
        var result = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            result.Append(c switch
            {
                _ when char.IsAsciiDigit(c) => (char)('0' + (stream.Next() % 10)),
                _ when char.IsAsciiLetterUpper(c) => (char)('A' + (stream.Next() % 26)),
                _ when char.IsAsciiLetterLower(c) => (char)('a' + (stream.Next() % 26)),
                _ when char.IsLetterOrDigit(c) => char.IsUpper(c) ? (char)('A' + (stream.Next() % 26)) : char.IsDigit(c) ? (char)('0' + (stream.Next() % 10)) : (char)('a' + (stream.Next() % 26)),
                _ => c,
            });
        }

        return result.ToString();
    }

    /// <summary>
    /// A ten-digit pseudonym. With a range, a number in it with a valid Modulus 11 check digit;
    /// without one, nine keyed digits and a check digit that is always invalid.
    /// </summary>
    public string NhsNumber(string value)
    {
        var stream = new KeyStream(this, "nhs-number", value);
        if (nhsRange is { } range)
        {
            var span = (ulong)(range.Last - range.First + 1);
            for (var attempt = 0; attempt < 1000; attempt++)
            {
                var candidate = range.First + (long)(stream.NextUInt64() % span);
                var text = candidate.ToString(CultureInfo.InvariantCulture);
                if (CheckDigit(text.AsSpan(0, 9)) == text[9] - '0')
                {
                    return text;
                }
            }

            // A range of 1,000 or more numbers practically always yields one; this is a safe fallback.
            return InvalidCheckDigitNumber(stream);
        }

        return InvalidCheckDigitNumber(stream);
    }

    /// <summary>The date offset for a patient: nonzero, within plus or minus <paramref name="maxDays"/>.</summary>
    public int DateOffset(string patientId, int maxDays)
    {
        var stream = new KeyStream(this, "date-offset", patientId);
        var n = (int)(stream.NextUInt64() % (ulong)(2 * maxDays));
        return n < maxDays ? -(n + 1) : n - maxDays + 1;
    }

    /// <summary>The Modulus 11 check digit for nine digits, or 10 when no check digit makes the number valid.</summary>
    internal static int CheckDigit(ReadOnlySpan<char> nineDigits)
    {
        var sum = 0;
        for (var i = 0; i < 9; i++)
        {
            sum += (nineDigits[i] - '0') * (10 - i);
        }

        var check = 11 - (sum % 11);
        return check == 11 ? 0 : check;
    }

    /// <summary>True when ten digits carry a valid Modulus 11 check digit.</summary>
    internal static bool IsValidNhsNumber(ReadOnlySpan<char> digits) =>
        digits.Length == 10 && CheckDigit(digits[..9]) is var check && check < 10 && check == digits[9] - '0';

    private static string InvalidCheckDigitNumber(KeyStream stream)
    {
        Span<char> digits = stackalloc char[10];
        for (var i = 0; i < 9; i++)
        {
            digits[i] = (char)('0' + (stream.Next() % 10));
        }

        // The first digit of an issued NHS number is never 0 in practice; keep it nonzero so the shape is realistic.
        if (digits[0] == '0')
        {
            digits[0] = '9';
        }

        var valid = CheckDigit(digits[..9]);
        var check = valid == 10 ? stream.Next() % 10 : (valid + 1 + (stream.Next() % 9)) % 10;
        digits[9] = (char)('0' + check);
        return new string(digits);
    }

    private void Hash(ReadOnlySpan<byte> data, Span<byte> destination) => key.Hash(data, destination);

    /// <summary>An HMAC-SHA256 stream over (domain, counter, value), extended block by block.</summary>
    private sealed class KeyStream
    {
        private readonly Pseudonyms _owner;
        private readonly byte[] _input;
        private readonly byte[] _block = new byte[HashLength];
        private int _counter;
        private int _position = HashLength;

        public KeyStream(Pseudonyms owner, string domain, string value)
        {
            _owner = owner;
            var domainBytes = Encoding.UTF8.GetByteCount(domain);
            var valueBytes = Encoding.UTF8.GetByteCount(value);
            _input = new byte[4 + domainBytes + 1 + valueBytes];
            Encoding.UTF8.GetBytes(domain, _input.AsSpan(4));
            Encoding.UTF8.GetBytes(value, _input.AsSpan(4 + domainBytes + 1));
        }

        public int Next()
        {
            if (_position == HashLength)
            {
                BinaryPrimitives.WriteInt32BigEndian(_input, _counter++);
                _owner.Hash(_input, _block);
                _position = 0;
            }

            return _block[_position++];
        }

        public ulong NextUInt64()
        {
            ulong result = 0;
            for (var i = 0; i < 8; i++)
            {
                result = (result << 8) | (uint)Next();
            }

            return result;
        }
    }
}
