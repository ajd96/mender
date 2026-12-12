using System.Text;
using Mender.Hl7.Testing;
using Mender.Hl7.V2;
using Mender.Hl7.V2.Ack;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;

BenchmarkSwitcher.FromAssembly(typeof(ParseBenchmarks).Assembly).Run(args);

/// <summary>NF-PERF-01: lazy ER7 parse of a ~2 KB ADT^A01 (target ≤ 2 µs, ≤ 3 allocations).</summary>
[MemoryDiagnoser]
public class ParseBenchmarks
{
    private string _text = string.Empty;
    private byte[] _bytes = [];

    [GlobalSetup]
    public void Setup()
    {
        // Pad the synthetic ADT to roughly 2 KB with extra OBX segments.
        var sb = new StringBuilder(SyntheticMessages.AdtA01V251);
        for (var i = 0; sb.Length < 2048; i++)
        {
            sb.Append("OBX|").Append(i + 2).Append("|ST|NOTE^Note^L||Padding value number ").Append(i).Append("||||||F\r");
        }

        _text = sb.ToString();
        _bytes = Encoding.UTF8.GetBytes(_text);
    }

    [Benchmark(Baseline = true)]
    public int ParseText()
    {
        using var m = Hl7V2Parser.Default.Parse(_text).Value!;
        return m.SegmentCount;
    }

    [Benchmark]
    public int ParseBytes()
    {
        using var m = Hl7V2Parser.Default.Parse(_bytes.AsSpan()).Value!;
        return m.SegmentCount;
    }

    [Benchmark]
    public string ParseAndReadOneField()
    {
        using var m = Hl7V2Parser.Default.Parse(_text).Value!;
        return m.Get("PID-5.1").Raw;
    }
}

/// <summary>NF-EDIT-02 and NF-EDIT-03: one Set (≤ 300 ns) and writing a message with 10 edits (≤ 5 µs).</summary>
[MemoryDiagnoser]
public class EditBenchmarks
{
    private static readonly string[] Paths =
        ["PID-5.1", "PID-5.2", "PID-3[2].1", "PID-11.3", "PV1-3.2", "NK1-2.1", "EVN-2", "ZPI-2", "PID-13", "OBX-5"];

    private Hl7Message _message = null!;

    [IterationSetup]
    public void Setup() => _message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;

    [IterationCleanup]
    public void Cleanup() => _message.Dispose();

    [Benchmark]
    public bool SetOneValue() => _message.Set("PID-5.1", "SMITH").Succeeded;

    [Benchmark]
    public string TenEditsThenWrite()
    {
        foreach (var path in Paths)
        {
            _message.Set(path, "EDITED").EnsureSucceeded();
        }

        return _message.ToEr7String();
    }

    [Benchmark]
    public string WriteUnedited() => _message.ToEr7String();
}

/// <summary>ACK generation cost.</summary>
[MemoryDiagnoser]
public class AckBenchmarks
{
    private Hl7Message _request = null!;

    [GlobalSetup]
    public void Setup() => _request = Hl7V2Parser.Default.Parse(SyntheticMessages.OruR01V23).Value!;

    [GlobalCleanup]
    public void Cleanup() => _request.Dispose();

    [Benchmark]
    public string CreateAck()
    {
        using var ack = AckFactory.Default.Create(_request, Hl7Outcome.Accept);
        return ack.ControlId;
    }
}
