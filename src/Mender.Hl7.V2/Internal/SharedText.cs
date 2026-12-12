using System.Buffers;

namespace Mender.Hl7.V2.Internal;

/// <summary>
/// The read-only text of a message as received, held in a (possibly pooled) buffer and shared
/// between a message and its clones by reference counting. The text is never modified (ADR-014).
/// </summary>
internal sealed class SharedText
{
    private char[]? _buffer;
    private readonly bool _pooled;
    private int _refCount = 1;

    public SharedText(char[] buffer, int length, bool pooled)
    {
        _buffer = buffer;
        Length = length;
        _pooled = pooled;
    }

    public static SharedText FromString(string text) => new(text.ToCharArray(), text.Length, pooled: false);

    public int Length { get; }

    public ReadOnlySpan<char> Span
    {
        get
        {
            var b = _buffer ?? throw new ObjectDisposedException(nameof(Hl7Message));
            return b.AsSpan(0, Length);
        }
    }

    public ReadOnlySpan<char> Slice(int start, int length) => Span.Slice(start, length);

    public void AddRef()
    {
        if (Interlocked.Increment(ref _refCount) <= 1)
        {
            throw new ObjectDisposedException(nameof(Hl7Message));
        }
    }

    public void Release()
    {
        if (Interlocked.Decrement(ref _refCount) != 0)
        {
            return;
        }

        var b = Interlocked.Exchange(ref _buffer, null);
        if (_pooled && b is not null)
        {
            ArrayPool<char>.Shared.Return(b);
        }
    }
}
