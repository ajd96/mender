namespace Mender.Hl7.V2.Transform;

/// <summary>
/// Stable diagnostic codes for transforms. Codes 0001 to 0099 come from compiling or loading a definition;
/// codes 0100 and above come from running one.
/// </summary>
public static class TransformDiagnosticCodes
{
    /// <summary>The definition is not valid JSON.</summary>
    public const string InvalidJson = "HL7V2-XFRM-0001";

    /// <summary>The definition is larger than <see cref="TransformCompilerOptions.MaxDefinitionBytes"/>.</summary>
    public const string DefinitionTooLarge = "HL7V2-XFRM-0002";

    /// <summary>The file is outside every directory in <see cref="TransformCompilerOptions.TrustedDirectories"/>.</summary>
    public const string UntrustedLocation = "HL7V2-XFRM-0003";

    /// <summary>A required property is missing.</summary>
    public const string MissingProperty = "HL7V2-XFRM-0004";

    /// <summary>A property is not part of the schema.</summary>
    public const string UnknownProperty = "HL7V2-XFRM-0005";

    /// <summary>A property has the wrong JSON type or an invalid value.</summary>
    public const string InvalidPropertyValue = "HL7V2-XFRM-0006";

    /// <summary>A step has an unknown kind.</summary>
    public const string UnknownStep = "HL7V2-XFRM-0007";

    /// <summary>A path or segment reference does not parse, or is not allowed where it is used.</summary>
    public const string InvalidPath = "HL7V2-XFRM-0008";

    /// <summary>A <c>when</c> condition does not parse.</summary>
    public const string InvalidPredicate = "HL7V2-XFRM-0009";

    /// <summary>A regular expression is invalid or uses a construct that non-backtracking mode does not support.</summary>
    public const string InvalidRegex = "HL7V2-XFRM-0010";

    /// <summary>A <c>custom</c> step names a step that is not registered.</summary>
    public const string UnknownCustomStep = "HL7V2-XFRM-0011";

    /// <summary>The step kind is planned but not available in this version (<c>map</c> and <c>replace</c>).</summary>
    public const string StepNotAvailable = "HL7V2-XFRM-0012";

    /// <summary><c>forEach</c> steps are nested more deeply than <see cref="TransformCompilerOptions.MaxNesting"/>.</summary>
    public const string NestingTooDeep = "HL7V2-XFRM-0013";

    /// <summary>An edit made by a step was rejected; the message was returned to its state before the transform.</summary>
    public const string StepRejected = "HL7V2-XFRM-0101";

    /// <summary>A step in a strict transform found nothing to change.</summary>
    public const string TargetNotFound = "HL7V2-XFRM-0102";

    /// <summary>The transform ran more operations than its budget allows.</summary>
    public const string OperationBudgetExceeded = "HL7V2-XFRM-0103";

    /// <summary>The transform ran longer than its time budget.</summary>
    public const string TimeBudgetExceeded = "HL7V2-XFRM-0104";

    /// <summary>A regular expression timed out.</summary>
    public const string RegexTimeout = "HL7V2-XFRM-0105";

    /// <summary>A custom step reported a failure.</summary>
    public const string CustomStepFailed = "HL7V2-XFRM-0106";

    /// <summary>The message's version or type is not in the transform's <c>appliesTo</c>; nothing was changed.</summary>
    public const string NotApplicable = "HL7V2-XFRM-0107";
}
