using Mender.Hl7.Hosting;
using Mender.Hl7.Testing;
using Mender.Hl7.Transport.Mllp;
using Mender.Hl7.V2;
using Mender.Hl7.V2.Transform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Mender.Hl7.Docs.Tests;

/// <summary>The hosting samples in docs/getting-started.md and docs/cookbook.md, compiled and run.</summary>
public sealed class HostingTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mender-docs-host-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class LabResultHandler : IHl7MessageHandler
    {
        public static int Received;

        public ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Received);
            return ValueTask.FromResult(context.Message.Get("MSH-5").Text == "EPR" ? HandlerResult.Accept() : HandlerResult.Reject("Not for this system"));
        }
    }

    [Fact]
    public async Task A_hosted_listener_with_a_transform_and_a_named_client()
    {
        var transformsDirectory = _dir;
        File.WriteAllText(Path.Combine(_dir, "lab-in.json"), """
            { "transform": "lab-in", "steps": [ { "set": { "path": "MSH-5", "value": "EPR" } } ] }
            """);
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();

        // recipe: hosting
        builder.Services
            .AddHl7V2(o => o.Mode = ParseMode.Lenient)
            .AddHl7TransformCompiler(new TransformCompilerOptions { TrustedDirectories = [transformsDirectory] })
            .AddHl7TransformFile("lab-in", Path.Combine(transformsDirectory, "lab-in.json"));

        builder.Services
            .AddHl7MllpServer("lab-in", o =>
            {
                o.BindAddress = "127.0.0.1";
                o.Port = 0;                       // a fixed port such as 2575 in production
                o.Tls = TlsMode.None;             // loopback only; set ServerCertificate otherwise
            })
            .UseTransform("lab-in")               // runs before the handler; a rejection becomes an AR
            .AddHandler<LabResultHandler>();

        builder.Services.AddHl7MllpClient("epr-out", o =>
        {
            o.Host = "127.0.0.1";
            o.Port = 2575;
            o.Tls = TlsMode.None;
        });

        builder.Services.AddHealthChecks().AddCheck<Hl7ListenerHealthCheck>("hl7");
        // end recipe

        using var host = builder.Build();
        await host.StartAsync(Ct);
        try
        {
            var registry = host.Services.GetRequiredService<Hl7ListenerRegistry>();
            var port = registry.Servers["lab-in"].LocalEndPoint!.Port;
            await using var client = new MllpClient(new MllpClientOptions { Host = "127.0.0.1", Port = port, Tls = TlsMode.None });
            using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.OruR01V23).Value!;
            Assert.True(message.Set("MSH-5", "SOMEWHERE").Succeeded);
            var result = await client.SendAndReceiveAckAsync(message, Ct);
            Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
            using var ack = result.Value;
            Assert.Equal("AA", ack.Get("MSA-1").Text);

            // recipe: named-client
            var epr = host.Services.GetRequiredKeyedService<IMllpClient>("epr-out");
            // end recipe
            Assert.NotNull(epr);

            var health = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(Ct);
            Assert.Equal(HealthStatus.Healthy, health.Status);
        }
        finally
        {
            await host.StopAsync(Ct);
        }
    }
}
