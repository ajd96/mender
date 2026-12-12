using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Mender.Hl7.Testing;
using Mender.Hl7.V2;

namespace Mender.Hl7.Transport.Mllp.Tests;

/// <summary>
/// WP-3.2 and WP-3.3 acceptance: mutual TLS, chaos tests (slow senders, partial frames, stalled
/// frames, half-open connections) and client timeouts.
/// </summary>
public class MllpAcceptanceTests
{
    private const string ServerAuth = "1.3.6.1.5.5.7.3.1";
    private const string ClientAuth = "1.3.6.1.5.5.7.3.2";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class DelegateHandler(Func<Hl7InboundContext, CancellationToken, ValueTask<HandlerResult>> handle) : IHl7MessageHandler
    {
        public ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken cancellationToken) => handle(context, cancellationToken);
    }

    private static IHl7MessageHandler Accepting() => new DelegateHandler((_, _) => ValueTask.FromResult(HandlerResult.Accept()));

    private static async Task<MllpServer> StartAsync(IHl7MessageHandler handler, Action<MllpServerOptions>? configure = null)
    {
        var options = new MllpServerOptions { Name = "acceptance", BindAddress = "127.0.0.1", Port = 0, Tls = TlsMode.None };
        configure?.Invoke(options);
        var server = new MllpServer(options, handler);
        await server.StartAsync(Ct);
        return server;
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

    // ---------- Mutual TLS (WP-3.2) ----------

    [Fact]
    public async Task Mutual_TLS_accepts_a_pinned_client_certificate_and_refuses_others()
    {
        if (OperatingSystem.IsMacOS())
        {
            Assert.Skip("Ephemeral TLS certificates need keychain access on macOS.");
        }

        using var serverCertificate = CreateCertificate("CN=localhost", ServerAuth);
        using var clientCertificate = CreateCertificate("CN=mender-test-client", ClientAuth);
        using var otherCertificate = CreateCertificate("CN=someone-else", ClientAuth);
        var serverThumbprint = serverCertificate.GetCertHashString();
        var clientThumbprint = clientCertificate.GetCertHashString();

        await using var server = await StartAsync(Accepting(), o =>
        {
            o.Tls = TlsMode.Required;
            o.ServerCertificate = serverCertificate;
            o.RequireClientCertificate = true;
            o.CheckCertificateRevocation = false;
            o.HandshakeTimeout = TimeSpan.FromSeconds(5);
            o.ClientCertificateValidator = (_, cert, _, _) => cert is not null && cert.GetCertHashString() == clientThumbprint;
        });
        var port = server.LocalEndPoint!.Port;

        MllpClient TlsClient(X509Certificate2? certificate) => ClientFor(port, o =>
        {
            o.Tls = TlsMode.Required;
            o.TargetHost = "localhost";
            o.CheckCertificateRevocation = false;
            o.MaxRetries = 0;
            o.AckTimeout = TimeSpan.FromSeconds(5);
            o.ServerCertificateValidator = (_, cert, _, _) => cert is not null && cert.GetCertHashString() == serverThumbprint;
            if (certificate is not null)
            {
                o.ClientCertificates = new X509CertificateCollection { certificate };
            }
        });

        using var message = Parse(SyntheticMessages.OruR01V23);

        await using (var trusted = TlsClient(clientCertificate))
        {
            var result = await trusted.SendAndReceiveAckAsync(message, Ct);
            Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
            using var ack = result.Value;
            Assert.Equal("AA", ack.Get("MSA-1").Text);
        }

        await using (var untrusted = TlsClient(otherCertificate))
        {
            Assert.False((await untrusted.SendAndReceiveAckAsync(message, Ct)).IsSuccess);
        }

        await using (var anonymous = TlsClient(null))
        {
            Assert.False((await anonymous.SendAndReceiveAckAsync(message, Ct)).IsSuccess);
        }
    }

    [Fact]
    public async Task Plain_TCP_client_on_a_TLS_port_is_dropped_and_the_listener_keeps_serving()
    {
        if (OperatingSystem.IsMacOS())
        {
            Assert.Skip("Ephemeral TLS certificates need keychain access on macOS.");
        }

        using var serverCertificate = CreateCertificate("CN=localhost", ServerAuth);
        await using var server = await StartAsync(Accepting(), o =>
        {
            o.Tls = TlsMode.Required;
            o.ServerCertificate = serverCertificate;
            o.CheckCertificateRevocation = false;
            o.HandshakeTimeout = TimeSpan.FromSeconds(2);
        });

        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(IPAddress.Loopback, server.LocalEndPoint!.Port, Ct);
            await tcp.GetStream().WriteAsync(MllpFraming.Frame(Encoding.ASCII.GetBytes(SyntheticMessages.OruR01V23)), Ct);
            Assert.True(await ClosedByServerAsync(tcp.GetStream(), TimeSpan.FromSeconds(10)));
        }

        var thumbprint = serverCertificate.GetCertHashString();
        await using var client = ClientFor(server.LocalEndPoint!.Port, o =>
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
    }

    // ---------- Chaos (WP-3.2) ----------

    [Fact]
    public async Task Slow_sender_dribbling_one_byte_at_a_time_gets_its_ACK()
    {
        await using var server = await StartAsync(Accepting());
        using var tcp = new TcpClient { NoDelay = true };
        await tcp.ConnectAsync(IPAddress.Loopback, server.LocalEndPoint!.Port, Ct);
        var stream = tcp.GetStream();

        var frame = MllpFraming.Frame(Encoding.ASCII.GetBytes(SyntheticMessages.OruR01V23));
        for (var i = 0; i < frame.Length; i++)
        {
            await stream.WriteAsync(frame.AsMemory(i, 1), Ct);
            await stream.FlushAsync(Ct);
            if (i % 16 == 0)
            {
                await Task.Delay(1, Ct);
            }
        }

        using var ack = Parse(await ReadFrameAsync(stream));
        Assert.Equal("AA", ack.Get("MSA-1").Text);
        Assert.Equal("LAB00042", ack.Get("MSA-2").Text);
    }

    [Fact]
    public async Task Frame_split_across_writes_with_pauses_and_bytes_before_the_start_block_is_acknowledged()
    {
        await using var server = await StartAsync(Accepting(), o => o.FrameTimeout = TimeSpan.FromSeconds(5));
        using var tcp = new TcpClient { NoDelay = true };
        await tcp.ConnectAsync(IPAddress.Loopback, server.LocalEndPoint!.Port, Ct);
        var stream = tcp.GetStream();

        var frame = MllpFraming.Frame(Encoding.ASCII.GetBytes(SyntheticMessages.AdtA08V21));
        await stream.WriteAsync(Encoding.ASCII.GetBytes("\r\n  noise"), Ct);
        await stream.WriteAsync(frame.AsMemory(0, 10), Ct);
        await Task.Delay(200, Ct);
        await stream.WriteAsync(frame.AsMemory(10, frame.Length - 11), Ct);
        await Task.Delay(200, Ct);
        await stream.WriteAsync(frame.AsMemory(frame.Length - 1), Ct);

        using var ack = Parse(await ReadFrameAsync(stream));
        Assert.Equal("OLD001", ack.Get("MSA-2").Text);
    }

    [Fact]
    public async Task Stalled_partial_frame_is_closed_after_the_frame_timeout()
    {
        await using var server = await StartAsync(Accepting(), o => o.FrameTimeout = TimeSpan.FromMilliseconds(300));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, server.LocalEndPoint!.Port, Ct);
        var stream = tcp.GetStream();

        var frame = MllpFraming.Frame(Encoding.ASCII.GetBytes(SyntheticMessages.OruR01V23));
        await stream.WriteAsync(frame.AsMemory(0, frame.Length / 2), Ct);

        var clock = Stopwatch.StartNew();
        Assert.True(await ClosedByServerAsync(stream, TimeSpan.FromSeconds(10)));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"Closed after {clock.Elapsed}.");
    }

    [Fact]
    public async Task Idle_half_open_connection_is_closed_after_the_idle_timeout_and_others_are_served()
    {
        await using var server = await StartAsync(Accepting(), o => o.IdleTimeout = TimeSpan.FromMilliseconds(300));
        var port = server.LocalEndPoint!.Port;

        // A peer that connects and then says nothing, like the far end of a half-open connection.
        using var silent = new TcpClient();
        await silent.ConnectAsync(IPAddress.Loopback, port, Ct);

        await using var client = ClientFor(port);
        using var message = Parse(SyntheticMessages.OruR01V23);
        var result = await client.SendAndReceiveAckAsync(message, Ct);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        result.Value.Dispose();

        Assert.True(await ClosedByServerAsync(silent.GetStream(), TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Peer_that_vanishes_mid_frame_does_not_affect_other_connections()
    {
        await using var server = await StartAsync(Accepting());
        var port = server.LocalEndPoint!.Port;

        for (var i = 0; i < 20; i++)
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, port, Ct);
            var frame = MllpFraming.Frame(Encoding.ASCII.GetBytes(SyntheticMessages.OruR01V23));
            await tcp.GetStream().WriteAsync(frame.AsMemory(0, frame.Length - 3), Ct);
            tcp.Client.LingerState = new LingerOption(true, 0); // reset, not a clean close
        }

        await using var client = ClientFor(port);
        using var message = Parse(SyntheticMessages.OruR01V23);
        var result = await client.SendAndReceiveAckAsync(message, Ct);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        result.Value.Dispose();
    }

    [Fact]
    public async Task Connections_over_the_limit_are_refused_until_a_slot_frees()
    {
        await using var server = await StartAsync(Accepting(), o =>
        {
            o.MaxConnections = 1;
            o.IdleTimeout = TimeSpan.FromMilliseconds(500);
        });
        var port = server.LocalEndPoint!.Port;
        using var message = Parse(SyntheticMessages.OruR01V23);

        // A silent peer takes the only slot.
        using var hog = new TcpClient();
        await hog.ConnectAsync(IPAddress.Loopback, port, Ct);
        await Task.Delay(100, Ct);

        await using (var refused = ClientFor(port, o => o.MaxRetries = 0))
        {
            Assert.False((await refused.SendAndReceiveAckAsync(message, Ct)).IsSuccess);
        }

        // The idle timeout frees the slot, and the next connection is served.
        Assert.True(await ClosedByServerAsync(hog.GetStream(), TimeSpan.FromSeconds(10)));
        await using var client = ClientFor(port);
        var result = await client.SendAndReceiveAckAsync(message, Ct);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        result.Value.Dispose();
    }

    // ---------- Client echo and timeouts (WP-3.3) ----------

    [Fact]
    public async Task Client_times_out_when_the_ACK_is_late_and_reports_unknown_delivery()
    {
        var release = new TaskCompletionSource();
        await using var server = await StartAsync(new DelegateHandler(async (_, ct) =>
        {
            await release.Task.WaitAsync(ct);
            return HandlerResult.Accept();
        }));
        await using var client = ClientFor(server.LocalEndPoint!.Port, o =>
        {
            o.AckTimeout = TimeSpan.FromMilliseconds(300);
            o.MaxRetries = 0;
        });
        using var message = Parse(SyntheticMessages.OruR01V23);

        var clock = Stopwatch.StartNew();
        var result = await client.SendAndReceiveAckAsync(message, Ct);
        clock.Stop();
        release.SetResult();

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, d => d.Code == MllpDiagnosticCodes.DeliveryUnknown);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"Timed out after {clock.Elapsed}.");
    }

    [Fact]
    public async Task Client_connect_timeout_is_reported_as_a_send_failure()
    {
        // A listener with a full backlog never completes new connections on most platforms; use an
        // unroutable address instead so the connect attempt hangs until the timeout.
        await using var client = new MllpClient(new MllpClientOptions
        {
            Host = "10.255.255.1",
            Port = 2575,
            Tls = TlsMode.None,
            AllowInsecureTransport = true,
            ConnectTimeout = TimeSpan.FromMilliseconds(200),
            MaxRetries = 0,
        });
        using var message = Parse(SyntheticMessages.OruR01V23);
        var clock = Stopwatch.StartNew();
        var result = await client.SendAndReceiveAckAsync(message, Ct);
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, d => d.Code == MllpDiagnosticCodes.SendFailed);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"Gave up after {clock.Elapsed}.");
    }

    [Fact]
    public async Task Client_echoes_many_messages_over_one_pooled_connection()
    {
        await using var server = await StartAsync(new DelegateHandler((ctx, _) =>
            ValueTask.FromResult(ctx.Message.Get("PID-5.1").Text == "ERROR" ? HandlerResult.Error("Rejected name") : HandlerResult.Accept())));
        await using var client = ClientFor(server.LocalEndPoint!.Port, o => o.MaxConnections = 2);

        var tasks = Enumerable.Range(0, 40).Select(async i =>
        {
            using var message = Parse(SyntheticMessages.OruR01V23);
            message.Set("MSH-10", $"ECHO{i:D3}").EnsureSucceeded();
            message.Set("PID-5.1", i % 10 == 0 ? "ERROR" : "SAMPLE").EnsureSucceeded();
            var result = await client.SendAndReceiveAckAsync(message, Ct);
            Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
            using var ack = result.Value;
            Assert.Equal($"ECHO{i:D3}", ack.Get("MSA-2").Text);
            Assert.Equal(i % 10 == 0 ? "AE" : "AA", ack.Get("MSA-1").Text);
        });

        await Task.WhenAll(tasks);
    }

    // ---------- Helpers ----------

    private static async Task<bool> ClosedByServerAsync(NetworkStream stream, TimeSpan within)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(within);
        var buffer = new byte[256];
        try
        {
            while (await stream.ReadAsync(buffer, timeout.Token) > 0)
            {
                // Ignore anything sent before the close.
            }

            return true;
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

    private static async Task<string> ReadFrameAsync(NetworkStream stream)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var received = new List<byte>();
        var buffer = new byte[4096];
        while (true)
        {
            var n = await stream.ReadAsync(buffer, timeout.Token);
            Assert.True(n > 0, "The connection closed before an ACK arrived.");
            received.AddRange(buffer.AsSpan(0, n).ToArray());
            var end = received.IndexOf(MllpFraming.EndBlock);
            if (end >= 0)
            {
                var start = received.IndexOf(MllpFraming.StartBlock);
                return Encoding.UTF8.GetString(received.Skip(start + 1).Take(end - start - 1).ToArray());
            }
        }
    }

    private static X509Certificate2 CreateCertificate(string subject, string extendedKeyUsage)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid(extendedKeyUsage) }, false));
        using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx), null);
    }
}
