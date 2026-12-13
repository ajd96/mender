namespace Mender.Hl7.V2.Transform;

/// <summary>Options for <see cref="TransformingMessageHandler"/>.</summary>
public sealed class TransformStageOptions
{
    /// <summary>The default text for the ACK's error segment when a transform rejects a message.</summary>
    public const string DefaultRejectionText = "The message was rejected by a transform.";

    /// <summary>
    /// How to acknowledge a message that a transform rejects. Default <see cref="Hl7Outcome.Reject"/> (AR),
    /// because the same message would be rejected again. Use <see cref="Hl7Outcome.Error"/> (AE) to invite a retry.
    /// </summary>
    public Hl7Outcome OnRejected
    {
        get;
        init
        {
            if (value == Hl7Outcome.Accept)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "A rejected message cannot be accepted.");
            }

            field = value;
        }
    } = Hl7Outcome.Reject;

    /// <summary>Text for the ACK's error segment. Fixed text; never values.</summary>
    public string RejectionText { get; init; } = DefaultRejectionText;

    /// <summary>HL7 table 0357 error code for the ACK. Default <c>207</c> (application internal error).</summary>
    public string ErrorCode { get; init; } = Hl7ErrorCodes.ApplicationInternalError;
}

/// <summary>
/// A pipeline stage: runs transforms, in order, on each inbound message before the inner handler sees it.
/// Works with any listener that takes an <see cref="IHl7MessageHandler"/>, such as the MLLP server and the file listener.
/// </summary>
/// <remarks>
/// A transform that does not apply to the message (<see cref="TransformOutcome.NotApplicable"/>) is skipped.
/// A rejected transform leaves the message as it was, the inner handler is not called, and the message is
/// acknowledged as <see cref="TransformStageOptions.OnRejected"/>. ACKs are built from the message's
/// <see cref="Hl7Message.OriginalHeader"/>, so they reach the original sender even when a transform changes MSH.
/// </remarks>
public sealed class TransformingMessageHandler : IHl7MessageHandler
{
    private readonly ITransform[] _transforms;
    private readonly IHl7MessageHandler _inner;
    private readonly TransformStageOptions _options;

    /// <summary>Creates the stage.</summary>
    /// <param name="transforms">The transforms, run in order.</param>
    /// <param name="inner">The handler that receives the transformed message.</param>
    /// <param name="options">How to acknowledge a rejected message.</param>
    public TransformingMessageHandler(IEnumerable<ITransform> transforms, IHl7MessageHandler inner, TransformStageOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(transforms);
        ArgumentNullException.ThrowIfNull(inner);
        _transforms = [.. transforms];
        if (_transforms.Any(t => t is null))
        {
            throw new ArgumentException("Transforms cannot be null.", nameof(transforms));
        }

        _inner = inner;
        _options = options ?? new TransformStageOptions();
    }

    /// <summary>The transforms, in the order they run.</summary>
    public IReadOnlyList<ITransform> Transforms => _transforms;

    /// <inheritdoc />
    public ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (var transform in _transforms)
        {
            var result = transform.Apply(context.Message, cancellationToken);
            if (!result.Succeeded)
            {
                return ValueTask.FromResult(_options.OnRejected == Hl7Outcome.Error
                    ? HandlerResult.Error(_options.RejectionText, _options.ErrorCode)
                    : HandlerResult.Reject(_options.RejectionText, _options.ErrorCode));
            }
        }

        return _inner.HandleAsync(context, cancellationToken);
    }
}
