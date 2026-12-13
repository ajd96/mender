using System.Collections.Concurrent;
using Mender.Hl7.Testing;
using Mender.Hl7.Transport.File;
using Mender.Hl7.Transport.Mllp;
using Mender.Hl7.V2;
using Mender.Hl7.V2.Transform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Mender.Hl7.Hosting.Tests;

/// <summary>WP-3.6 acceptance: an inbound message is transformed, and the ACK reaches the original sender.</summary>
public sealed class PipelineTests : IDisposable
{
    /// <summary>Rewrites the routing fields of MSH, as an integration engine would, and normalises a code.</summary>
    private const string Rewrite = """
        {"transform":"route","steps":[
          {"set":{"path":"MSH-3","value":"ENGINE"}},
          {"set":{"path":"MSH-4","value":"ENGINEFAC"}},
          {"set":{"path":"MSH-10","value":"NEWID"}},
          {"set":{"path":"PID-3.4","value":"PATH-LAB"}}
        ]}
        """;

    private const string Rejecting = """{"transform":"reject","steps":[{"set":{"path":"PID-5.1","value":"\"\""}}]}""";

    private readonly string _root = Directory.CreateTempSubdirectory("mender-pipeline-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class Recorder : IHl7MessageHandler
    {
        public ConcurrentQueue<string> Seen { get; } = new();

        public ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken cancellationToken)
        {
            Seen.Enqueue(context.Message.ToEr7String());
            return ValueTask.FromResult(HandlerResult.Accept());
        }
    }

    private static ITransform Compile(string json) => new TransformCompiler().Compile(json).Value!;

    private static (IHost Host, Recorder Handler) MllpHost(Action<Hl7MllpServerBuilder> configure, Action<IServiceCollection>? services = null)
    {
        var recorder = new Recorder();
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddHl7Transform("route", _ => Compile(Rewrite));
        builder.Services.AddHl7Transform("reject", _ => Compile(Rejecting));
        services?.Invoke(builder.Services);
        var server = builder.Services
            .AddHl7MllpServer("lab-in", o =>
            {
                o.BindAddress = "127.0.0.1";
                o.Port = 0;
                o.Tls = TlsMode.None;
            })
            .AddHandler(_ => recorder);
        configure(server);
        return (builder.Build(), recorder);
    }

    private static async Task<Hl7Message> SendAsync(IHost host, string er7)
    {
        var server = host.Services.GetRequiredService<Hl7ListenerRegistry>().Servers["lab-in"];
        await using var client = new MllpClient(new MllpClientOptions { Host = "127.0.0.1", Port = server.LocalEndPoint!.Port, Tls = TlsMode.None });
        using var message = Hl7V2Parser.Default.Parse(er7).Value!;
        return (await client.SendAndReceiveAckAsync(message, Ct)).Value!;
    }

    [Fact]
    public async Task Mllp_message_is_transformed_and_the_ack_reaches_the_original_sender()
    {
        var (host, handler) = MllpHost(b => b.UseTransform("route"));
        using (host)
        {
            await host.StartAsync(Ct);
            try
            {
                using var ack = await SendAsync(host, SyntheticMessages.OruR01V23);

                Assert.Equal("AA", ack.Get("MSA-1").Text);
                Assert.Equal("LAB00042", ack.Get("MSA-2").Text);
                Assert.Equal("LAB", ack.Get("MSH-5").Text);
                Assert.Equal("LABFAC", ack.Get("MSH-6").Text);

                using var seen = Hl7V2Parser.Default.Parse(Assert.Single(handler.Seen)).Value!;
                Assert.Equal("ENGINE", seen.Get("MSH-3").Text);
                Assert.Equal("NEWID", seen.Get("MSH-10").Text);
                Assert.Equal("PATH-LAB", seen.Get("PID-3.4").Text);
            }
            finally
            {
                await host.StopAsync(Ct);
            }
        }
    }

    [Fact]
    public async Task A_rejecting_transform_sends_AR_and_skips_the_handler()
    {
        var (host, handler) = MllpHost(b => b.UseTransform("route").UseTransform("reject"));
        using (host)
        {
            await host.StartAsync(Ct);
            try
            {
                using var ack = await SendAsync(host, SyntheticMessages.OruR01V23);

                Assert.Equal("AR", ack.Get("MSA-1").Text);
                Assert.Equal("LAB00042", ack.Get("MSA-2").Text);
                Assert.Empty(handler.Seen);
            }
            finally
            {
                await host.StopAsync(Ct);
            }
        }
    }

    [Fact]
    public async Task Stage_options_choose_AE_for_rejections()
    {
        var (host, _) = MllpHost(b => b.UseTransform("reject").WithTransformStageOptions(new TransformStageOptions { OnRejected = Hl7Outcome.Error }));
        using (host)
        {
            await host.StartAsync(Ct);
            try
            {
                using var ack = await SendAsync(host, SyntheticMessages.OruR01V23);
                Assert.Equal("AE", ack.Get("MSA-1").Text);
            }
            finally
            {
                await host.StopAsync(Ct);
            }
        }
    }

