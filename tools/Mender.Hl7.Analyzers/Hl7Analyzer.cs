using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Mender.Hl7.Analyzers;

/// <summary>
/// MENDER001: raw HL7 content (ER7 text, segment text or field values) passed to a logger.
/// MENDER002: an <c>EditResult</c> returned by an edit is ignored.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class Hl7Analyzer : DiagnosticAnalyzer
{
    /// <summary>Raw message content logged.</summary>
    public const string RawContentLoggedId = "MENDER001";

    /// <summary>EditResult ignored.</summary>
    public const string EditResultIgnoredId = "MENDER002";

    internal static readonly DiagnosticDescriptor RawContentLogged = new(
        RawContentLoggedId,
        title: "HL7 message content passed to a logger",
        messageFormat: "HL7 message content is passed to '{0}'; messages may contain PHI. Log the message summary (ToString()) or non-PHI fields instead.",
        category: "Security",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Hl7Message.ToString() is a PHI-free summary, but ER7 text, segment text and field values are not.");

    internal static readonly DiagnosticDescriptor EditResultIgnored = new(
        EditResultIgnoredId,
        title: "EditResult ignored",
        messageFormat: "The result of '{0}' is ignored; a rejected edit leaves the message unchanged. Check Succeeded or call EnsureSucceeded().",
        category: "Reliability",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(RawContentLogged, EditResultIgnored);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var compilation = start.Compilation;
            var editResult = compilation.GetTypeByMetadataName("Mender.Hl7.V2.EditResult");
            var hl7Value = compilation.GetTypeByMetadataName("Mender.Hl7.V2.Hl7Value");
            var loggerExtensions = compilation.GetTypeByMetadataName("Microsoft.Extensions.Logging.LoggerExtensions");
            var logger = compilation.GetTypeByMetadataName("Microsoft.Extensions.Logging.ILogger");

            if (editResult is not null)
            {
                start.RegisterOperationAction(ctx => AnalyzeStatement(ctx, editResult), OperationKind.ExpressionStatement);
            }

            if (loggerExtensions is not null || logger is not null)
            {
                start.RegisterOperationAction(ctx => AnalyzeInvocation(ctx, hl7Value, loggerExtensions, logger), OperationKind.Invocation);
            }
        });
    }

    private static void AnalyzeStatement(OperationAnalysisContext context, INamedTypeSymbol editResult)
    {
        var statement = (IExpressionStatementOperation)context.Operation;
        if (statement.Operation is IInvocationOperation invocation
            && SymbolEqualityComparer.Default.Equals(invocation.TargetMethod.ReturnType, editResult))
        {
            context.ReportDiagnostic(Diagnostic.Create(EditResultIgnored, invocation.Syntax.GetLocation(), invocation.TargetMethod.Name));
        }
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context, INamedTypeSymbol? hl7Value, INamedTypeSymbol? loggerExtensions, INamedTypeSymbol? logger)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod;
        var isLogging =
            (loggerExtensions is not null && SymbolEqualityComparer.Default.Equals(method.ContainingType, loggerExtensions))
            || (logger is not null && method.Name == "Log" && SymbolEqualityComparer.Default.Equals(method.ContainingType, logger));
        if (!isLogging)
        {
            return;
        }

        foreach (var argument in invocation.Arguments)
        {
            foreach (var value in Flatten(argument.Value))
            {
                if (IsRawContent(value, hl7Value))
                {
                    context.ReportDiagnostic(Diagnostic.Create(RawContentLogged, value.Syntax.GetLocation(), method.Name));
                    return;
                }
            }
        }
    }

    private static IEnumerable<IOperation> Flatten(IOperation operation)
    {
        var op = Unwrap(operation);
        if (op is IArrayCreationOperation { Initializer: { } initializer })
        {
            foreach (var element in initializer.ElementValues)
            {
                foreach (var inner in Flatten(element))
                {
                    yield return inner;
                }
            }
        }
        else if (op is IInterpolatedStringOperation interpolated)
        {
            foreach (var part in interpolated.Parts)
            {
                if (part is IInterpolationOperation interpolation)
                {
                    yield return Unwrap(interpolation.Expression);
                }
            }
        }
        else
        {
            yield return op;
        }
    }

    private static IOperation Unwrap(IOperation operation)
    {
        while (operation is IConversionOperation conversion)
        {
            operation = conversion.Operand;
        }

        return operation;
    }

    private static bool IsRawContent(IOperation value, INamedTypeSymbol? hl7Value)
    {
        if (value is IInvocationOperation invocation
            && invocation.TargetMethod.Name is "ToEr7String" or "GetSegmentText" or "ToBytes"
            && invocation.TargetMethod.ContainingNamespace?.ToDisplayString() == "Mender.Hl7.V2")
        {
            return true;
        }

        if (hl7Value is null)
        {
            return false;
        }

        if (SymbolEqualityComparer.Default.Equals(value.Type, hl7Value))
        {
            return true;
        }

        return value is IPropertyReferenceOperation { Property.Name: "Text" or "Raw" } property
            && SymbolEqualityComparer.Default.Equals(property.Property.ContainingType, hl7Value);
    }
}
