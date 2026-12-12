using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Mender.Hl7.Testing;
using Mender.Hl7.Transport.Mllp;
using Mender.Hl7.V2;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Mender.Hl7.Hosting.Tests;

/// <summary>WP-3.5 acceptance: traces and metrics from a hosted listener are captured, and carry no PHI.</summary>
public class TelemetryTests
{
    private const string Listener = "telemetry-test";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class AcceptAll : IHl7MessageHandler
    {
        public ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(HandlerResult.Accept());
    }

    [Fact]
    public async Task Hosted_listener_emits_a_server_trace_and_metrics_without_PHI()
    {
        var activities = new ConcurrentQueue<Activity>();
        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == Hl7Telemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Enqueue,
        };
        ActivitySource.AddActivityListener(activityListener);

        var measurements = new ConcurrentQueue<(string Name, IReadOnlyDictionary<string, object?> Tags)>();
        using var meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == Hl7Telemetry.Name)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, _, tags, _) => measurements.Enqueue((instrument.Name, ToDictionary(tags))));
        meterListener.SetMeasurementEventCallback<double>((instrument, _, tags, _) => measurements.Enqueue((instrument.Name, ToDictionary(tags))));
        meterListener.Start();

        var builder = Host.CreateApplicationBuilder();
        builder.Services
            .AddHl7MllpServer(Listener, o =>
            {
                o.BindAddress = "127.0.0.1";
                o.Port = 0;
                o.Tls = TlsMode.None;
            })
            .AddHandler<AcceptAll>();
        using var host = builder.Build();
        await host.StartAsync(Ct);
        try
        {
            var server = Assert.Single(host.Services.GetRequiredService<Hl7ListenerRegistry>().Servers).Value;
            await using var client = new MllpClient(new MllpClientOptions { Host = "127.0.0.1", Port = server.LocalEndPoint!.Port, Tls = TlsMode.None });
            using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.OruR01V23).Value!;
            using var ack = (await client.SendAndReceiveAckAsync(message, Ct)).Value!;
            Assert.Equal("AA", ack.Get("MSA-1").Text);
        }
        finally
        {
            await host.StopAsync(Ct);
        }

        meterListener.RecordObservableInstruments();

        // Other tests in this assembly may run in parallel, so look only at this listener's trace.
        var receive = Assert.Single(activities, a => a.OperationName == "hl7.mllp.receive" && Equals(a.GetTagItem("hl7.listener"), Listener));
        Assert.Equal(ActivityKind.Server, receive.Kind);
        Assert.Equal("ORU^R01", receive.GetTagItem("hl7.message_type"));
        Assert.Equal("2.3", receive.GetTagItem("hl7.version"));
        Assert.NotEqual(ActivityStatusCode.Error, receive.Status);

        Assert.Contains(activities, a => a.OperationName == "hl7.parse");
        Assert.Contains(measurements, m => m.Name == "hl7.mllp.processing.duration");
        Assert.Contains(measurements, m => m.Name == "hl7.acks.sent" && Equals(m.Tags["hl7.ack.code"], "AA"));
        Assert.Contains(measurements, m => m.Name == "hl7.messages.parsed");

        // No tag value may contain message content: the synthetic patient's name, identifier or control ID.
        var tagValues = activities.SelectMany(a => a.TagObjects.Select(t => t.Value?.ToString() ?? string.Empty))
            .Concat(measurements.SelectMany(m => m.Tags.Values.Select(v => v?.ToString() ?? string.Empty)))
            .ToList();
        foreach (var phi in new[] { "SAMPLE", "JORDAN", "200002", "LAB00042" })
        {
            Assert.DoesNotContain(tagValues, v => v.Contains(phi, StringComparison.Ordinal));
        }
    }

    private static Dictionary<string, object?> ToDictionary(ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var tag in tags)
        {
            result[tag.Key] = tag.Value;
        }

        return result;
    }
}
