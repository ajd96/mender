using Mender.Hl7.Testing;

namespace Mender.Hl7.V2.Ack.Tests;

internal sealed class FixedTimeProvider : TimeProvider
{
    private readonly DateTimeOffset _now;

    public FixedTimeProvider(DateTimeOffset now) => _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

public class AckFactoryTests
{
    private static readonly AckFactory Factory = new(new FixedTimeProvider(new DateTimeOffset(2024, 5, 1, 12, 0, 0, TimeSpan.Zero)));

    private static Hl7Message Parse(string er7) => Hl7V2Parser.Default.Parse(er7).Value!;

    [Fact]
    public void Accept_ACK_swaps_sender_and_receiver_and_echoes_the_control_id()
    {
        using var request = Parse(SyntheticMessages.OruR01V23);
        using var ack = Factory.Create(request, Hl7Outcome.Accept, new AckOptions { ControlId = "ACK1" });

        Assert.Equal("MSH|^~\\&|EPR|HOSP|LAB|LABFAC|20240501120000+0000||ACK^R01|ACK1|P|2.3\rMSA|AA|LAB00042\r", ack.ToEr7String());
    }

    [Theory]
    [InlineData("2.1", "ACK")]
    [InlineData("2.3", "ACK^A01")]
    [InlineData("2.3.1", "ACK^A01^ACK")]
    [InlineData("2.9.1", "ACK^A01^ACK")]
    public void Message_type_follows_the_version(string version, string expected)
    {
        using var request = Parse($"MSH|^~\\&|A|B|C|D|20240101||ADT^A01|X1|P|{version}\rPID|1\r");
        using var ack = Factory.Create(request, Hl7Outcome.Accept);
        Assert.Equal(expected, ack.MessageType);
        Assert.Equal(version, ack.Version.Value);
    }

    [Fact]
    public void Error_ACK_in_v25_and_later_uses_ERR_3_ERR_4_and_ERR_8()
    {
        using var request = Parse(SyntheticMessages.AdtA01V29);
        using var ack = Factory.Create(request, Hl7Outcome.Error, new AckOptions
        {
            ErrorText = "Unknown ward",
            ErrorCode = Hl7ErrorCodes.TableValueNotFound,
            ErrorLocation = Hl7Path.Parse("PV1-3.1"),
        });

        Assert.Equal("AE", ack.Get("MSA-1").Text);
        Assert.Equal("MSG29001", ack.Get("MSA-2").Text);
        Assert.Equal("PV1^1^3^1^1", ack.Get("ERR-2").Raw);
        Assert.Equal("103^Table value not found^HL70357", ack.Get("ERR-3").Raw);
        Assert.Equal("E", ack.Get("ERR-4").Text);
        Assert.Equal("Unknown ward", ack.Get("ERR-8").Text);
        Assert.False(ack.Get("MSA-3").Exists);
    }

    [Fact]
    public void Error_ACK_before_v25_uses_ERR_1_and_MSA_3()
    {
        using var request = Parse(SyntheticMessages.OruR01V23);
        using var ack = Factory.Create(request, Hl7Outcome.Reject, new AckOptions { ErrorText = "Rejected" });

        Assert.Equal("AR", ack.Get("MSA-1").Text);
        Assert.Equal("Rejected", ack.Get("MSA-3").Text);
        Assert.Equal("^^^207&Application internal error&HL70357", ack.Get("ERR-1").Raw);
    }

    [Fact]
    public void Enhanced_mode_commit_ACK_uses_CA()
    {
        using var request = Parse(SyntheticMessages.AdtA01V251);
        Assert.True(AckFactory.IsEnhancedMode(request));
        using var ack = Factory.Create(request, Hl7Outcome.Accept, new AckOptions { Kind = AckKind.Commit });
        Assert.Equal("CA", ack.Get("MSA-1").Text);
        Assert.Equal("UNICODE UTF-8", ack.Get("MSH-18").Text);
    }

    [Theory]
    [InlineData("AL", Hl7Outcome.Accept, true)]
    [InlineData("NE", Hl7Outcome.Accept, false)]
    [InlineData("NE", Hl7Outcome.Error, false)]
    [InlineData("ER", Hl7Outcome.Accept, false)]
    [InlineData("ER", Hl7Outcome.Error, true)]
    [InlineData("SU", Hl7Outcome.Accept, true)]
    [InlineData("SU", Hl7Outcome.Reject, false)]
    public void ShouldSendAck_follows_MSH_15(string acceptAckType, Hl7Outcome outcome, bool expected)
    {
        using var request = Parse($"MSH|^~\\&|A|B|C|D|1||ADT^A01|X1|P|2.5.1|||{acceptAckType}|AL\rPID|1\r");
        Assert.Equal(expected, AckFactory.ShouldSendAck(request, AckKind.Commit, outcome));
    }

    [Fact]
    public void Original_mode_always_sends_an_application_ACK()
    {
        using var request = Parse(SyntheticMessages.OruR01V23);
        Assert.False(AckFactory.IsEnhancedMode(request));
        Assert.True(AckFactory.ShouldSendAck(request, AckKind.Application, Hl7Outcome.Error));
    }

    [Fact]
    public void Edits_to_MSH_never_misdirect_the_ACK()
    {
        using var request = Parse(SyntheticMessages.OruR01V23);
        request.Set("MSH-10", "EDITED").EnsureSucceeded();
        request.Set("MSH-3", "SOMEONE-ELSE").EnsureSucceeded();

        using var ack = Factory.Create(request, Hl7Outcome.Accept);
        Assert.Equal("LAB00042", ack.Get("MSA-2").Text);
        Assert.Equal("LAB", ack.Get("MSH-5").Text);

        using var edited = Factory.Create(request, Hl7Outcome.Accept, new AckOptions { UseEditedHeader = true });
        Assert.Equal("EDITED", edited.Get("MSA-2").Text);
    }

    [Fact]
    public void ACKs_keep_the_request_delimiters()
    {
        using var request = Parse(SyntheticMessages.CustomDelimiters);
        using var ack = Factory.Create(request, Hl7Outcome.Accept);
        Assert.Equal(request.Delimiters, ack.Delimiters);
        Assert.Equal("CUST01", ack.Get("MSA-2").Text);
    }

    [Theory]
    [InlineData(Hl7Outcome.Accept, false, "AA")]
    [InlineData(Hl7Outcome.Error, false, "AE")]
    [InlineData(Hl7Outcome.Reject, false, "AR")]
    [InlineData(Hl7Outcome.Accept, true, "CA")]
    [InlineData(Hl7Outcome.Error, true, "CE")]
    [InlineData(Hl7Outcome.Reject, true, "CR")]
    public void Ack_codes_map_outcomes(Hl7Outcome outcome, bool commit, string code)
    {
        Assert.Equal(code, AckFactory.AckCode(outcome, commit));
    }
}
