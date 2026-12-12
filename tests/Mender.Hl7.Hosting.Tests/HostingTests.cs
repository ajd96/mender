using Mender.Hl7.Testing;
using Mender.Hl7.Transport.Mllp;
using Mender.Hl7.V2;
using Mender.Hl7.V2.Ack;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Mender.Hl7.Hosting.Tests;

public class HostingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class AcceptAll : IHl7MessageHandler
    {
        public ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult(HandlerResult.Accept());
    }

    [Fact]
    public void AddHl7V2_registers_parser_and_ack_factory()
    {
        var services = new ServiceCollection();
        services.AddHl7V2(o => o.Mode = ParseMode.Strict);
        using var provider = services.BuildServiceProvider();
        Assert.IsType<Hl7V2Parser>(provider.GetRequiredService<IHl7V2Parser>());
        Assert.IsType<AckFactory>(provider.GetRequiredService<IAckFactory>());
        Assert.Equal(ParseMode.Strict, provider.GetRequiredService<IOptions<Hl7ParseOptions>>().Value.Mode);
    }

    [Fact]
    public async Task Hosted_listener_starts_answers_and_reports_healthy()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services
            .AddHl7MllpServer("lab-in", o =>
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
            var registry = host.Services.GetRequiredService<Hl7ListenerRegistry>();
            var server = Assert.Single(registry.Servers).Value;
            Assert.True(server.IsRunning);

            await using var client = new MllpClient(new MllpClientOptions { Host = "127.0.0.1", Port = server.LocalEndPoint!.Port, Tls = TlsMode.None });
            using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.OruR01V23).Value!;
            using var ack = (await client.SendAndReceiveAckAsync(message, Ct)).Value!;
            Assert.Equal("AA", ack.Get("MSA-1").Text);

            var health = await new Hl7ListenerHealthCheck(registry).CheckHealthAsync(new HealthCheckContext(), Ct);
            Assert.Equal(HealthStatus.Healthy, health.Status);
        }
        finally
        {
            await host.StopAsync(Ct);
        }
    }

    [Fact]
    public async Task Invalid_listener_options_fail_at_start_up()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services
            .AddHl7MllpServer("bad", o =>
            {
                o.BindAddress = "0.0.0.0";
                o.Tls = TlsMode.None;
            })
            .AddHandler<AcceptAll>();
        using var host = builder.Build();
        await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync(Ct));
    }

    [Fact]
    public async Task Named_clients_are_resolved_by_key()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHl7MllpClient("pas-out", o =>
        {
            o.Host = "127.0.0.1";
            o.Port = 2575;
            o.Tls = TlsMode.None;
        });
        // MllpClient is IAsyncDisposable only, so the provider must be disposed asynchronously.
        await using var provider = services.BuildServiceProvider();
        Assert.IsType<MllpClient>(provider.GetRequiredKeyedService<IMllpClient>("pas-out"));
    }
}
