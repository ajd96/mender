using System.Text;

namespace Mender.Hl7.V2.Tests;

/// <summary>WP-1.6 acceptance: a large batch file streams in constant memory.</summary>
public class LargeFileTests
{
    private const int MessageCount = 200_000;

    [Fact]
    public async Task Large_batch_file_streams_in_constant_memory()
    {
        await using var stream = new GeneratedBatchStream(MessageCount);
        var baseline = LiveBytes();
        long peak = 0;
        var count = 0;

        await foreach (var result in Hl7V2Parser.Default.ParseBatchAsync(stream, cancellationToken: TestContext.Current.CancellationToken))
        {
            Assert.True(result.IsSuccess);
            using (var message = result.Value)
            {
                Assert.Equal("2.5.1", message.Version.Value);
            }

            if (++count % 20_000 == 0)
            {
                peak = Math.Max(peak, LiveBytes() - baseline);
            }
        }

        Assert.Equal(MessageCount, count);
        Assert.True(stream.Position > 64L * 1024 * 1024, "The generated file should be larger than 64 MiB.");

        // The whole file is over 64 MiB; live memory must stay a small, fixed amount whatever its size.
        Assert.True(peak < 8L * 1024 * 1024, $"Live memory grew by {peak / 1024} KiB while streaming.");
    }

    private static long LiveBytes()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(forceFullCollection: true);
    }

    /// <summary>A read-only stream that generates a batch file on the fly, so the test never holds the file in memory.</summary>
    private sealed class GeneratedBatchStream : Stream
    {
        private readonly int _messages;
        private byte[] _chunk;
        private int _chunkOffset;
        private int _next;
        private long _position;

        public GeneratedBatchStream(int messages)
        {
            _messages = messages;
            _chunk = Encoding.ASCII.GetBytes("FHS|^~\\&|BATCHAPP|BATCHFAC|||20240503000000\rBHS|^~\\&|BATCHAPP|BATCHFAC|||20240503000000\r");
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var written = 0;
            while (written < buffer.Length)
            {
                if (_chunkOffset == _chunk.Length && !NextChunk())
                {
                    break;
                }

                var n = Math.Min(buffer.Length - written, _chunk.Length - _chunkOffset);
                _chunk.AsSpan(_chunkOffset, n).CopyTo(buffer[written..]);
                _chunkOffset += n;
                written += n;
            }

            _position += written;
            return written;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Read(buffer.Span));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromResult(Read(buffer, offset, count));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private bool NextChunk()
        {
            if (_next > _messages)
            {
                return false;
            }

            _chunk = _next == _messages
                ? Encoding.ASCII.GetBytes($"BTS|{_messages}\rFTS|1\r")
                : Encoding.ASCII.GetBytes(
                    $"MSH|^~\\&|A|B|C|D|20240503000001||ADT^A01^ADT_A01|B{_next:D8}|P|2.5.1\r" +
                    $"PID|1||{_next:D8}^^^HOSP^MR||BATCH^PATIENT^{_next}||19800101|U|||{_next} TEST STREET^^TESTTOWN^^TE1 1ST^GBR\r" +
                    "PV1|1|I|WARD1^BED2^ROOM3||||D001^DOCTOR^TEST|||MED||||||||V0001\r" +
                    "OBX|1|ST|NOTE^Note^L||A synthetic observation value that pads the message out to a realistic size||||||F\r");
            _chunkOffset = 0;
            _next++;
            return true;
        }
    }
}
