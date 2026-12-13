using System.Net;
using Mender.Hl7.Transport.Mllp.Kestrel;
using Mender.Hl7.V2;

// An ASP.NET Core host that serves HTTP on port 5000 and MLLP on port 2575, both on loopback.
// Plain TCP is allowed only because it binds to loopback; elsewhere call UseHttps(certificate) before UseHl7Mllp.
var builder = WebApplication.CreateSlimBuilder(args);
builder.Services.AddSingleton<IHl7MessageHandler, AcceptAll>();
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.Listen(IPAddress.Loopback, 5000);
    kestrel.Listen(IPAddress.Loopback, 2575, mllp => mllp.UseHl7Mllp(configure: o => o.Name = "mllp-in"));
});

var app = builder.Build();
app.MapGet("/", () => "MLLP on 127.0.0.1:2575");
await app.RunAsync();

/// <summary>Accepts every message; the listener sends the ACK.</summary>
internal sealed class AcceptAll : IHl7MessageHandler
{
    public ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken cancellationToken) =>
        ValueTask.FromResult(HandlerResult.Accept());
}