    [Fact]
    public async Task A_missing_transform_stops_start_up_with_its_name()
    {
        var (host, _) = MllpHost(b => b.UseTransform("not-registered"));
        using (host)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(Ct));
            Assert.Contains("'not-registered'", error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Transform_files_load_from_trusted_directories_with_registered_steps_and_maps()
    {
        var path = Path.Combine(_root, "lab.json");
        await File.WriteAllTextAsync(path, """{"transform":"lab","steps":[{"map":{"path":"MSH-4","table":"facilities"}}]}""", Ct);
        var (host, handler) = MllpHost(
            b => b.UseTransform("lab"),
            s => s
                .AddSingleton<IValueMap>(new InMemoryValueMap("facilities", new Dictionary<string, string> { ["LABFAC"] = "PATH" }))
                .AddHl7TransformCompiler(new TransformCompilerOptions { TrustedDirectories = [_root] })
                .AddHl7TransformFile("lab", path));
        using (host)
        {
            await host.StartAsync(Ct);
            try
            {
                using var ack = await SendAsync(host, SyntheticMessages.OruR01V23);
                Assert.Equal("AA", ack.Get("MSA-1").Text);
                Assert.Equal("LABFAC", ack.Get("MSH-6").Text);
                Assert.Contains("|PATH|", Assert.Single(handler.Seen), StringComparison.Ordinal);
            }
            finally
            {
                await host.StopAsync(Ct);
            }
        }
    }

    [Fact]
    public async Task A_transform_file_that_fails_to_compile_stops_start_up_with_codes_only()
    {
        var path = Path.Combine(_root, "bad.json");
        await File.WriteAllTextAsync(path, """{"transform":"bad","steps":[{"nope":{}}]}""", Ct);
        var (host, _) = MllpHost(
            b => b.UseTransform("bad"),
            s => s.AddHl7TransformCompiler(new TransformCompilerOptions { TrustedDirectories = [_root] }).AddHl7TransformFile("bad", path));
        using (host)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(Ct));
            Assert.Contains(TransformDiagnosticCodes.UnknownStep, error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task An_untrusted_transform_file_is_refused()
    {
        var path = Path.Combine(_root, "lab.json");
        await File.WriteAllTextAsync(path, """{"transform":"lab","steps":[]}""", Ct);
        var (host, _) = MllpHost(b => b.UseTransform("lab"), s => s.AddHl7TransformFile("lab", path));
        using (host)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(Ct));
            Assert.Contains(TransformDiagnosticCodes.UntrustedLocation, error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task File_listener_transforms_messages_and_writes_acks_for_the_original_sender()
    {
        var inbox = Path.Combine(_root, "in");
        var acks = Path.Combine(_root, "ack");
        Directory.CreateDirectory(inbox);
        var recorder = new Recorder();
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddHl7Transform("route", _ => Compile(Rewrite));
        builder.Services
            .AddHl7FileListener("files-in", o =>
            {
                o.InboxDirectory = inbox;
                o.ErrorDirectory = Path.Combine(_root, "err");
                o.AckDirectory = acks;
                o.CompletionAction = FileCompletionAction.Delete;
                o.StableFor = TimeSpan.Zero;
                o.PollInterval = TimeSpan.FromMilliseconds(50);
            })
            .AddHandler(_ => recorder)
            .UseTransform("route");
        using var host = builder.Build();
        await File.WriteAllTextAsync(Path.Combine(inbox, "lab.hl7"), SyntheticMessages.OruR01V23, Ct);

        await host.StartAsync(Ct);
        try
        {
            var ackFile = Path.Combine(acks, "lab.ack.hl7");
            for (var i = 0; i < 200 && !File.Exists(ackFile); i++)
            {
                await Task.Delay(50, Ct);
            }

            using var ack = Hl7V2Parser.Default.Parse(await File.ReadAllTextAsync(ackFile, Ct)).Value!;
            Assert.Equal("AA", ack.Get("MSA-1").Text);
            Assert.Equal("LAB00042", ack.Get("MSA-2").Text);
            Assert.Equal("LAB", ack.Get("MSH-5").Text);
            Assert.Contains("|ENGINE|", Assert.Single(recorder.Seen), StringComparison.Ordinal);

            var registry = host.Services.GetRequiredService<Hl7ListenerRegistry>();
            Assert.Equal("files-in", Assert.Single(registry.FileListeners).Key);
            var health = await new Hl7ListenerHealthCheck(registry).CheckHealthAsync(new HealthCheckContext(), Ct);
            Assert.Equal(HealthStatus.Healthy, health.Status);
            Assert.Equal("running", health.Data["files-in"]);
        }
        finally
        {
            await host.StopAsync(Ct);
        }

        Assert.Empty(host.Services.GetRequiredService<Hl7ListenerRegistry>().FileListeners);
    }

    [Fact]
    public async Task Invalid_file_listener_options_fail_at_start_up()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddHl7FileListener("bad", o => o.InboxDirectory = _root).AddHandler(_ => new Recorder());
        using var host = builder.Build();

        await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync(Ct));
    }

    [Fact]
    public async Task A_failed_file_listener_makes_the_health_check_unhealthy()
    {
        var registry = new Hl7ListenerRegistry();
        var inbox = Path.Combine(_root, "in2");
        await using var listener = new FileListener(new FileListenerOptions { InboxDirectory = inbox, ErrorDirectory = Path.Combine(_root, "e2"), CompletionAction = FileCompletionAction.Delete }, new Recorder());
        registry.RegisterFile("f", listener);
        registry.MarkFileFailed("f");

        var health = await new Hl7ListenerHealthCheck(registry).CheckHealthAsync(new HealthCheckContext(), Ct);

        Assert.Equal(HealthStatus.Unhealthy, health.Status);
        Assert.Equal("failed", health.Data["f"]);
        Assert.Empty(registry.FileListeners);
        Assert.Equal(["f"], registry.FailedFileListeners);
    }
}
