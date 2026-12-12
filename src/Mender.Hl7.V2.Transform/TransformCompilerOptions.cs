namespace Mender.Hl7.V2.Transform;

/// <summary>Options for <see cref="TransformCompiler"/>.</summary>
public sealed class TransformCompilerOptions
{
    /// <summary>Default options.</summary>
    public static TransformCompilerOptions Default { get; } = new();

    /// <summary>Largest definition accepted, in bytes. Default 256 KiB.</summary>
    public int MaxDefinitionBytes { get; init; } = 256 * 1024;

    /// <summary>Deepest nesting of <c>forEach</c> steps. Default 4.</summary>
    public int MaxNesting { get; init; } = 4;

    /// <summary>Most characters in one <c>when</c> condition. Default 2,048.</summary>
    public int MaxPredicateLength { get; init; } = 2048;

    /// <summary>Timeout for each regular expression match. Default 100 ms.</summary>
    public TimeSpan RegexTimeout { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Directories that <see cref="TransformCompiler.LoadFile"/> may read from. Empty (the default) means
    /// no file can be loaded: transform files load only from trusted locations.
    /// </summary>
    public IReadOnlyList<string> TrustedDirectories { get; init; } = [];

    /// <summary>Budget used when a definition has no <c>budget</c> property.</summary>
    public TransformBudget DefaultBudget { get; init; } = TransformBudget.Default;

    /// <summary>Clock for the time budget. Tests replace it.</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
}
