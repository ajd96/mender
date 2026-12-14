namespace Mender.Hl7.V2.Internal;

/// <summary>
/// Shares the strings for short, highly repetitive tokens (segment IDs, version numbers) across parses,
/// so parsing does not allocate a new <c>"PID"</c> for every message. A fixed-size, lossy table: a slot
/// collision just allocates. Reads and writes of a reference are atomic, so no locking is needed.
/// </summary>
internal static class ShortStringCache
{
    private const int MaxLength = 8;
    private static readonly string?[] s_slots = new string?[1024];

    public static string Get(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return string.Empty;
        }

        if (text.Length > MaxLength)
        {
            return new string(text);
        }

        var slot = string.GetHashCode(text) & (s_slots.Length - 1);
        var cached = s_slots[slot];
        if (cached is not null && text.SequenceEqual(cached))
        {
            return cached;
        }

        var created = new string(text);
        s_slots[slot] = created;
        return created;
    }
}
