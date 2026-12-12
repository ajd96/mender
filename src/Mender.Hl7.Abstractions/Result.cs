using System.Diagnostics.CodeAnalysis;

namespace Mender.Hl7;

/// <summary>
/// The outcome of an operation that can fail because of the data it was given.
/// Data errors are reported through <see cref="Diagnostics"/>, never thrown (ADR-008).
/// </summary>
/// <typeparam name="T">Type of the value on success.</typeparam>
public readonly struct Result<T>
{
    private readonly T? _value;
    private readonly IReadOnlyList<Hl7Diagnostic>? _diagnostics;

    private Result(bool isSuccess, T? value, IReadOnlyList<Hl7Diagnostic>? diagnostics)
    {
        IsSuccess = isSuccess;
        _value = value;
        _diagnostics = diagnostics;
    }

    /// <summary>True when a value was produced. Warnings may still be present.</summary>
    [MemberNotNullWhen(true, nameof(Value))]
    public bool IsSuccess { get; }

    /// <summary>The value. Throws <see cref="InvalidOperationException"/> when <see cref="IsSuccess"/> is false.</summary>
    public T? Value => IsSuccess
        ? _value
        : throw new InvalidOperationException("The operation failed; inspect Diagnostics instead of reading Value.");

    /// <summary>All diagnostics, including warnings on success.</summary>
    public IReadOnlyList<Hl7Diagnostic> Diagnostics => _diagnostics ?? Array.Empty<Hl7Diagnostic>();

    /// <summary>True when any diagnostic has <see cref="Hl7DiagnosticSeverity.Error"/> severity.</summary>
    public bool HasErrors
    {
        get
        {
            // Indexed loop: enumerating through the interface would allocate.
            var diagnostics = Diagnostics;
            for (var i = 0; i < diagnostics.Count; i++)
            {
                if (diagnostics[i].Severity == Hl7DiagnosticSeverity.Error)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Gets the value when the operation succeeded.</summary>
    public bool TryGetValue([MaybeNullWhen(false)] out T value)
    {
        value = _value!;
        return IsSuccess;
    }

    /// <summary>Creates a successful result.</summary>
    public static Result<T> Success(T value, IReadOnlyList<Hl7Diagnostic>? diagnostics = null) =>
        new(true, value, diagnostics);

    /// <summary>Creates a failed result.</summary>
    public static Result<T> Failure(IReadOnlyList<Hl7Diagnostic> diagnostics) =>
        new(false, default, diagnostics);

    /// <summary>Creates a failed result with a single diagnostic.</summary>
    public static Result<T> Failure(Hl7Diagnostic diagnostic) =>
        new(false, default, new[] { diagnostic });

    /// <summary>A PHI-free summary.</summary>
    public override string ToString() =>
        IsSuccess ? $"Success ({Diagnostics.Count} diagnostics)" : $"Failure ({Diagnostics.Count} diagnostics)";
}
