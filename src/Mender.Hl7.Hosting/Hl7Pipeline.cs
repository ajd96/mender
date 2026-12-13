using System.Diagnostics.CodeAnalysis;
using Mender.Hl7.Transport.File;
using Mender.Hl7.V2;
using Mender.Hl7.V2.Ack;
using Mender.Hl7.V2.Transform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mender.Hl7.Hosting;

/// <summary>Registers transforms and hosted file listeners.</summary>
public static class Hl7PipelineServiceCollectionExtensions
{
    /// <summary>
    /// Registers the <see cref="TransformCompiler"/> used by <see cref="AddHl7TransformFile"/>. Custom steps
    /// (<see cref="ITransformStep"/>) and value maps (<see cref="IValueMap"/>) registered in the container are
    /// passed to it. Optional: without it, a compiler with default options is registered on first use.
    /// </summary>
    public static IServiceCollection AddHl7TransformCompiler(this IServiceCollection services, TransformCompilerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(sp => new TransformCompiler(
            options,
            sp.GetServices<ITransformStep>(),
            sp.GetServices<IValueMap>()));
        return services;
    }

    /// <summary>Registers a transform under <paramref name="name"/>, for <c>UseTransform(name)</c> on a listener.</summary>
    public static IServiceCollection AddHl7Transform(this IServiceCollection services, string name, Func<IServiceProvider, ITransform> factory)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(factory);
        services.AddKeyedSingleton(name, (sp, _) => factory(sp));
        return services;
    }

    /// <summary>
    /// Registers a transform file under <paramref name="name"/>. The file is compiled once, when a listener that
    /// uses it starts; it must be in one of the compiler's <see cref="TransformCompilerOptions.TrustedDirectories"/>.
    /// A file that fails to compile stops start-up with an <see cref="InvalidOperationException"/> listing the
    /// diagnostic codes and locations.
    /// </summary>
    public static IServiceCollection AddHl7TransformFile(this IServiceCollection services, string name, string path)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        services.AddHl7TransformCompiler();
        return services.AddHl7Transform(name, sp =>
        {
            var result = sp.GetRequiredService<TransformCompiler>().LoadFile(path);
            if (!result.TryGetValue(out var transform))
            {
                var problems = string.Join("; ", result.Diagnostics.Select(d => d.Code + (d.Location is null ? string.Empty : " at " + d.Location) + ": " + d.Message));
                throw new InvalidOperationException($"Transform '{name}' failed to compile: {problems}");
            }

            return transform;
        });
    }

    /// <summary>
    /// Adds a hosted file listener named <paramref name="name"/>. Options are validated on start-up.
    /// Register its handler with <see cref="Hl7FileListenerBuilder.AddHandler{THandler}"/>.
    /// </summary>
    public static Hl7FileListenerBuilder AddHl7FileListener(this IServiceCollection services, string name, Action<FileListenerOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        services.AddHl7V2();
        services.AddOptions<FileListenerOptions>(name)
            .Configure(o =>
            {
                o.Name = name;
                configure(o);
            })
            .Validate(o => IsValid(o), $"File listener options for '{name}' are invalid. Call FileListenerOptions.Validate() for details.")
            .ValidateOnStart();

        services.AddSingleton<IHostedService>(sp => new FileListenerHostedService(
            name,
            new FileListener(
                sp.GetRequiredService<IOptionsMonitor<FileListenerOptions>>().Get(name),
                Hl7Pipeline.ResolveHandler(sp, name),
                sp.GetRequiredService<ILoggerFactory>().CreateLogger<FileListener>(),
                sp.GetRequiredService<IHl7V2Parser>(),
                sp.GetRequiredService<IAckFactory>(),
                sp.GetRequiredService<TimeProvider>()),
            sp.GetRequiredService<Hl7ListenerRegistry>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<FileListenerHostedService>()));

        return new Hl7FileListenerBuilder(services, name);
    }

    private static bool IsValid(FileListenerOptions options)
    {
        try
        {
            options.Validate();
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}

/// <summary>Configures a hosted file listener.</summary>
public sealed class Hl7FileListenerBuilder
{
    internal Hl7FileListenerBuilder(IServiceCollection services, string name)
    {
        Services = services;
        Name = name;
    }

    /// <summary>The service collection.</summary>
    public IServiceCollection Services { get; }

    /// <summary>Listener name.</summary>
    public string Name { get; }

    /// <summary>Sets the handler for this listener, registered as a keyed singleton.</summary>
    public Hl7FileListenerBuilder AddHandler<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler>()
        where THandler : class, IHl7MessageHandler
    {
        Services.AddKeyedSingleton<IHl7MessageHandler, THandler>(Name);
        return this;
    }

    /// <summary>Sets the handler for this listener from a factory.</summary>
    public Hl7FileListenerBuilder AddHandler(Func<IServiceProvider, IHl7MessageHandler> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        Services.AddKeyedSingleton(Name, (sp, _) => factory(sp));
        return this;
    }

    /// <summary>
    /// Runs the transform registered as <paramref name="transformName"/> on each message before the handler.
    /// Call again to add more; they run in order.
    /// </summary>
    public Hl7FileListenerBuilder UseTransform(string transformName)
    {
        Hl7Pipeline.AddTransform(Services, Name, transformName);
        return this;
    }

    /// <summary>Sets how messages rejected by a transform are acknowledged. Default AR with fixed text.</summary>
    public Hl7FileListenerBuilder WithTransformStageOptions(TransformStageOptions options)
    {
        Hl7Pipeline.SetStageOptions(Services, Name, options);
        return this;
    }
}

/// <summary>The transforms configured for one listener.</summary>
internal sealed class Hl7Pipeline
{
    public List<string> Transforms { get; } = [];

    public TransformStageOptions? StageOptions { get; set; }

    public static void AddTransform(IServiceCollection services, string listener, string transformName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(transformName);
        services.Configure<Hl7Pipeline>(listener, p => p.Transforms.Add(transformName));
    }

    public static void SetStageOptions(IServiceCollection services, string listener, TransformStageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        services.Configure<Hl7Pipeline>(listener, p => p.StageOptions = options);
    }

    /// <summary>The listener's handler, wrapped in a transform stage when it uses transforms.</summary>
    public static IHl7MessageHandler ResolveHandler(IServiceProvider services, string listener)
    {
        var handler = services.GetRequiredKeyedService<IHl7MessageHandler>(listener);
        var pipeline = services.GetService<IOptionsMonitor<Hl7Pipeline>>()?.Get(listener);
        if (pipeline is null || pipeline.Transforms.Count == 0)
        {
            return handler;
        }

        var transforms = new List<ITransform>(pipeline.Transforms.Count);
        foreach (var name in pipeline.Transforms)
        {
            transforms.Add(services.GetKeyedService<ITransform>(name)
                ?? throw new InvalidOperationException($"Listener '{listener}' uses transform '{name}', which is not registered. Call AddHl7Transform or AddHl7TransformFile."));
        }

        return new TransformingMessageHandler(transforms, handler, pipeline.StageOptions);
    }
}

/// <summary>Runs one <see cref="FileListener"/> for the lifetime of the host.</summary>
internal sealed partial class FileListenerHostedService(
    string name,
    FileListener listener,
    Hl7ListenerRegistry registry,
    ILogger<FileListenerHostedService> logger) : BackgroundService, IAsyncDisposable
{
    public async ValueTask DisposeAsync()
    {
        await listener.DisposeAsync().ConfigureAwait(false);
        Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        registry.RegisterFile(name, listener);
        try
        {
            await listener.RunAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            // Only the exception type: messages from file I/O can carry file names, which senders choose.
            registry.MarkFileFailed(name);
            LogStopped(logger, name, ex.GetType().Name);
            return;
        }

        registry.UnregisterFile(name);
    }

    [LoggerMessage(EventId = 3601, Level = LogLevel.Error, Message = "File listener {Listener} stopped unexpectedly ({ExceptionType}).")]
    private static partial void LogStopped(ILogger logger, string listener, string exceptionType);
}
