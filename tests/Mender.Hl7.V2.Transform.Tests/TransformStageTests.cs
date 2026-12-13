using Mender.Hl7.Testing;
using static Mender.Hl7.V2.Transform.Tests.TestSupport;

namespace Mender.Hl7.V2.Transform.Tests;

public sealed class TransformStageTests
{
    private sealed class Recorder : IHl7MessageHandler
    {
        public List<string> Seen { get; } = [];

        public ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken cancellationToken)
        {
            Seen.Add(context.Message.ToEr7String());
            return ValueTask.FromResult(HandlerResult.Accept());
        }
    }

    private static Hl7InboundContext Context(Hl7Message message) => new(message, "test", "c1", null);

    [Fact]
    public async Task Transforms_run_in_order_before_the_handler()
    {
        var first = Steps("""{"set":{"path":"MSH-3","value":"ONE"}}""");
        var second = Steps("""{"copy":{"from":"MSH-3","to":"MSH-4"}}""");
        var inner = new Recorder();
        var stage = new TransformingMessageHandler([first, second], inner);
        using var message = Adt();

        var result = await stage.HandleAsync(Context(message), TestContext.Current.CancellationToken);

        Assert.Equal(Hl7Outcome.Accept, result.Outcome);
        using var seen = Parse(Assert.Single(inner.Seen));
        Assert.Equal("ONE", seen.Get("MSH-3").Text);
        Assert.Equal("ONE", seen.Get("MSH-4").Text);
        Assert.Equal(2, stage.Transforms.Count);
    }

    [Fact]
    public async Task A_transform_that_does_not_apply_is_skipped()
    {
        var skipped = Steps("""{"set":{"path":"MSH-3","value":"X"}}""", "\"appliesTo\":{\"messageTypes\":[\"ORU^R01\"]},");
        var inner = new Recorder();
        using var message = Adt();

        var result = await new TransformingMessageHandler([skipped], inner).HandleAsync(Context(message), TestContext.Current.CancellationToken);

        Assert.Equal(Hl7Outcome.Accept, result.Outcome);
        Assert.Equal("SENDAPP", message.Get("MSH-3").Text);
        Assert.Single(inner.Seen);
    }

    [Fact]
    public async Task A_rejected_transform_stops_the_message_with_AR_and_leaves_it_unchanged()
    {
        var rejecting = Steps("""{"set":{"path":"MSH-3","value":"X"}},{"set":{"path":"PID-5.1","value":"\"\""}}""");
        var inner = new Recorder();
        using var message = Adt();
        var before = message.ToEr7String();

        var result = await new TransformingMessageHandler([rejecting], inner).HandleAsync(Context(message), TestContext.Current.CancellationToken);

        Assert.Equal(Hl7Outcome.Reject, result.Outcome);
        Assert.Equal(TransformStageOptions.DefaultRejectionText, result.ErrorText);
        Assert.Equal(Hl7ErrorCodes.ApplicationInternalError, result.ErrorCode);
        Assert.Empty(inner.Seen);
        Assert.Equal(before, message.ToEr7String());
    }

    [Fact]
    public async Task Rejections_can_invite_a_retry_instead()
    {
        var rejecting = Steps("""{"set":{"path":"PID-5.1","value":"\"\""}}""");
        var options = new TransformStageOptions { OnRejected = Hl7Outcome.Error, RejectionText = "Bad input.", ErrorCode = Hl7ErrorCodes.DataTypeError };
        using var message = Adt();

        var result = await new TransformingMessageHandler([rejecting], new Recorder(), options).HandleAsync(Context(message), TestContext.Current.CancellationToken);

        Assert.Equal(Hl7Outcome.Error, result.Outcome);
        Assert.Equal("Bad input.", result.ErrorText);
        Assert.Equal(Hl7ErrorCodes.DataTypeError, result.ErrorCode);
    }

    [Fact]
    public void Invalid_arguments_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TransformStageOptions { OnRejected = Hl7Outcome.Accept });
        Assert.Throws<ArgumentException>(() => new TransformingMessageHandler([null!], new Recorder()));
        Assert.Throws<ArgumentNullException>(() => new TransformingMessageHandler([], null!));
    }

    [Fact]
    public async Task With_no_transforms_the_handler_sees_the_message_as_received()
    {
        var inner = new Recorder();
        using var message = Parse(SyntheticMessages.OruR01V23);

        await new TransformingMessageHandler([], inner).HandleAsync(Context(message), TestContext.Current.CancellationToken);

        Assert.Equal(SyntheticMessages.OruR01V23.TrimEnd('\r'), Assert.Single(inner.Seen).TrimEnd('\r'));
    }
}
