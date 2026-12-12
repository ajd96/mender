using System.Buffers;
using Mender.Hl7.Testing;

namespace Mender.Hl7.V2.Tests;

internal static class TestSupport
{
    public static Hl7Message Parse(string er7, Hl7ParseOptions? options = null)
    {
        var result = Hl7V2Parser.Default.Parse(er7, options);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        return result.Value;
    }

    public static Hl7Message Adt() => Parse(SyntheticMessages.AdtA01V251);

    public static string CorpusDirectory => Path.Combine(AppContext.BaseDirectory, "corpus", "v2");

    public static IReadOnlyList<string> CorpusFileList() =>
        Directory.EnumerateFiles(CorpusDirectory, "*.hl7", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(CorpusDirectory, f))
            .Order(StringComparer.Ordinal)
            .ToList();

    public static TheoryData<string> CorpusFiles()
    {
        var data = new TheoryData<string>();
        foreach (var file in CorpusFileList())
        {
            data.Add(file);
        }

        return data;
    }

    public static byte[] ReadCorpus(string relativePath) => File.ReadAllBytes(Path.Combine(CorpusDirectory, relativePath));

    /// <summary>Splits bytes into a multi-segment sequence, to exercise non-contiguous input.</summary>
    public static ReadOnlySequence<byte> Fragment(byte[] bytes, int chunk)
    {
        BufferSegment? first = null;
        BufferSegment? last = null;
        for (var i = 0; i < bytes.Length; i += chunk)
        {
            var memory = bytes.AsMemory(i, Math.Min(chunk, bytes.Length - i));
            if (first is null)
            {
                first = last = new BufferSegment(memory);
            }
            else
            {
                last = last!.Append(memory);
            }
        }

        return first is null ? ReadOnlySequence<byte>.Empty : new ReadOnlySequence<byte>(first, 0, last!, last!.Memory.Length);
    }

    private sealed class BufferSegment : ReadOnlySequenceSegment<byte>
    {
        public BufferSegment(ReadOnlyMemory<byte> memory) => Memory = memory;

        public BufferSegment Append(ReadOnlyMemory<byte> memory)
        {
            var next = new BufferSegment(memory) { RunningIndex = RunningIndex + Memory.Length };
            Next = next;
            return next;
        }
    }
}
