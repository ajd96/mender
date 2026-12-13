using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Mender.Hl7.Testing;
using Mender.Hl7.V2;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Mender.Hl7.Transport.Mllp.Kestrel.Tests;

/// <summary>WP-8.5 acceptance: an ASP.NET Core host with <c>UseHl7Mllp()</c> passes the MLLP tests.</summary>
public sealed class KestrelMllpTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class RecordingHandler(Func<Hl7InboundContext, HandlerResult> respond) : IHl7MessageHandler
    {
        public ConcurrentQueue<Hl7InboundContext> Seen { get; } = new();

        // The message is disposed after the handler returns, so record what the tests check now.
        public ConcurrentQueue<string> ControlIds { get; } = new();

        public ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken cancellationToken)
        {
            Seen.Enqueue(context);
            ControlIds.Enqueue(context.Message.ControlId);
            return ValueTask.FromResult(respond(context));
        }
    }

    private static RecordingHandler Accepting() => new(_ => HandlerResult.Accept());

    private sealed class Host(WebApplication app, int port) : IAsyncDisposable
    {
        public int Port => port;

        public WebApplication App => app;

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync(CancellationToken.None);
            await app.DisposeAsync();
        }
    }

    // A minimal ASP.NET Core host: one HTTP endpoint on loopback port 0 turned into an MLLP listener.
    private static async Task<Host> StartAsync(
        Action<ListenOptions> listen,
        Action<IServiceCollection>? services = null,
        IPAddress? address = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        services?.Invoke(builder.Services);
        builder.WebHost.ConfigureKestrel(k => k.Listen(address ?? IPAddress.Loopback, 0, listen));
        var app = builder.Build();
        await app.StartAsync(Ct);
        var bound = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new Host(app, new Uri(bound).Port);
    }

    private static MllpClient ClientFor(int port, Action<MllpClientOptions>? configure = null)
    {
        var options = new MllpClientOptions
        {
            Host = "127.0.0.1",
            Port = port,
            Tls = TlsMode.None,
            AckTimeout = TimeSpan.FromSeconds(10),
            RetryBaseDelay = TimeSpan.FromMilliseconds(10),
        };
        configure?.Invoke(options);
        return new MllpClient(options);
    }

    private static Hl7Message Parse(string er7) => Hl7V2Parser.Default.Parse(er7).Value!;

    private static byte[] Frame(string er7) => [0x0B, .. Encoding.UTF8.GetBytes(er7), 0x1C, 0x0D];

    private static async Task<string> ReadFrameAsync(NetworkStream stream)
    {
        var bytes = new List<byte>();
        var buffer = new byte[4096];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (bytes.Count < 2 || bytes[^2] != 0x1C || bytes[^1] != 0x0D)
        {
            var n = await stream.ReadAsync(buffer, timeout.Token);
            if (n == 0)
            {
                throw new IOException("Connection closed before a full frame.");
            }

            bytes.AddRange(buffer.AsSpan(0, n).ToArray());
        }

        var start = bytes.IndexOf(0x0B);
        return Encoding.UTF8.GetString(bytes.GetRange(start + 1, bytes.Count - start - 3).ToArray());
    }

    private static async Task<bool> ClosedWithinAsync(NetworkStream stream, TimeSpan limit)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(limit);
        try
        {
            return await stream.ReadAsync(new byte[16], timeout.Token) == 0;
        }
        catch (IOException)
        {
            return true;
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            return false;
        }
    }

    [Fact]
    public async Task Accepted_messages_get_an_AA_with_the_control_id()
    {
        var handler = Accepting();
        await using var host = await StartAsync(l => l.UseHl7Mllp(handler, o => o.Name = "kestrel-in"));
        await using var client = ClientFor(host.Port);
        using var message = Parse(SyntheticMessages.OruR01V23);

        var result = await client.SendAndReceiveAckAsync(message, Ct);

        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        using var ack = result.Value;
        Assert.Equal(("AA", "LAB00042"), (ack.Get("MSA-1").Text, ack.Get("MSA-2").Text));
        var seen = Assert.Single(handler.Seen);
        Assert.Equal("kestrel-in", seen.Listener);
        Assert.StartsWith("kestrel-in-", seen.ConnectionId, StringComparison.Ordinal);
        Assert.StartsWith("127.0.0.1:", seen.RemoteEndPoint, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Handler_errors_and_exceptions_become_AE()
    {
        await using var erroring = await StartAsync(l => l.UseHl7Mllp(new RecordingHandler(_ => HandlerResult.Error("Unknown ward", Hl7ErrorCodes.TableValueNotFound))));
        await using var throwing = await StartAsync(l => l.UseHl7Mllp(new RecordingHandler(_ => throw new InvalidOperationException("boom"))));
        using var message = Parse(SyntheticMessages.OruR01V23);
        foreach (var port in new[] { erroring.Port, throwing.Port })
        {
            await using var client = ClientFor(port);
            var result = await client.SendAndReceiveAckAsync(message, Ct);
            Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
            using var ack = result.Value;
            Assert.Equal("AE", ack.Get("MSA-1").Text);
        }
    }

    [Fact]
    public async Task Many_messages_go_over_one_connection_in_order()
    {
        var handler = Accepting();
        await using var host = await StartAsync(l => l.UseHl7Mllp(handler));
        await using var client = ClientFor(host.Port);
        for (var i = 0; i < 50; i++)
        {
            using var message = Parse(SyntheticMessages.OruR01V23);
            Assert.True(message.Set("MSH-10", $"MSG{i:D4}").Succeeded);
            var result = await client.SendAndReceiveAckAsync(message, Ct);
            Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
            result.Value.Dispose();
        }

        Assert.Equal(Enumerable.Range(0, 50).Select(i => $"MSG{i:D4}"), handler.ControlIds);
        Assert.Single(handler.Seen.Select(c => c.ConnectionId).Distinct());
    }

    [Fact]
    public async Task Bytes_before_the_start_block_and_a_split_frame_still_get_an_ACK()
    {
        await using var host = await StartAsync(l => l.UseHl7Mllp(Accepting()));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, host.Port, Ct);
        var stream = tcp.GetStream();
        var frame = Frame(SyntheticMessages.OruR01V23);
        await stream.WriteAsync("noise"u8.ToArray(), Ct);
        await stream.WriteAsync(frame.AsMemory(0, 20), Ct);
        await Task.Delay(100, Ct);
        await stream.WriteAsync(frame.AsMemory(20), Ct);

        var ack = await ReadFrameAsync(stream);
        Assert.Contains("MSA|AA|LAB00042", ack, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_oversize_frame_closes_the_connection()
    {
        await using var host = await StartAsync(l => l.UseHl7Mllp(Accepting(), o => o.MaxFrameBytes = 64));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, host.Port, Ct);
        var stream = tcp.GetStream();
        await stream.WriteAsync(Frame(SyntheticMessages.OruR01V23), Ct);
        Assert.True(await ClosedWithinAsync(stream, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task An_idle_connection_is_closed_after_the_idle_timeout()
    {
        await using var host = await StartAsync(l => l.UseHl7Mllp(Accepting(), o => o.IdleTimeout = TimeSpan.FromMilliseconds(200)));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, host.Port, Ct);
        Assert.True(await ClosedWithinAsync(tcp.GetStream(), TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Unparseable_frames_get_no_ACK_and_the_connection_keeps_working()
    {
        await using var host = await StartAsync(l => l.UseHl7Mllp(Accepting()));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, host.Port, Ct);
        var stream = tcp.GetStream();
        await stream.WriteAsync(Frame("not hl7"), Ct);
        await stream.WriteAsync(Frame(SyntheticMessages.OruR01V23), Ct);
        Assert.Contains("MSA|AA|LAB00042", await ReadFrameAsync(stream), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_handler_and_parser_can_come_from_the_application_services()
    {
        var handler = Accepting();
        await using var host = await StartAsync(l => l.UseHl7Mllp(), s => s.AddSingleton<IHl7MessageHandler>(handler));
        await using var client = ClientFor(host.Port);
        using var message = Parse(SyntheticMessages.OruR01V23);
        Assert.True((await client.SendAndReceiveAckAsync(message, Ct)).IsSuccess);
        Assert.Single(handler.Seen);
    }

    [Fact]
    public async Task TLS_from_UseHttps_carries_MLLP()
    {
        using var certificate = CreateCertificate();
        var thumbprint = certificate.GetCertHashString();
        var handler = Accepting();
        await using var host = await StartAsync(l =>
        {
            l.UseHttps(certificate);
            l.UseHl7Mllp(handler);
        });
        await using var client = ClientFor(host.Port, o =>
        {
            o.Tls = TlsMode.Required;
            o.TargetHost = "localhost";
            o.CheckCertificateRevocation = false;
            o.ServerCertificateValidator = (_, cert, _, _) => cert is not null && cert.GetCertHashString() == thumbprint;
        });
        using var message = Parse(SyntheticMessages.OruR01V23);
        var result = await client.SendAndReceiveAckAsync(message, Ct);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        result.Value.Dispose();
        Assert.Single(handler.Seen);
    }

    [Fact]
    public async Task Plain_TCP_on_a_non_loopback_endpoint_needs_TLS_or_an_explicit_opt_in()
    {
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => StartAsync(l => l.UseHl7Mllp(Accepting()), address: IPAddress.Any));
        Assert.Contains("plain TCP is only allowed on loopback", Flatten(ex), StringComparison.Ordinal);

        using (var certificate = CreateCertificate())
        {
            await using var tls = await StartAsync(
                l =>
                {
                    l.UseHttps(certificate);
                    l.UseHl7Mllp(Accepting());
                },
                address: IPAddress.Any);
        }

        await using var host = await StartAsync(l => l.UseHl7Mllp(Accepting(), o => o.AllowInsecureTransport = true), address: IPAddress.Any);
        await using var client = ClientFor(host.Port);
        using var message = Parse(SyntheticMessages.OruR01V23);
        var result = await client.SendAndReceiveAckAsync(message, Ct);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        result.Value.Dispose();
    }

    [Fact]
    public async Task Invalid_options_fail_at_startup()
    {
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => StartAsync(l => l.UseHl7Mllp(Accepting(), o => o.MaxFrameBytes = 0)));
        Assert.Contains("MaxFrameBytes must be positive", Flatten(ex), StringComparison.Ordinal);
    }

    [Fact]
    public void Options_validate_and_the_processor_rejects_bad_arguments()
    {
        Assert.Empty(new MllpKestrelOptions().Validate());
        Assert.Equal(3, new MllpKestrelOptions { Name = " ", IdleTimeout = TimeSpan.Zero, MaxFrameBytes = -1 }.Validate().Count);
        Assert.Single(new MllpConnectionOptions { ParseOptions = null! }.Validate());
        Assert.Throws<ArgumentException>(() => new MllpConnectionProcessor(new MllpConnectionOptions { FrameTimeout = TimeSpan.Zero }, Accepting()));
        Assert.Throws<ArgumentNullException>(() => Hl7MllpListenOptionsExtensions.UseHl7Mllp(null!));
    }

    private static string Flatten(Exception ex) => ex is AggregateException a ? string.Join(" ", a.InnerExceptions.Select(Flatten)) : ex.Message + " " + (ex.InnerException is null ? "" : Flatten(ex.InnerException));

    private static X509Certificate2 CreateCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
        using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx), null);
    }
}
