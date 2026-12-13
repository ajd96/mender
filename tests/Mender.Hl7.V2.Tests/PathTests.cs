namespace Mender.Hl7.V2.Tests;

public class PathTests
{
    [Theory]
    [InlineData("PID-3", "PID", 0, 3, 0, 0, 0)]
    [InlineData("PID-3[2].1.2", "PID", 0, 3, 2, 1, 2)]
    [InlineData("OBX[3]-5", "OBX", 3, 5, 0, 0, 0)]
    [InlineData("OBX[*]-5", "OBX", Hl7Path.All, 5, 0, 0, 0)]
    [InlineData("PID-3[*].4.1", "PID", 0, 3, Hl7Path.All, 4, 1)]
    [InlineData("PID-3[+]", "PID", 0, 3, Hl7Path.Append, 0, 0)]
    [InlineData("ZPI-1", "ZPI", 0, 1, 0, 0, 0)]
    public void Parse_reads_every_part(string text, string segment, int occurrence, int field, int repetition, int component, int sub)
    {
        var path = Hl7Path.Parse(text);
        Assert.Equal(segment, path.SegmentId);
        Assert.Equal(occurrence, path.SegmentOccurrence);
        Assert.Equal(field, path.Field);
        Assert.Equal(repetition, path.Repetition);
        Assert.Equal(component, path.Component);
        Assert.Equal(sub, path.SubComponent);
        Assert.Equal(text, path.ToString());
    }

    [Fact]
    public void Parse_reads_group_steps()
    {
        var path = Hl7Path.Parse("PATIENT_RESULT[1]/ORDER_OBSERVATION[2]/OBX[1]-5");
        Assert.Equal(2, path.Groups.Count);
        Assert.Equal(new Hl7PathGroup("ORDER_OBSERVATION", 2), path.Groups[1]);
        Assert.Equal("OBX", path.SegmentId);
        Assert.Equal(1, path.SegmentOccurrence);
    }

    [Theory]
    [InlineData("")]
    [InlineData("PID")]
    [InlineData("pid-3")]
    [InlineData("PIDX-3")]
    [InlineData("PID-0")]
    [InlineData("PID-x")]
    [InlineData("PID-3[0]")]
    [InlineData("PID[+]-3")]
    [InlineData("PID-3.0")]
    [InlineData("MSH-2.1")]
    [InlineData("PID-3[")]
    public void TryParse_rejects_invalid_paths(string text)
    {
        Assert.False(Hl7Path.TryParse(text, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Implicit_conversion_throws_FormatException_for_invalid_text()
    {
        Assert.Throws<FormatException>(() =>
        {
            Hl7Path path = "not a path";
            return path;
        });
    }

    [Theory]
    [InlineData("ORDER[*]/OBX-5")]
    [InlineData("A[*]/PID-3")]
    public void Group_steps_take_no_wildcard(string text)
    {
        // Found by the path fuzz target on 2026-12-13: a group [*] was written back as [-1].
        Assert.False(Hl7Path.TryParse(text, out _, out var error));
        Assert.Contains("group", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ORDER_OBSERVATION[2]/OBSERVATION/OBX[*]-5[1].2.3")]
    [InlineData("PATIENT/PID[3]-3[+]")]
    public void Paths_round_trip_through_text(string text)
    {
        var path = Hl7Path.Parse(text);
        Assert.Equal(path, Hl7Path.Parse(path.ToString()));
    }

    [Fact]
    public void ParseRelative_prefixes_segment()
    {
        Assert.Equal("ZPI-3[2].1", Hl7Path.ParseRelative("ZPI", "3[2].1").ToString());
    }

    [Fact]
    public void Paths_compare_by_value()
    {
        Assert.Equal(Hl7Path.Parse("PID-3"), Hl7Path.Create("PID", 3));
    }
}
