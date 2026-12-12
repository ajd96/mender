using Mender.Hl7.V2.Transform;

namespace Mender.Hl7.V2.Anonymisation;

/// <summary>
/// Runs an <see cref="Anonymiser"/> as a transform step, so a transform can call it with
/// <c>{ "custom": { "name": "anonymise" } }</c>. A failed run (for example a leak) rejects the transform.
/// </summary>
public sealed class AnonymisationStep : ITransformStep
{
    private readonly Anonymiser _anonymiser;

    /// <summary>Creates the step.</summary>
    /// <param name="anonymiser">The anonymiser to run.</param>
    /// <param name="name">The name transforms use for the step. Default <c>anonymise</c>.</param>
    public AnonymisationStep(Anonymiser anonymiser, string name = "anonymise")
    {
        ArgumentNullException.ThrowIfNull(anonymiser);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _anonymiser = anonymiser;
        Name = name;
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public EditResult Execute(Hl7Message message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = _anonymiser.Anonymise(message);
        if (!result.Succeeded)
        {
            return EditResult.Fail(result.Diagnostics.First(d => d.Severity == Hl7DiagnosticSeverity.Error));
        }

        var warning = result.Diagnostics.FirstOrDefault();
        return warning is null ? EditResult.Ok : EditResult.OkWithWarning(warning);
    }
}
