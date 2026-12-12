using Mender.Hl7.Hosting;
using Mender.Hl7.Transport.Mllp;
using Mender.Hl7.V2;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// A minimal MLLP listener: accepts every message, logs a PHI-free summary and returns an ACK.
// Try it with any MLLP sender on 127.0.0.1:2575. Plain TCP is allowed only because it binds to loopback.
var builder = Host.CreateApplicationBuilder(args);

builder.Services
    .AddHl7V2(o => o.Mode = ParseMode.Lenient)
    .AddHl7MllpServer("echo", o =>
    {
        builder.Configuration.GetSection("Mllp").Bind(o);
        o.Tls = TlsMode.None;
    })
    .AddHandler<EchoHandler>();

await builder.Build().RunAsync();

/// <summary>Accepts every message. Shows how to read and edit safely without logging PHI.</summary>
internal sealed partial class EchoHandler : IHl7MessageHandler
{
    private readonly ILogger<EchoHandler> _logger;

    public EchoHandler(ILogger<EchoHandler> logger) => _logger = logger;

    public ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken cancellationToken)
    {
        // Hl7Message.ToString() is a PHI-free summary: message type, version and segment count.
        Received(_logger, context.Message.ToString(), context.ConnectionId);

        // Example edit on a copy: normalise the receiving application.
        using var copy = context.Message.Clone();
        var result = copy.Set("MSH-5", "ECHO");
        if (!result.Succeeded)
        {
            return ValueTask.FromResult(HandlerResult.Error("Could not normalise MSH-5."));
        }

        return ValueTask.FromResult(HandlerResult.Accept());
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Received {Summary} on {Connection}")]
    private static partial void Received(ILogger logger, string summary, string connection);
}
