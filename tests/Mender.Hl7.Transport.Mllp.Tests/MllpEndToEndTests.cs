using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Mender.Hl7.Testing;
using Mender.Hl7.V2;

namespace Mender.Hl7.Transport.Mllp.Tests;

public class MllpEndToEndTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class RecordingHandler : IHl7MessageHandler
    {
        private readonly Func<Hl7InboundContext, HandlerResult> _respond;

        public RecordingHandler(Func<Hl7InboundContext, HandlerResult> respond) => _respond = respond;

        public ConcurrentQueue<string> ControlIds { get; } = new();

        public ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken cancellationToken)
        {
            ControlIds.Enqueue(context.Message.ControlId);
            return ValueTask.FromResult(_respond(context));
        }
    }

    private static RecordingHandler Accepting() => new(_ => HandlerResult.Accept());

    private static async Task<MllpServer> StartAsync(IHl7MessageHandler handler, Action<MllpServerOptions>? configure = null)
    {
        var options = new MllpServerOptions { Name = "test", BindAddress = "127.0.0.1", Port = 0, Tls = TlsMode.None };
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

    [Fact]
    public async Task Accepted_messages_get_an_AA_with_the_control_id()
    {
        var handler = Accepting();
        await using var server = await StartAsync(handler);
        await using var client = ClientFor(server.LocalEndPoint!.Port);
        using var message = Parse(SyntheticMessages.OruR01V23);

        var result = await client.SendAndReceiveAckAsync(message, Ct);

        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        using var ack = result.Value;
        Assert.Equal("AA", ack.Get("MSA-1").Text);
        Assert.Equal("LAB00042", ack.Get("MSA-2").Text);
        Assert.Equal(new[] { "LAB00042" }, handler.ControlIds);
    }

    [Fact]
    public async Task Handler_errors_and_exceptions_become_AE()
    {
        await using var erroring = await StartAsync(new RecordingHandler(_ => HandlerResult.Error("Unknown ward", Hl7ErrorCodes.TableValueNotFound)));
        await using var client = ClientFor(erroring.LocalEndPoint!.Port);
        using var message = Parse(SyntheticMessages.OruR01V23);
        using (var ack = (await client.SendAndReceiveAckAsync(message, Ct)).Value!)
        {
            Assert.Equal("AE", ack.Get("MSA-1").Text);
            Assert.Equal("Unknown ward", ack.Get("MSA-3").Text);
        }

        await using var throwing = await StartAsync(new RecordingHandler(_ => throw new InvalidOperationException("boom")));
        await using var client2 = ClientFor(throwing.LocalEndPoint!.Port);
        using var ack2 = (await client2.SendAndReceiveAckAsync(message, Ct)).Value!;
        Assert.Equal("AE", ack2.Get("MSA-1").Text);
    }

    [Fact]
    public async Task Enhanced_mode_messages_get_a_commit_ACK()
    {
        await using var server = await StartAsync(Accepting());
        await using var client = ClientFor(server.LocalEndPoint!.Port);
        using var message = Parse(SyntheticMessages.AdtA01V251);
        using var ack = (await client.SendAndReceiveAckAsync(message, Ct)).Value!;
        Assert.Equal("CA", ack.Get("MSA-1").Text);
    }

    [Fact]
    public async Task Messages_on_one_connection_are_handled_in_order()
    {
        var handler = Accepting();
        await using var server = await StartAsync(handler);
        await using var client = ClientFor(server.LocalEndPoint!.Port);
        var expected = new List<string>();
        for (var i = 0; i < 25; i++)
        {
            using var message = Parse(SyntheticMessages.OruR01V23);
            var id = $"ORDER{i:D3}";
            message.Set("MSH-10", id).EnsureSucceeded();
            expected.Add(id);
            using var ack = (await client.SendAndReceiveAckAsync(message, Ct)).Value!;
            Assert.Equal(id, ack.Get("MSA-2").Text);
        }

        Assert.Equal(expected, handler.ControlIds);
    }

    [Fact]
    public async Task Concurrent_clients_are_all_acknowledged()
    {
        await using var server = await StartAsync(Accepting());
        var port = server.LocalEndPoint!.Port;
        var tasks = Enumerable.Range(0, 5).Select(async c =>
        {
            await using var client = ClientFor(port);
            for (var i = 0; i < 10; i++)
            {
                using var message = Parse(SyntheticMessages.OruR01V23);
                message.Set("MSH-10", $"C{c}M{i}").EnsureSucceeded();
                var result = await client.SendAndReceiveAckAsync(message, Ct);
                Assert.True(result.IsSuccess);
                result.Value.Dispose();
            }
        });

        await Task.WhenAll(tasks);
    }

    [Fact]
    public async Task No_ACK_is_sent_when_MSH_15_says_never()
    {
        await using var server = await StartAsync(Accepting());
        await using var client = ClientFor(server.LocalEndPoint!.Port, o => o.AckTimeout = TimeSpan.FromMilliseconds(500));
        using var message = Parse("MSH|^~\\&|A|B|C|D|20240101||ADT^A01|NE1|P|2.5.1|||NE|AL\rPID|1\r");

        var result = await client.SendAndReceiveAckAsync(message, Ct);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, d => d.Code == MllpDiagnosticCodes.DeliveryUnknown);
    }

    [Fact]
    public async Task Raw_sockets_garbage_and_unparseable_frames_do_not_stop_the_connection()
    {
        await using var server = await StartAsync(Accepting());
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, server.LocalEndPoint!.Port, Ct);
        var stream = tcp.GetStream();

        // Garbage, an unparseable frame (no ACK), then a valid frame (ACK).
        var payload = Encoding.ASCII.GetBytes("junk")
            .Concat(MllpFraming.Frame(Encoding.ASCII.GetBytes("NOT HL7")))
            .Concat(MllpFraming.Frame(Encoding.UTF8.GetBytes(SyntheticMessages.OruR01V23)))
            .ToArray();
        await stream.WriteAsync(payload, Ct);

        var ack = await ReadFrameAsync(stream);
        using var parsed = Parse(ack);
        Assert.Equal("AA", parsed.Get("MSA-1").Text);
    }

    [Fact]
    public async Task Oversized_frames_close_the_connection()
    {
        await using var server = await StartAsync(Accepting(), o => o.MaxFrameBytes = 64);
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, server.LocalEndPoint!.Port, Ct);
        var stream = tcp.GetStream();
        await stream.WriteAsync(MllpFraming.Frame(new byte[1000]), Ct);

        var buffer = new byte[16];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        int read;
        try
        {
            read = await stream.ReadAsync(buffer, timeout.Token);
        }
        catch (IOException)
        {
            read = 0;
        }

        Assert.Equal(0, read);
    }

    [Fact]
    public async Task Client_reports_failure_when_nothing_is_listening()
    {
        var port = FreePort();
        await using var client = ClientFor(port, o => o.MaxRetries = 1);
        using var message = Parse(SyntheticMessages.OruR01V23);
        var result = await client.SendAndReceiveAckAsync(message, Ct);
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, d => d.Code == MllpDiagnosticCodes.SendFailed);
    }

    [Fact]
    public async Task Circuit_breaker_opens_after_repeated_failures()
    {
        var port = FreePort();
        await using var client = ClientFor(port, o =>
        {
            o.MaxRetries = 0;
            o.CircuitBreakerThreshold = 2;
            o.CircuitBreakerDuration = TimeSpan.FromMinutes(1);
        });
        using var message = Parse(SyntheticMessages.OruR01V23);
        await client.SendAndReceiveAckAsync(message, Ct);
        await client.SendAndReceiveAckAsync(message, Ct);
        var third = await client.SendAndReceiveAckAsync(message, Ct);
        Assert.Contains(third.Diagnostics, d => d.Code == MllpDiagnosticCodes.CircuitOpen);
    }

    [Fact]
    public async Task Remote_addresses_outside_the_allow_list_are_refused()
    {
        await using var server = await StartAsync(Accepting(), o => o.AllowedRemoteAddresses = ["10.1.2.3"]);
        await using var client = ClientFor(server.LocalEndPoint!.Port, o =>
        {
            o.MaxRetries = 0;
            o.AckTimeout = TimeSpan.FromSeconds(2);
        });
        using var message = Parse(SyntheticMessages.OruR01V23);
        var result = await client.SendAndReceiveAckAsync(message, Ct);
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task Insecure_or_incomplete_options_are_refused()
    {
        var plainOnAllInterfaces = new MllpServer(new MllpServerOptions { BindAddress = "0.0.0.0", Port = 0, Tls = TlsMode.None }, Accepting());
        await Assert.ThrowsAsync<InvalidOperationException>(() => plainOnAllInterfaces.StartAsync(Ct));

        var tlsWithoutCertificate = new MllpServer(new MllpServerOptions { Port = 0, Tls = TlsMode.Required }, Accepting());
        await Assert.ThrowsAsync<InvalidOperationException>(() => tlsWithoutCertificate.StartAsync(Ct));

        Assert.Throws<ArgumentException>(() => new MllpClient(new MllpClientOptions { Host = "hl7.example.org", Tls = TlsMode.None }));
        Assert.Empty(new MllpClientOptions { Host = "hl7.example.org", Tls = TlsMode.None, AllowInsecureTransport = true }.Validate());
    }

    [Fact]
    public async Task Tls_end_to_end_with_a_pinned_self_signed_certificate()
    {
        if (OperatingSystem.IsMacOS())
        {
            Assert.Skip("Ephemeral TLS server certificates need keychain access on macOS.");
        }

        using var certificate = CreateCertificate();
        var thumbprint = certificate.GetCertHashString();
        await using var server = await StartAsync(Accepting(), o =>
        {
            o.Tls = TlsMode.Required;
            o.ServerCertificate = certificate;
            o.CheckCertificateRevocation = false;
        });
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

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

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
