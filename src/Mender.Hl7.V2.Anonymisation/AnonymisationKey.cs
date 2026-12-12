using System.Security.Cryptography;

namespace Mender.Hl7.V2.Anonymisation;

/// <summary>
/// The secret key behind pseudonyms and date offsets (ADR-019). Load it from a configuration secret,
/// never from a transform file. The same key always gives the same output, so records still link;
/// a different key gives unrelated output.
/// </summary>
public sealed class AnonymisationKey
{
    /// <summary>The shortest key accepted, in bytes.</summary>
    public const int MinimumLength = 32;

    private readonly byte[] _key;

    private AnonymisationKey(byte[] key) => _key = key;

    /// <summary>Creates a key from raw bytes. The bytes are copied.</summary>
    /// <exception cref="ArgumentException">The key is shorter than <see cref="MinimumLength"/> bytes.</exception>
    public static AnonymisationKey FromBytes(ReadOnlySpan<byte> key)
    {
        if (key.Length < MinimumLength)
        {
            throw new ArgumentException("An anonymisation key must be at least 32 bytes.", nameof(key));
        }

        return new AnonymisationKey(key.ToArray());
    }

    /// <summary>Creates a key from Base64 text, as it is usually stored in a secret store.</summary>
    /// <exception cref="ArgumentException">The text is not Base64, or decodes to fewer than <see cref="MinimumLength"/> bytes.</exception>
    public static AnonymisationKey FromBase64(string base64)
    {
        ArgumentNullException.ThrowIfNull(base64);
        var buffer = new byte[(base64.Length * 3 / 4) + 3];
        if (!Convert.TryFromBase64String(base64, buffer, out var written))
        {
            throw new ArgumentException("The anonymisation key is not valid Base64.", nameof(base64));
        }

        try
        {
            return FromBytes(buffer.AsSpan(0, written));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    /// <summary>Creates a new random key, for tests and one-off runs where linkage across runs is not needed.</summary>
    public static AnonymisationKey CreateRandom() => new(RandomNumberGenerator.GetBytes(MinimumLength));

    /// <summary>Never shows the key.</summary>
    public override string ToString() => "AnonymisationKey(hidden)";

    internal void Hash(ReadOnlySpan<byte> data, Span<byte> destination) => HMACSHA256.HashData(_key, data, destination);
}
