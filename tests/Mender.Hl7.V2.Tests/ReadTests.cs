using Mender.Hl7.Testing;

namespace Mender.Hl7.V2.Tests;

public class ReadTests
{
    [Fact]
    public void Get_reads_fields_repetitions_components_and_sub_components()
    {
        using var m = TestSupport.Adt();
        Assert.Equal("100001^^^HOSP^MR", m.Get("PID-3").Raw);
        Assert.Equal("9990000018", m.Get("PID-3[2].1").Text);
        Assert.Equal("NHS", m.Get("PID-3[2].4").Text);
        Assert.Equal("ALEX", m.Get("PID-5.2").Text);
        Assert.Equal("LOCAL", Hl7V2Parser.Default.Parse("MSH|^~\\&|A\rZZZ|X^Y&LOCAL\r").Value!.Get("ZZZ-1.2.2").Text);
    }

    [Fact]
    public void Get_reads_MSH_with_MSH_1_as_the_field_separator()
    {
        using var m = TestSupport.Adt();
        Assert.Equal("|", m.Get("MSH-1").Raw);
        Assert.Equal(@"^~\&", m.Get("MSH-2").Raw);
        Assert.Equal("SENDAPP", m.Get("MSH-3").Text);
        Assert.Equal("A01", m.Get("MSH-9.2").Text);
        Assert.Equal("ADT^A01^ADT_A01", m.MessageType);
        Assert.Equal("MSG00001", m.ControlId);
    }

    [Fact]
    public void Text_is_unescaped_and_Raw_keeps_escapes()
    {
        using var m = TestSupport.Adt();
        var v = m.Get("OBX-5");
        Assert.Equal(@"Value with \F\ and \S\ escapes", v.Raw);
        Assert.Equal("Value with | and ^ escapes", v.Text);
        Assert.Equal(v.Text, v.ToString());
    }

    [Fact]
    public void Missing_positions_do_not_exist()
    {
        using var m = TestSupport.Adt();
        Assert.False(m.Get("PID-3[3]").Exists);
        Assert.False(m.Get("PID-5.9").Exists);
        Assert.False(m.Get("PID-99").Exists);
        Assert.False(m.Get("ZZZ-1").Exists);
        Assert.False(m.Get("PATIENT[1]/PID-3").Exists);
        Assert.Equal(Hl7ValueState.Empty, m.Get("ZZZ-1").State);
    }

    [Fact]
    public void Value_states_distinguish_present_empty_and_null()
    {
        using var m = TestSupport.Parse("MSH|^~\\&|A|B|C|D|1||ADT^A08|N1|P|2.5.1\rPID|1|\"\"|X||\r");
        Assert.Equal(Hl7ValueState.Present, m.GetState("PID-1"));
        Assert.Equal(Hl7ValueState.Null, m.GetState("PID-2"));
        Assert.Equal(Hl7ValueState.Present, m.GetState("PID-3"));
        Assert.Equal(Hl7ValueState.Empty, m.GetState("PID-4"));
        Assert.True(m.Get("PID-4").Exists);
        Assert.Equal(string.Empty, m.Get("PID-2").Text);
    }

    [Fact]
    public void GetAll_expands_wildcards()
    {
        using var adt = TestSupport.Adt();
        Assert.Equal(new[] { "100001", "9990000018" }, adt.GetAll("PID-3[*].1").Select(v => v.Text));

        using var oru = TestSupport.Parse(SyntheticMessages.OruR01V23);
        Assert.Equal(new[] { "HB", "WBC" }, oru.GetAll("OBX[*]-3.1").Select(v => v.Text));
        Assert.Equal("7.2", oru.Get("OBX[2]-5").Text);
        Assert.Empty(oru.GetAll("PID-4[*]"));
    }

    [Fact]
    public void Segments_are_listed_in_order_and_can_be_found()
    {
        using var m = TestSupport.Adt();
        Assert.Equal(new[] { "MSH", "EVN", "PID", "NK1", "PV1", "OBX", "ZPI" }, m.Segments.Select(s => s.SegmentId));
        Assert.Single(m.FindSegments("PID"));
        Assert.True(m.TryGetSegment("PV1", 1, out var pv1));
        Assert.Equal("WARD1", m.Get(pv1, "3.1").Text);
        Assert.False(m.TryGetSegment("PV1", 2, out _));
    }

    [Fact]
    public void Segment_text_is_available_by_handle()
    {
        using var m = TestSupport.Adt();
        m.TryGetSegment("NK1", 1, out var nk1);
        Assert.Equal("NK1|1|TESTKIN^SAM|PAR", m.GetSegmentText(nk1));
    }

    [Fact]
    public void Disposed_messages_throw()
    {
        var m = TestSupport.Adt();
        m.Dispose();
        Assert.Throws<ObjectDisposedException>(() => m.Get("PID-3"));
        Assert.Equal("Hl7Message (disposed)", m.ToString());
    }

    [Fact]
    public void Clones_keep_working_after_the_source_is_disposed()
    {
        var m = TestSupport.Adt();
        using var clone = m.Clone();
        m.Dispose();
        Assert.Equal("TESTPATIENT", clone.Get("PID-5.1").Text);
    }
}
