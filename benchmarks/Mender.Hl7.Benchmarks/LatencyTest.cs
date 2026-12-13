using System.Diagnostics;
using System.Globalization;
using Mender.Hl7.Testing;
using Mender.Hl7.Transport.Mllp;
using Mender.Hl7.V2;

/// <summary>
/// NF-PERF-02, latency part: a paced load test. Sends messages at a steady rate over several connections to an
/// <see cref="MllpServer"/> on loopback and reports ACK latency percentiles. Client and server share the machine,
/// so on a 4-core runner the result is pessimistic for the 8-core target.
/// </summary>
/// <remarks>
/// Usage: <c>latency [--rate 5000] [--seconds 30] [--warmup 5] [--connections 8] [--p99-ms 5] [--output file.md]</c>.
/// Latency runs from the moment a message is handed to the client to the moment its ACK is parsed. The run fails
/// (exit code 1) when p99 is over the limit or the achieved rate is under 98% of the target.
/// </remarks>
internal static class LatencyTest
{
    private sealed class AcceptAll : IHl7MessageHandler
    {
        public ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(HandlerResult.Accept());
    }

    public static async Task<int> RunAsync(string[] args)
    {
        var rate = Option(args, "--rate", 5000);
        var seconds = Option(args, "--seconds", 30);
        var warmup = Option(args, "--warmup", 5);
        var connections = Option(args, "--connections", 8);
        var limitMs = Option(args, "--p99-ms", 5.0);
        var output = Value(args, "--output");

        await using var server = new MllpServer(new MllpServerOptions { BindAddress = "127.0.0.1", Port = 0, Tls = TlsMode.None }, new AcceptAll());
        await server.StartAsync();
        var clients = Enumerable.Range(0, connections)
            .Select(_ => new MllpClient(new MllpClientOptions { Host = "127.0.0.1", Port = server.LocalEndPoint!.Port, Tls = TlsMode.None, MaxRetries = 0 }))
            .ToArray();
        try
        {
            using var template = Hl7V2Parser.Default.Parse(SyntheticMessages.OruR01V23).Value!;
            var total = (long)rate * (warmup + seconds);
            var measuredFrom = (long)rate * warmup;
            var latencies = new long[total];
            var failures = 0L;
            var start = Stopwatch.GetTimestamp();
            var tasks = clients.Select((client, k) => Task.Run(async () =>
            {
                for (var i = (long)k; i < total; i += connections)
                {
                    // Message i is due at start + i / rate seconds.
                    var due = start + (long)(i * (double)Stopwatch.Frequency / rate);
                    var wait = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), due);
                    if (wait > TimeSpan.FromMilliseconds(1))
                    {
                        await Task.Delay(wait).ConfigureAwait(false);
                    }

                    var sent = Stopwatch.GetTimestamp();
                    var result = await client.SendAndReceiveAckAsync(template).ConfigureAwait(false);
                    latencies[i] = Stopwatch.GetTimestamp() - sent;
                    if (result.IsSuccess)
                    {
                        result.Value.Dispose();
                    }
                    else
                    {
                        Interlocked.Increment(ref failures);
                    }
                }
            })).ToArray();
            await Task.WhenAll(tasks);
            var elapsed = Stopwatch.GetElapsedTime(start).TotalSeconds;

            var measured = latencies.AsSpan((int)measuredFrom).ToArray();
            Array.Sort(measured);
            double Ms(double p) => measured[Math.Min(measured.Length - 1, (int)Math.Ceiling(p * measured.Length) - 1)] * 1000.0 / Stopwatch.Frequency;
            var achieved = total / elapsed;
            var p99 = Ms(0.99);
            var passed = p99 < limitMs && achieved >= rate * 0.98 && failures == 0;

            var line = string.Create(
                CultureInfo.InvariantCulture,
                $"| {DateTime.UtcNow:yyyy-MM-dd} | {Environment.ProcessorCount} | {rate} | {achieved:F0} | {connections} | {measured.Length} | {Ms(0.50):F2} | {Ms(0.90):F2} | {Ms(0.99):F2} | {Ms(0.999):F2} | {Ms(1.0):F2} | {failures} | {(passed ? "Yes" : "No")} |");
            const string Header =
                "| Date | Cores | Target msg/s | Achieved msg/s | Connections | Measured | p50 ms | p90 ms | p99 ms | p99.9 ms | max ms | Failures | p99 < limit |\n" +
                "| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |";
            Console.WriteLine(Header);
            Console.WriteLine(line);
            if (output is not null)
            {
                await File.WriteAllTextAsync(output, Header + "\n" + line + "\n");
            }

            return passed ? 0 : 1;
        }
        finally
        {
            foreach (var client in clients)
            {
                await client.DisposeAsync();
            }
        }
    }

    private static string? Value(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static int Option(string[] args, string name, int fallback) =>
        Value(args, name) is { } v ? int.Parse(v, CultureInfo.InvariantCulture) : fallback;

    private static double Option(string[] args, string name, double fallback) =>
        Value(args, name) is { } v ? double.Parse(v, CultureInfo.InvariantCulture) : fallback;
}
