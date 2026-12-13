using System.Text;
using Mender.Hl7.V2;

namespace Mender.Hl7.Transport.Mllp.Kestrel;

/// <summary>Options for an MLLP endpoint on Kestrel (<see cref="Hl7MllpListenOptionsExtensions.UseHl7Mllp"/>).</summary>
public sealed class MllpKestrelOptions
{
    /// <summary>Listener name, used in logs, traces, metrics and <see cref="Hl7InboundContext.Listener"/>.</summary>
    public string Name { get; set; } = "mllp";

    /// <summary>Largest frame accepted; a larger frame closes the connection.</summary>
    public int MaxFrameBytes { get; set; } = 16 * 1024 * 1024;

    /// <summary>How long a connection may be idle between frames before it is closed.</summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>How long a started frame may take to complete before the connection is closed.</summary>
    public TimeSpan FrameTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Parser options for inbound messages.</summary>
    public Hl7ParseOptions ParseOptions { get; set; } = new();

    /// <summary>Encoding for ACKs when MSH-18 names none.</summary>
    public Encoding DefaultEncoding { get; set; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Allows plain TCP on a non-loopback endpoint. Use only on an isolated network: MLLP has no encryption of its own.</summary>
    public bool AllowInsecureTransport { get; set; }

    /// <summary>Returns configuration problems; empty when the options are valid.</summary>
    public IReadOnlyList<string> Validate() => ToConnectionOptions().Validate();

    internal MllpConnectionOptions ToConnectionOptions() => new()
    {
        Name = Name,
        MaxFrameBytes = MaxFrameBytes,
        IdleTimeout = IdleTimeout,
        FrameTimeout = FrameTimeout,
        ParseOptions = ParseOptions,
        DefaultEncoding = DefaultEncoding,
    };
}
