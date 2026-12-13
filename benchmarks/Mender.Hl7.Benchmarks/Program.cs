using System.Text;
using Mender.Hl7.Testing;
using Mender.Hl7.V2;
using Mender.Hl7.V2.Ack;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;

if (args.Length > 0 && args[0] == "latency")
{
    return await LatencyTest.RunAsync(args[1..]);
}

BenchmarkSwitcher.FromAssembly(typeof(ParseBenchmarks).Assembly).Run(args);
return 0;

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

/// <summary>
/// NF-EDIT-02 and NF-EDIT-03: one Set on a freshly parsed message (≤ 300 ns, 1 allocation) and writing a message
/// that carries 10 edits (≤ 5 µs). Each invocation works on a batch of freshly parsed messages prepared in
/// IterationSetup, so parsing is not measured and every Set is a first write to its field.
/// </summary>
[MemoryDiagnoser]
public class EditBenchmarks
{
    private const int Batch = 2_000;

    private static readonly string[] Paths =
        ["PID-5.1", "PID-5.2", "PID-3[2].1", "PID-11.3", "PV1-3.2", "NK1-2.1", "EVN-2", "ZPI-2", "PID-13", "OBX-5"];

    private readonly Hl7Message[] _messages = new Hl7Message[Batch];

    [IterationSetup(Targets = [nameof(SetOneValue), nameof(TenEdits)])]
    public void ParseFresh()
    {
        for (var i = 0; i < Batch; i++)
        {
            _messages[i] = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;
        }
    }

    [IterationSetup(Target = nameof(WriteTenEdits))]
    public void ParseAndEdit()
    {
        ParseFresh();
        foreach (var message in _messages)
        {
            foreach (var path in Paths)
            {
                message.Set(path, "EDITED").EnsureSucceeded();
            }
        }
    }

    [IterationCleanup]
    public void Cleanup()
    {
        foreach (var message in _messages)
        {
            message.Dispose();
        }
    }

    /// <summary>NF-EDIT-02: one Set.</summary>
    [Benchmark(OperationsPerInvoke = Batch)]
    public int SetOneValue()
    {
        var ok = 0;
        foreach (var message in _messages)
        {
            ok += message.Set("PID-5.1", "SMITH").Succeeded ? 1 : 0;
        }

        return ok;
    }

    /// <summary>Ten Set calls on one message.</summary>
    [Benchmark(OperationsPerInvoke = Batch)]
    public int TenEdits()
    {
        var ok = 0;
        foreach (var message in _messages)
        {
            foreach (var path in Paths)
            {
                ok += message.Set(path, "EDITED").Succeeded ? 1 : 0;
            }
        }

        return ok;
    }

    /// <summary>NF-EDIT-03: serialising a message that carries 10 edits.</summary>
    [Benchmark(OperationsPerInvoke = Batch)]
    public int WriteTenEdits()
    {
        var length = 0;
        foreach (var message in _messages)
        {
            length += message.ToEr7String().Length;
        }

        return length;
    }
}

/// <summary>Writing an unedited message (the byte-copy path).</summary>
[MemoryDiagnoser]
public class WriteBenchmarks
{
    private Hl7Message _message = null!;

    [GlobalSetup]
    public void Setup() => _message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;

    [GlobalCleanup]
    public void Cleanup() => _message.Dispose();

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

/// <summary>
/// NF-PERF-02 indicator: messages per second through a loopback MLLP server with ACKs, from 16 concurrent
/// pooled client connections. Throughput = OperationsPerInvoke / Mean. The target (20,000/s) is for 8 cores.
/// </summary>
[MemoryDiagnoser]
public class MllpThroughputBenchmarks
{
    private const int Clients = 16;
    private const int PerClient = 250;

    private sealed class AcceptAll : IHl7MessageHandler
    {
        public ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(HandlerResult.Accept());
    }

    private Mender.Hl7.Transport.Mllp.MllpServer _server = null!;
    private Mender.Hl7.Transport.Mllp.MllpClient[] _clients = [];
    private Hl7Message _message = null!;

    [GlobalSetup]
    public void Setup()
    {
        _server = new Mender.Hl7.Transport.Mllp.MllpServer(
            new Mender.Hl7.Transport.Mllp.MllpServerOptions { BindAddress = "127.0.0.1", Port = 0, Tls = Mender.Hl7.Transport.Mllp.TlsMode.None },
            new AcceptAll());
        _server.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
        _clients = Enumerable.Range(0, Clients)
            .Select(_ => new Mender.Hl7.Transport.Mllp.MllpClient(new Mender.Hl7.Transport.Mllp.MllpClientOptions
            {
                Host = "127.0.0.1",
                Port = _server.LocalEndPoint!.Port,
                Tls = Mender.Hl7.Transport.Mllp.TlsMode.None,
            }))
            .ToArray();
        _message = Hl7V2Parser.Default.Parse(SyntheticMessages.OruR01V23).Value!;
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        foreach (var client in _clients)
        {
            client.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        _server.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _message.Dispose();
    }

    [Benchmark(OperationsPerInvoke = Clients * PerClient)]
    public async Task SendWithAck()
    {
        await Task.WhenAll(_clients.Select(async client =>
        {
            for (var i = 0; i < PerClient; i++)
            {
                var result = await client.SendAndReceiveAckAsync(_message, CancellationToken.None).ConfigureAwait(false);
                result.Value!.Dispose();
            }
        })).ConfigureAwait(false);
    }
}
