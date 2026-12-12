using System.Buffers;
using System.Text;

namespace Mender.Hl7.Transport.Mllp.Tests;

public class MllpFramingTests
{
    private static byte[] Bytes(string s) => Encoding.ASCII.GetBytes(s);

    [Fact]
    public void A_complete_frame_is_read_and_consumed()
    {
        var buffer = new ReadOnlySequence<byte>(MllpFraming.Frame(Bytes("MSH|A")));
        Assert.Equal(MllpFrameStatus.Frame, MllpFraming.TryReadFrame(ref buffer, 1024, out var payload, out var discarded));
        Assert.Equal("MSH|A", Encoding.ASCII.GetString(payload.ToArray()));
        Assert.Equal(0, discarded);
        Assert.True(buffer.IsEmpty);
    }

    [Fact]
    public void Bytes_before_the_start_block_are_discarded()
    {
        var data = Bytes("junk").Concat(MllpFraming.Frame(Bytes("X"))).ToArray();
        var buffer = new ReadOnlySequence<byte>(data);
        Assert.Equal(MllpFrameStatus.Frame, MllpFraming.TryReadFrame(ref buffer, 1024, out var payload, out var discarded));
        Assert.Equal(4, discarded);
        Assert.Equal("X", Encoding.ASCII.GetString(payload.ToArray()));
    }

    [Fact]
    public void Partial_frames_are_incomplete_and_keep_their_bytes()
    {
        var framed = MllpFraming.Frame(Bytes("MSH|PARTIAL"));
        var buffer = new ReadOnlySequence<byte>(framed.AsMemory(0, framed.Length - 2));
        Assert.Equal(MllpFrameStatus.Incomplete, MllpFraming.TryReadFrame(ref buffer, 1024, out _, out _));
        Assert.Equal(framed.Length - 2, buffer.Length);

        var noCr = new ReadOnlySequence<byte>(framed.AsMemory(0, framed.Length - 1));
        Assert.Equal(MllpFrameStatus.Incomplete, MllpFraming.TryReadFrame(ref noCr, 1024, out _, out _));
    }

    [Fact]
    public void Garbage_without_a_start_block_is_all_discarded()
    {
        var buffer = new ReadOnlySequence<byte>(Bytes("no frame here"));
        Assert.Equal(MllpFrameStatus.Incomplete, MllpFraming.TryReadFrame(ref buffer, 1024, out _, out var discarded));
        Assert.Equal(13, discarded);
        Assert.True(buffer.IsEmpty);
    }

    [Fact]
    public void Two_frames_in_one_buffer_are_read_in_turn()
    {
        var data = MllpFraming.Frame(Bytes("ONE")).Concat(MllpFraming.Frame(Bytes("TWO"))).ToArray();
        var buffer = new ReadOnlySequence<byte>(data);
        Assert.Equal(MllpFrameStatus.Frame, MllpFraming.TryReadFrame(ref buffer, 1024, out var first, out _));
        Assert.Equal("ONE", Encoding.ASCII.GetString(first.ToArray()));
        Assert.Equal(MllpFrameStatus.Frame, MllpFraming.TryReadFrame(ref buffer, 1024, out var second, out _));
        Assert.Equal("TWO", Encoding.ASCII.GetString(second.ToArray()));
        Assert.True(buffer.IsEmpty);
    }

    [Fact]
    public void Oversized_frames_are_reported_with_or_without_an_end_block()
    {
        var complete = new ReadOnlySequence<byte>(MllpFraming.Frame(new byte[100]));
        Assert.Equal(MllpFrameStatus.FrameTooLarge, MllpFraming.TryReadFrame(ref complete, 10, out _, out _));

        var open = new ReadOnlySequence<byte>(new byte[] { MllpFraming.StartBlock }.Concat(new byte[100]).ToArray());
        Assert.Equal(MllpFrameStatus.FrameTooLarge, MllpFraming.TryReadFrame(ref open, 10, out _, out _));
    }

    [Fact]
    public void A_missing_trailing_CR_is_tolerated()
    {
        var data = new byte[] { MllpFraming.StartBlock, (byte)'A', MllpFraming.EndBlock, (byte)'Z' };
        var buffer = new ReadOnlySequence<byte>(data);
        Assert.Equal(MllpFrameStatus.Frame, MllpFraming.TryReadFrame(ref buffer, 1024, out var payload, out _));
        Assert.Equal("A", Encoding.ASCII.GetString(payload.ToArray()));
        Assert.Equal(1, buffer.Length);
    }

    [Fact]
    public void WriteFrame_wraps_the_payload()
    {
        var writer = new ArrayBufferWriter<byte>();
        MllpFraming.WriteFrame(writer, Bytes("MSH"));
        Assert.Equal(new byte[] { 0x0B, (byte)'M', (byte)'S', (byte)'H', 0x1C, 0x0D }, writer.WrittenSpan.ToArray());
    }

    [Fact]
    public void Random_chunking_never_changes_the_frames_found()
    {
        var random = new Random(7);
        var messages = Enumerable.Range(0, 20).Select(i => $"MSH|^~\\&|M{i}|{new string('x', random.Next(0, 300))}").ToList();
        var stream = messages.SelectMany(m => Bytes("noise").Concat(MllpFraming.Frame(Bytes(m)))).ToArray();

        var found = new List<string>();
        var pending = Array.Empty<byte>();
        var offset = 0;
        while (offset < stream.Length)
        {
            var take = Math.Min(random.Next(1, 64), stream.Length - offset);
            pending = pending.Concat(stream.Skip(offset).Take(take)).ToArray();
            offset += take;
            var buffer = new ReadOnlySequence<byte>(pending);
            while (MllpFraming.TryReadFrame(ref buffer, 4096, out var payload, out _) == MllpFrameStatus.Frame)
            {
                found.Add(Encoding.ASCII.GetString(payload.ToArray()));
            }

            pending = buffer.ToArray();
        }

        Assert.Equal(messages, found);
    }
}
