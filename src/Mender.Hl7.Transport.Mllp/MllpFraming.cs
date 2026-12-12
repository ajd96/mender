using System.Buffers;

namespace Mender.Hl7.Transport.Mllp;

/// <summary>Result of looking for one MLLP frame in a buffer.</summary>
public enum MllpFrameStatus
{
    /// <summary>No complete frame yet; read more bytes.</summary>
    Incomplete = 0,

    /// <summary>A complete frame was found.</summary>
    Frame = 1,

    /// <summary>The frame exceeds the size limit; the connection should be closed.</summary>
    FrameTooLarge = 2,
}

/// <summary>
/// MLLP framing: <c>0x0B</c> (start block), payload, <c>0x1C 0x0D</c> (end block, carriage return).
/// As MLLP Release 2 requires, bytes before a start block are discarded.
/// </summary>
public static class MllpFraming
{
    /// <summary>Start block, vertical tab.</summary>
    public const byte StartBlock = 0x0B;

    /// <summary>End block, file separator.</summary>
    public const byte EndBlock = 0x1C;

    /// <summary>Carriage return that follows the end block.</summary>
    public const byte CarriageReturn = 0x0D;

    /// <summary>MLLP Release 2 positive commit acknowledgement byte (ACK).</summary>
    public const byte CommitAck = 0x06;

    /// <summary>MLLP Release 2 negative commit acknowledgement byte (NAK).</summary>
    public const byte CommitNak = 0x15;

    /// <summary>
    /// Looks for one frame at the start of <paramref name="buffer"/>. On <see cref="MllpFrameStatus.Frame"/>,
    /// <paramref name="payload"/> holds the message bytes and <paramref name="buffer"/> is advanced past the frame.
    /// On <see cref="MllpFrameStatus.Incomplete"/>, leading bytes before a start block are dropped from
    /// <paramref name="buffer"/> and counted in <paramref name="discardedBytes"/>.
    /// </summary>
    /// <remarks>
    /// <paramref name="payload"/> points into the same memory as <paramref name="buffer"/>: with a
    /// <c>PipeReader</c>, use it before calling <c>AdvanceTo</c>.
    /// </remarks>
    public static MllpFrameStatus TryReadFrame(ref ReadOnlySequence<byte> buffer, int maxFrameBytes, out ReadOnlySequence<byte> payload, out long discardedBytes)
    {
        payload = default;
        discardedBytes = 0;

        var start = buffer.PositionOf(StartBlock);
        if (start is null)
        {
            discardedBytes = buffer.Length;
            buffer = buffer.Slice(buffer.End);
            return MllpFrameStatus.Incomplete;
        }

        discardedBytes = buffer.Slice(0, start.Value).Length;
        buffer = buffer.Slice(start.Value);

        var afterStart = buffer.Slice(1);
        var end = afterStart.PositionOf(EndBlock);
        if (end is null)
        {
            return afterStart.Length > maxFrameBytes ? MllpFrameStatus.FrameTooLarge : MllpFrameStatus.Incomplete;
        }

        var data = afterStart.Slice(0, end.Value);
        if (data.Length > maxFrameBytes)
        {
            return MllpFrameStatus.FrameTooLarge;
        }

        var afterEnd = afterStart.Slice(afterStart.GetPosition(1, end.Value));
        if (afterEnd.IsEmpty)
        {
            return MllpFrameStatus.Incomplete;
        }

        Span<byte> next = stackalloc byte[1];
        afterEnd.Slice(0, 1).CopyTo(next);
        payload = data;

        // The trailing CR is required; if a sender omits it, accept the frame and leave the byte for the next read.
        buffer = next[0] == CarriageReturn ? afterEnd.Slice(1) : afterEnd;
        return MllpFrameStatus.Frame;
    }

    /// <summary>Writes one frame around <paramref name="payload"/>.</summary>
    public static void WriteFrame(IBufferWriter<byte> writer, ReadOnlySpan<byte> payload)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var span = writer.GetSpan(payload.Length + 3);
        span[0] = StartBlock;
        payload.CopyTo(span[1..]);
        span[payload.Length + 1] = EndBlock;
        span[payload.Length + 2] = CarriageReturn;
        writer.Advance(payload.Length + 3);
    }

    /// <summary>Returns a framed copy of <paramref name="payload"/>.</summary>
    public static byte[] Frame(ReadOnlySpan<byte> payload)
    {
        var bytes = new byte[payload.Length + 3];
        bytes[0] = StartBlock;
        payload.CopyTo(bytes.AsSpan(1));
        bytes[^2] = EndBlock;
        bytes[^1] = CarriageReturn;
        return bytes;
    }
}
