using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Mender.Hl7.V2;

namespace Mender.Hl7.Transport.Mllp;

/// <summary>Transport security for an MLLP endpoint.</summary>
public enum TlsMode
{
    /// <summary>Plain TCP. Allowed only on loopback unless <c>AllowInsecureTransport</c> is set.</summary>
    None = 0,

    /// <summary>TLS 1.2 or 1.3 (the default). MLLP has no encryption of its own.</summary>
    Required = 1,
}

/// <summary>Options for <see cref="MllpServer"/>.</summary>
public sealed class MllpServerOptions
{
    /// <summary>Listener name, used in logs, metrics and DI keys.</summary>
    public string Name { get; set; } = "mllp";

    /// <summary>
    /// Address to bind: an IP address, or <c>any</c> for all interfaces (IPv4 and IPv6).
    /// Default <c>127.0.0.1</c>.
    /// </summary>
    public string BindAddress { get; set; } = "127.0.0.1";

    /// <summary>TCP port. Default 2575 (the IANA-registered HL7 port). 0 picks a free port.</summary>
    public int Port { get; set; } = 2575;

    /// <summary>Listen backlog.</summary>
    public int Backlog { get; set; } = 128;

    /// <summary>Transport security. Default <see cref="TlsMode.Required"/>.</summary>
    public TlsMode Tls { get; set; } = TlsMode.Required;

    /// <summary>Server certificate, required when <see cref="Tls"/> is <see cref="TlsMode.Required"/>.</summary>
    public X509Certificate2? ServerCertificate { get; set; }

    /// <summary>Require client certificates (mutual TLS).</summary>
    public bool RequireClientCertificate { get; set; }

    /// <summary>Custom client certificate validation, e.g. thumbprint allow-lists. Null uses the platform default.</summary>
    public RemoteCertificateValidationCallback? ClientCertificateValidator { get; set; }

    /// <summary>Check certificate revocation online. Default true.</summary>
    public bool CheckCertificateRevocation { get; set; } = true;

    /// <summary>Allow plain TCP on a non-loopback address. Default false; set only on isolated networks.</summary>
    public bool AllowInsecureTransport { get; set; }

    /// <summary>Largest frame accepted, in bytes. Default 16 MiB.</summary>
    public int MaxFrameBytes { get; set; } = 16 * 1024 * 1024;

    /// <summary>Most simultaneous connections; extra connections are closed. Default 100.</summary>
    public int MaxConnections { get; set; } = 100;

    /// <summary>A connection with no traffic for this long is closed. Default 5 minutes.</summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>A frame that has started must complete within this time. Default 30 seconds.</summary>
    public TimeSpan FrameTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>TLS handshake timeout. Default 10 seconds.</summary>
    public TimeSpan HandshakeTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>When not empty, only these remote IP addresses may connect.</summary>
    public IList<string> AllowedRemoteAddresses { get; set; } = new List<string>();

    /// <summary>Options for parsing inbound messages.</summary>
    public Hl7ParseOptions ParseOptions { get; set; } = new();

    /// <summary>Encoding for ACKs when their MSH-18 is empty. Default UTF-8 without BOM.</summary>
    public Encoding DefaultEncoding { get; set; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Returns configuration problems; empty when the options are valid.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Name))
        {
            errors.Add("Name is required.");
        }

        if (!TryGetBindAddress(out var address))
        {
            errors.Add("BindAddress must be an IP address or 'any'.");
        }

        if (Port is < 0 or > 65535)
        {
            errors.Add("Port must be between 0 and 65535.");
        }

        if (MaxFrameBytes <= 0 || MaxConnections <= 0 || Backlog <= 0)
        {
            errors.Add("MaxFrameBytes, MaxConnections and Backlog must be positive.");
        }

        if (IdleTimeout <= TimeSpan.Zero || FrameTimeout <= TimeSpan.Zero || HandshakeTimeout <= TimeSpan.Zero)
        {
            errors.Add("Timeouts must be positive.");
        }

        if (Tls == TlsMode.Required && ServerCertificate is null)
        {
            errors.Add("Tls is Required but no ServerCertificate is set.");
        }

        if (Tls == TlsMode.None && address is not null && !IPAddress.IsLoopback(address) && !AllowInsecureTransport)
        {
            errors.Add("Plain TCP is only allowed on loopback. Configure TLS, or set AllowInsecureTransport on an isolated network.");
        }

        foreach (var a in AllowedRemoteAddresses)
        {
            if (!IPAddress.TryParse(a, out _))
            {
                errors.Add("AllowedRemoteAddresses contains an invalid IP address.");
                break;
            }
        }

        return errors;
    }

    internal bool TryGetBindAddress(out IPAddress? address)
    {
        if (string.Equals(BindAddress, "any", StringComparison.OrdinalIgnoreCase) || BindAddress == "*")
        {
            address = IPAddress.IPv6Any;
            return true;
        }

        var ok = IPAddress.TryParse(BindAddress, out var parsed);
        address = parsed;
        return ok;
    }
}

