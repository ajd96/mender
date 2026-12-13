using System.Diagnostics.CodeAnalysis;
using Mender.Hl7.Transport.Mllp;
using Mender.Hl7.V2;
using Mender.Hl7.V2.Ack;
using Mender.Hl7.V2.Transform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mender.Hl7.Hosting;

/// <summary>Registers the HL7 library with Microsoft.Extensions.DependencyInjection.</summary>
public static class Hl7ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the v2 parser (<see cref="IHl7V2Parser"/>), the ACK factory (<see cref="IAckFactory"/>)
    /// and <see cref="TimeProvider"/>, all as singletons.
    /// </summary>
    /// <example>
    /// <code>
    /// services.AddHl7V2(o => o.Mode = ParseMode.Lenient)
    ///         .AddHl7MllpServer("lab-in", o => { o.Port = 2575; o.ServerCertificate = cert; })
    ///         .AddHandler&lt;LabResultHandler&gt;();
    /// </code>
    /// </example>
    public static IServiceCollection AddHl7V2(this IServiceCollection services, Action<Hl7ParseOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = services.AddOptions<Hl7ParseOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IHl7V2Parser>(sp => new Hl7V2Parser(sp.GetRequiredService<IOptions<Hl7ParseOptions>>().Value));
        services.TryAddSingleton<IAckFactory>(sp => new AckFactory(sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<Hl7ListenerRegistry>();
        return services;
    }

    /// <summary>
    /// Adds a hosted MLLP listener named <paramref name="name"/>. Options are validated on start-up.
    /// Register its handler with <see cref="Hl7MllpServerBuilder.AddHandler{THandler}"/>.
    /// </summary>
    public static Hl7MllpServerBuilder AddHl7MllpServer(this IServiceCollection services, string name, Action<MllpServerOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddHl7V2();
        services.AddOptions<MllpServerOptions>(name)
            .Configure(o =>
            {
                o.Name = name;
                configure(o);
            })
            .Validate(o => o.Validate().Count == 0, $"MLLP server options for '{name}' are invalid. Call MllpServerOptions.Validate() for details.")
            .ValidateOnStart();

        services.AddSingleton<IHostedService>(sp => new MllpServerHostedService(
            name,
            sp.GetRequiredService<IOptionsMonitor<MllpServerOptions>>().Get(name),
            Hl7Pipeline.ResolveHandler(sp, name),
            sp.GetRequiredService<IHl7V2Parser>(),
            sp.GetRequiredService<IAckFactory>(),
            sp.GetRequiredService<ILoggerFactory>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<Hl7ListenerRegistry>()));

        return new Hl7MllpServerBuilder(services, name);
    }

    /// <summary>
    /// Adds a named MLLP client, resolved with <c>GetRequiredKeyedService&lt;IMllpClient&gt;(name)</c>
    /// or <c>[FromKeyedServices("name")]</c>.
    /// </summary>
    public static IServiceCollection AddHl7MllpClient(this IServiceCollection services, string name, Action<MllpClientOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddHl7V2();
        services.AddOptions<MllpClientOptions>(name)
            .Configure(o =>
            {
                o.Name = name;
                configure(o);
            })
            .Validate(o => o.Validate().Count == 0, $"MLLP client options for '{name}' are invalid. Call MllpClientOptions.Validate() for details.")
            .ValidateOnStart();

        services.AddKeyedSingleton<IMllpClient>(name, (sp, key) => new MllpClient(
            sp.GetRequiredService<IOptionsMonitor<MllpClientOptions>>().Get(name),
            sp.GetRequiredService<IHl7V2Parser>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<MllpClient>(),
            sp.GetRequiredService<TimeProvider>()));
        return services;
    }
}

/// <summary>Configures a hosted MLLP listener.</summary>
public sealed class Hl7MllpServerBuilder
{
    internal Hl7MllpServerBuilder(IServiceCollection services, string name)
    {
        Services = services;
        Name = name;
    }

    /// <summary>The service collection.</summary>
    public IServiceCollection Services { get; }

    /// <summary>Listener name.</summary>
    public string Name { get; }

    /// <summary>Sets the handler for this listener, registered as a keyed singleton.</summary>
    public Hl7MllpServerBuilder AddHandler<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>()
        where THandler : class, IHl7MessageHandler
    {
        Services.AddKeyedSingleton<IHl7MessageHandler, THandler>(Name);
        return this;
    }

    /// <summary>Sets the handler for this listener from a factory.</summary>
    public Hl7MllpServerBuilder AddHandler(Func<IServiceProvider, IHl7MessageHandler> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        Services.AddKeyedSingleton(Name, (sp, _) => factory(sp));
        return this;
    }

    /// <summary>
    /// Runs the transform registered as <paramref name="transformName"/> (with <c>AddHl7Transform</c> or
    /// <c>AddHl7TransformFile</c>) on each message before the handler. Call again to add more; they run in order.
    /// ACKs still go to the original sender, because they are built from the message as received.
    /// </summary>
    public Hl7MllpServerBuilder UseTransform(string transformName)
    {
        Hl7Pipeline.AddTransform(Services, Name, transformName);
        return this;
    }

    /// <summary>Sets how messages rejected by a transform are acknowledged. Default AR with fixed text.</summary>
    public Hl7MllpServerBuilder WithTransformStageOptions(TransformStageOptions options)
    {
        Hl7Pipeline.SetStageOptions(Services, Name, options);
        return this;
    }
}