/// <summary>Options for <see cref="MllpClient"/>.</summary>
public sealed class MllpClientOptions
{
    /// <summary>Client name, used in logs and DI keys.</summary>
    public string Name { get; set; } = "mllp-client";

    /// <summary>Host name or IP address of the receiver.</summary>
    public string Host { get; set; } = "localhost";

    /// <summary>Receiver port. Default 2575.</summary>
    public int Port { get; set; } = 2575;

    /// <summary>Transport security. Default <see cref="TlsMode.Required"/>.</summary>
    public TlsMode Tls { get; set; } = TlsMode.Required;

    /// <summary>Server name for TLS (SNI and certificate check). Defaults to <see cref="Host"/>.</summary>
    public string? TargetHost { get; set; }

    /// <summary>Client certificates for mutual TLS.</summary>
    public X509CertificateCollection? ClientCertificates { get; set; }

    /// <summary>Custom server certificate validation. Null uses the platform default.</summary>
    public RemoteCertificateValidationCallback? ServerCertificateValidator { get; set; }

    /// <summary>Check certificate revocation online. Default true.</summary>
    public bool CheckCertificateRevocation { get; set; } = true;

    /// <summary>Allow plain TCP to a non-loopback host. Default false.</summary>
    public bool AllowInsecureTransport { get; set; }

    /// <summary>Connect timeout. Default 10 seconds.</summary>
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>How long to wait for the ACK. Default 30 seconds.</summary>
    public TimeSpan AckTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Most persistent connections kept open. Default 1, which preserves message order.</summary>
    public int MaxConnections { get; set; } = 1;

    /// <summary>Retries after a connection failure. Default 3.</summary>
    public int MaxRetries { get; set; } = 3;

    /// <summary>Base delay between retries; doubles each time, with jitter. Default 200 ms.</summary>
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// Retry even when the message may already have been sent (risking a duplicate). Default false:
    /// such failures are returned so the caller decides.
    /// </summary>
    public bool RetryAfterSend { get; set; }

    /// <summary>Consecutive failures that open the circuit breaker. Default 5.</summary>
    public int CircuitBreakerThreshold { get; set; } = 5;

    /// <summary>How long the circuit stays open. Default 30 seconds.</summary>
    public TimeSpan CircuitBreakerDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Largest ACK frame accepted. Default 16 MiB.</summary>
    public int MaxFrameBytes { get; set; } = 16 * 1024 * 1024;

    /// <summary>Check that MSA-2 of the ACK equals MSH-10 of the message. Default true.</summary>
    public bool ValidateAckControlId { get; set; } = true;

    /// <summary>Encoding for outbound messages when MSH-18 is empty. Default UTF-8 without BOM.</summary>
    public Encoding DefaultEncoding { get; set; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Options for parsing ACKs.</summary>
    public Hl7ParseOptions ParseOptions { get; set; } = new();

    /// <summary>Returns configuration problems; empty when the options are valid.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Host))
        {
            errors.Add("Host is required.");
        }

        if (Port is < 1 or > 65535)
        {
            errors.Add("Port must be between 1 and 65535.");
        }

        if (MaxConnections <= 0 || MaxRetries < 0 || MaxFrameBytes <= 0 || CircuitBreakerThreshold <= 0)
        {
            errors.Add("MaxConnections, MaxFrameBytes and CircuitBreakerThreshold must be positive; MaxRetries must not be negative.");
        }

        if (ConnectTimeout <= TimeSpan.Zero || AckTimeout <= TimeSpan.Zero)
        {
            errors.Add("Timeouts must be positive.");
        }

        if (Tls == TlsMode.None && !IsLoopbackHost(Host) && !AllowInsecureTransport)
        {
            errors.Add("Plain TCP is only allowed to a loopback host. Configure TLS, or set AllowInsecureTransport on an isolated network.");
        }

        return errors;
    }

    private static bool IsLoopbackHost(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip));
}
