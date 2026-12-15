using Mender.Hl7.Testing;

namespace Mender.Hl7.V2.Tests;

public class EditTests
{
    private static readonly string Original = SyntheticMessages.AdtA01V251;

    [Fact]
    public void Set_changes_one_value_and_leaves_everything_else_byte_identical()
    {
        using var m = TestSupport.Adt();
        Assert.True(m.Set("PID-5.1", "SMITH").Succeeded);
        var edited = m.ToEr7String();
        Assert.Equal(Original.Replace("TESTPATIENT^ALEX", "SMITH^ALEX", StringComparison.Ordinal), edited);
        Hl7Assert.UntouchedSegmentsIdentical(Original, edited, "PID");
        Assert.True(m.IsModified);
    }

    [Fact]
    public void Set_escapes_delimiters_in_plain_text()
    {
        using var m = TestSupport.Adt();
        m.Set("PID-5.1", "O'BRIEN|JR^X").EnsureSucceeded();
        Assert.Equal(@"O'BRIEN\F\JR\S\X", m.Get("PID-5.1").Raw);
        Assert.Equal("O'BRIEN|JR^X", m.Get("PID-5.1").Text);
        using var reparsed = TestSupport.Parse(m.ToEr7String());
        Assert.Equal("O'BRIEN|JR^X", reparsed.Get("PID-5.1").Text);
    }

    [Fact]
    public void Literal_null_text_is_rejected_and_the_message_is_unchanged()
    {
        using var m = TestSupport.Adt();
        var result = m.Set("PID-5.1", "\"\"");
        Assert.False(result.Succeeded);
        Assert.Equal(Hl7V2DiagnosticCodes.LiteralNullInSet, result.Diagnostic!.Code);
        Assert.Contains(m.Diagnostics, d => d.Code == Hl7V2DiagnosticCodes.LiteralNullInSet);
        Assert.False(m.IsModified);
        Assert.Equal(Original, m.ToEr7String());
    }

    [Fact]
    public void Literal_null_text_can_be_treated_as_SetNull_by_policy()
    {
        using var m = TestSupport.Adt();
        m.EditPolicy = new EditPolicy { TreatLiteralNullAsSetNull = true };
        m.Set("PID-5.1", "\"\"").EnsureSucceeded();
        Assert.Equal(Hl7ValueState.Null, m.GetState("PID-5.1"));
    }

    [Fact]
    public void SetNull_and_Clear_write_null_and_empty()
    {
        using var m = TestSupport.Adt();
        m.SetNull("PID-7").EnsureSucceeded();
        m.Clear("PID-8").EnsureSucceeded();
        Assert.Equal(Hl7ValueState.Null, m.GetState("PID-7"));
        Assert.Equal(Hl7ValueState.Empty, m.GetState("PID-8"));
        Assert.Contains("|TESTPATIENT^ALEX^J^^MX||\"\"||||1 TEST STREET", m.ToEr7String(), StringComparison.Ordinal);
    }

    [Fact]
    public void Writing_past_the_end_pads_with_empty_positions()
    {
        using var m = TestSupport.Adt();
        m.Set("PID-3[4].1", "X").EnsureSucceeded();
        Assert.Equal("X", m.Get("PID-3[4].1").Text);
        Assert.True(m.Get("PID-3[3]").Exists);
        Assert.Contains("100001^^^HOSP^MR~9990000018^^^NHS^NH~~X|", m.ToEr7String(), StringComparison.Ordinal);

        m.Set("NK1-10", "TEN").EnsureSucceeded();
        Assert.Contains("NK1|1|TESTKIN^SAM|PAR|||||||TEN\r", m.ToEr7String(), StringComparison.Ordinal);
    }

    [Fact]
    public void Strict_policy_rejects_expansion_and_changes_nothing()
    {
        using var m = TestSupport.Adt();
        m.EditPolicy = EditPolicy.Strict;
        var result = m.Set("PID-3[4].1", "X");
        Assert.False(result.Succeeded);
        Assert.Equal(Hl7V2DiagnosticCodes.AutoExpansionDisabled, result.Diagnostic!.Code);
        Assert.False(m.Set("PID-5.7", "X").Succeeded);
        Assert.Equal(Original, m.ToEr7String());
    }

    [Fact]
    public void Trailing_positions_created_by_edits_are_trimmed_again_when_cleared()
    {
        using var m = TestSupport.Adt();
        m.Set("PID-5.7", "X").EnsureSucceeded();
        Assert.Equal("TESTPATIENT^ALEX^J^^MX^^X", m.Get("PID-5").Raw);
        m.Clear("PID-5.7").EnsureSucceeded();
        Assert.Equal("TESTPATIENT^ALEX^J^^MX", m.Get("PID-5").Raw);
        Assert.Equal(Original, m.ToEr7String());
    }

    [Fact]
    public void Repetitions_can_be_appended_inserted_and_removed()
    {
        using var m = TestSupport.Adt();
        m.Set("PID-3[+].1", "NEW").EnsureSucceeded();
        Assert.Equal("NEW", m.Get("PID-3[3].1").Text);

        Assert.Equal(2, m.AppendRepetition("PID-13"));
        Assert.Equal(1, m.AppendRepetition("PID-4"));

        m.InsertRepetition("PID-3", 1).EnsureSucceeded();
        Assert.Equal("100001", m.Get("PID-3[2].1").Text);
        m.RemoveRepetition("PID-3", 1).EnsureSucceeded();
        Assert.Equal("100001", m.Get("PID-3[1].1").Text);

        Assert.False(m.RemoveRepetition("PID-3", 9).Succeeded);
        Assert.False(m.InsertRepetition("PID-3.1", 1).Succeeded);
    }

    [Fact]
    public void Removing_the_only_repetition_empties_the_field()
    {
        using var m = TestSupport.Adt();
        m.RemoveRepetition("PID-7", 1).EnsureSucceeded();
        Assert.Equal(Hl7ValueState.Empty, m.GetState("PID-7"));
    }

    [Fact]
    public void Wildcard_repetition_replaces_the_field_or_writes_every_repetition()
    {
        using var m = TestSupport.Adt();
        m.Set("PID-3[*].4", "X").EnsureSucceeded();
        Assert.Equal(new[] { "X", "X" }, m.GetAll("PID-3[*].4").Select(v => v.Text));

        m.Set("PID-3[*]", "ONLY").EnsureSucceeded();
        Assert.Equal(new[] { "ONLY" }, m.GetAll("PID-3[*]").Select(v => v.Text));

        m.Clear("PID-3[*]").EnsureSucceeded();
        Assert.Empty(m.GetAll("PID-3[*]"));
    }

    [Fact]
    public void Raw_mode_writes_composites_and_rejects_separators_below_the_target_level()
    {
        using var m = TestSupport.Adt();
        m.Set("MSH-9", "ORU^R01^ORU_R01", EscapeMode.Raw).EnsureSucceeded();
        Assert.Equal("R01", m.Get("MSH-9.2").Text);
        Assert.Equal("ORU^R01^ORU_R01", m.MessageType);

        Assert.Equal(Hl7V2DiagnosticCodes.RawValueInvalidAtLevel, m.Set("PID-5.1", "A^B", EscapeMode.Raw).Diagnostic!.Code);
        Assert.False(m.Set("PID-5", "A|B", EscapeMode.Raw).Succeeded);
        Assert.False(m.Set("PID-5.1.1", "A&B", EscapeMode.Raw).Succeeded);
        m.Set("PID-5.1", "A&B", EscapeMode.Raw).EnsureSucceeded();
        Assert.Equal("B", m.Get("PID-5.1.2").Text);
    }

    [Theory]
    [InlineData("MSH-1", Hl7V2DiagnosticCodes.DelimiterFieldNotSettable)]
    [InlineData("MSH-2", Hl7V2DiagnosticCodes.DelimiterFieldNotSettable)]
    [InlineData("ZZZ-1", Hl7V2DiagnosticCodes.SegmentNotFound)]
    [InlineData("OBX[*]-1", Hl7V2DiagnosticCodes.WildcardNotAllowed)]
    [InlineData("PATIENT[1]/PID-3", Hl7V2DiagnosticCodes.GroupPathUnsupported)]
    public void Invalid_targets_are_rejected(string path, string code)
    {
        using var m = TestSupport.Adt();
        var result = m.Set(path, "x");
        Assert.False(result.Succeeded);
        Assert.Equal(code, result.Diagnostic!.Code);
        Assert.Equal(Original, m.ToEr7String());
    }

    [Fact]
    public void Segments_can_be_added_inserted_moved_and_removed()
    {
        using var m = TestSupport.Adt();
        m.AddSegment("ZAB").Set("1", "A").Set("3.2", "LOCAL");
        Assert.EndsWith("ZAB|A||^LOCAL\r", m.ToEr7String(), StringComparison.Ordinal);

        m.TryGetSegment("PID", 1, out var pid);
        m.InsertSegmentAfter(pid, "ZPD").Set("1", "X");
        Assert.Equal(new[] { "MSH", "EVN", "PID", "ZPD", "NK1", "PV1", "OBX", "ZPI", "ZAB" }, m.Segments.Select(s => s.SegmentId));

        m.TryGetSegment("ZPI", 1, out var zpi);
        m.TryGetSegment("MSH", 1, out var msh);
        m.MoveSegment(zpi, msh).EnsureSucceeded();
        Assert.Equal("ZPI", m.Segments[1].SegmentId);

        m.TryGetSegment("NK1", 1, out var nk1);
        m.RemoveSegment(nk1).EnsureSucceeded();
        Assert.Empty(m.FindSegments("NK1"));
        Assert.Throws<Hl7StaleReferenceException>(() => m.Get(nk1, "1"));

        Assert.False(m.RemoveSegment(msh).Succeeded);
        Assert.False(m.MoveSegment(msh, pid).Succeeded);
        Assert.Throws<InvalidOperationException>(() => m.InsertSegmentBefore(msh, "ZZZ"));
        Assert.Throws<ArgumentException>(() => m.AddSegment("MSH"));
        Assert.Throws<ArgumentException>(() => m.AddSegment("bad"));
    }

    [Fact]
    public void RemoveSegments_removes_every_match()
    {
        using var m = TestSupport.Parse(SyntheticMessages.OruR01V23);
        Assert.Equal(2, m.RemoveSegments("OBX"));
        Assert.Equal(0, m.RemoveSegments("MSH"));
        Assert.Equal(3, m.SegmentCount);
    }

    [Fact]
    public void Stale_handles_throw_on_every_use_and_leave_the_message_unchanged()
    {
        using var m = TestSupport.Adt();
        m.TryGetSegment("NK1", 1, out var nk1);
        m.TryGetSegment("PID", 1, out var pid);
        m.RemoveSegment(nk1).EnsureSucceeded();
        var before = m.ToEr7String();

        Assert.False(m.Contains(nk1));
        Assert.Throws<Hl7StaleReferenceException>(() => m.Get(nk1, "1"));
        Assert.Throws<Hl7StaleReferenceException>(() => m.GetSegmentText(nk1));
        Assert.Throws<Hl7StaleReferenceException>(() => m.Set(nk1, "2.1", "X"));
        Assert.Throws<Hl7StaleReferenceException>(() => m.SetNull(nk1, "2"));
        Assert.Throws<Hl7StaleReferenceException>(() => m.Clear(nk1, "2"));
        Assert.Throws<Hl7StaleReferenceException>(() => m.InsertSegmentAfter(nk1, "ZZZ"));
        Assert.Throws<Hl7StaleReferenceException>(() => m.InsertSegmentBefore(nk1, "ZZZ"));
        Assert.Throws<Hl7StaleReferenceException>(() => m.MoveSegment(nk1, pid));
        Assert.Throws<Hl7StaleReferenceException>(() => m.MoveSegment(pid, nk1));
        Assert.Throws<Hl7StaleReferenceException>(() => m.RemoveSegment(nk1));
        Assert.Equal(before, m.ToEr7String());
    }

    [Fact]
    public void Handles_to_added_segments_go_stale_after_RevertAll()
    {
        using var m = TestSupport.Adt();
        var added = m.AddSegment("ZAB").Handle;
        Assert.True(m.Contains(added));
        m.RevertAll();
        Assert.False(m.Contains(added));
        Assert.Throws<Hl7StaleReferenceException>(() => m.Get(added, "1"));
        Assert.Equal(Original, m.ToEr7String());
    }

    [Fact]
    public void Structural_edits_in_a_clone_never_reach_the_source()
    {
        using var m = TestSupport.Adt();
        m.TryGetSegment("NK1", 1, out var nk1);
        m.TryGetSegment("MSH", 1, out var msh);
        using var clone = m.Clone();

        clone.RemoveSegment(nk1).EnsureSucceeded();
        clone.InsertSegmentAfter(msh, "ZCL").Set("1", "CLONE");
        clone.ChangeEncodingCharacters(new EncodingCharacters('!', '@', '#', '$', '%')).EnsureSucceeded();

        Assert.True(m.Contains(nk1));
        Assert.Equal(Original, m.ToEr7String());
        Assert.Throws<Hl7StaleReferenceException>(() => clone.Get(nk1, "1"));

        // And the other way round: source edits never reach the clone.
        using var second = m.Clone();
        m.RemoveSegment(nk1).EnsureSucceeded();
        Assert.True(second.Contains(nk1));
        Assert.Equal(Original, second.ToEr7String());
    }

    [Fact]
    public void Segment_handles_survive_edits_elsewhere()
    {
        using var m = TestSupport.Adt();
        m.TryGetSegment("PV1", 1, out var pv1);
        m.TryGetSegment("MSH", 1, out var msh);
        m.InsertSegmentAfter(msh, "ZAA");
        m.Set(pv1, "3.1", "WARD9").EnsureSucceeded();
        Assert.Equal("WARD9", m.Get("PV1-3.1").Text);
    }

    [Fact]
    public void Clones_are_independent_and_share_segment_identities()
    {
        using var m = TestSupport.Adt();
        m.TryGetSegment("PID", 1, out var pid);
        using var clone = m.Clone();
        clone.Set("PID-5.1", "CLONE").EnsureSucceeded();
        Assert.Equal("TESTPATIENT", m.Get("PID-5.1").Text);
        Assert.Equal("CLONE", clone.Get(pid, "5.1").Text);
        Assert.Equal(Original, m.ToEr7String());
    }

    [Fact]
    public void Frozen_snapshots_ignore_later_edits_and_reject_their_own()
    {
        using var m = TestSupport.Adt();
        var frozen = m.Freeze();
        m.Set("PID-5.1", "AFTER").EnsureSucceeded();
        Assert.Equal("TESTPATIENT", frozen.Get("PID-5.1").Text);
        Assert.Throws<InvalidOperationException>(() => ((Hl7Message)frozen).Set("PID-5.1", "X"));
        using var editable = frozen.Clone();
        editable.Set("PID-5.1", "OK").EnsureSucceeded();
    }

    [Fact]
    public void ChangeEncodingCharacters_re_escapes_every_value()
    {
        using var m = TestSupport.Adt();
        m.ChangeEncodingCharacters(new EncodingCharacters('!', '@', '#', '$', '%')).EnsureSucceeded();
        var text = m.ToEr7String();
        Assert.StartsWith("MSH!@#$%!SENDAPP!SENDFAC!", text, StringComparison.Ordinal);
        Assert.Equal("TESTPATIENT", m.Get("PID-5.1").Text);
        // | and ^ are no longer delimiters, so the old \F\ and \S\ escapes become literal text and the value is unchanged.
        Assert.Equal("Value with | and ^ escapes", m.Get("OBX-5").Raw);
        Assert.Equal("Value with | and ^ escapes", m.Get("OBX-5").Text);

        using var reparsed = TestSupport.Parse(text);
        using var original = TestSupport.Adt();
        foreach (var path in new[] { "PID-3[2].1", "PID-5.2", "PID-11.3", "OBX-5", "PV1-3.2", "MSH-9.3", "ZPI-2" })
        {
            Assert.Equal(original.Get(path).Text, reparsed.Get(path).Text);
        }

        Assert.False(m.ChangeEncodingCharacters(new EncodingCharacters('|', '|', '~', '\\', '&')).Succeeded);
    }

    [Fact]
    public void ChangeVersion_updates_MSH_12_and_Version()
    {
        using var m = TestSupport.Adt();
        m.ChangeVersion(Hl7Version.V26).EnsureSucceeded();
        Assert.Equal(Hl7Version.V26, m.Version);
        Assert.Equal("2.6", m.Get("MSH-12.1").Text);
    }

    [Fact]
    public void RevertAll_restores_the_message_as_parsed()
    {
        using var m = TestSupport.Adt();
        m.Set("PID-5.1", "X");
        m.AddSegment("ZZZ");
        m.ChangeEncodingCharacters(new EncodingCharacters('!', '@', '#', '$', '%'));
        m.RevertAll();
        Assert.False(m.IsModified);
        Assert.Empty(m.Changes);
        Assert.Equal(Original, m.ToEr7String());
    }

    [Fact]
    public void Change_log_records_paths_and_kinds_without_values()
    {
        using var m = TestSupport.Adt();
        m.Set("PID-5.1", "SMITH");
        m.SetNull("PID-7");
        m.AddSegment("ZAB");
        Assert.Equal(
            new[] { (Hl7ChangeKind.Set, "PID-5.1"), (Hl7ChangeKind.Null, "PID-7"), (Hl7ChangeKind.InsertSegment, "ZAB") },
            m.Changes.Select(c => (c.Kind, c.Path)).ToArray());
        Assert.All(m.Changes, c => Assert.Null(c.RedactedValue));
    }

    [Fact]
    public void Change_log_can_capture_redacted_values()
    {
        using var m = TestSupport.Adt();
        m.ChangeLogOptions = new ChangeLogOptions { CaptureValues = true, Step = "test-step" };
        m.Set("PID-5.1", "SMITH");
        var change = Assert.Single(m.Changes);
        Assert.Equal("[REDACTED:5]", change.RedactedValue);
        Assert.Equal("test-step", change.Step);
    }

    [Fact]
    public void OriginalHeader_keeps_MSH_as_received()
    {
        using var m = TestSupport.Adt();
        m.Set("MSH-10", "CHANGED").EnsureSucceeded();
        m.Set("MSH-3", "OTHER").EnsureSucceeded();
        Assert.Equal("CHANGED", m.ControlId);
        Assert.Equal("MSG00001", m.OriginalHeader.ControlId);
        Assert.Equal("SENDAPP", m.OriginalHeader.Get("MSH-3").Text);
    }

    [Fact]
    public void Random_edit_sequences_read_back_and_never_touch_other_segments()
    {
        string[] paths = ["PID-5.1", "PID-5.2", "PID-3[2].1", "PID-11.3", "PV1-3.2", "NK1-2.1", "EVN-2", "ZPI-2", "PID-13", "OBX-5"];
        const string alphabet = "abcXYZ 019|^~\\&\r\n.é€";
        var random = new Random(4242);
        for (var run = 0; run < 50; run++)
        {
            using var m = TestSupport.Adt();
            var expected = new Dictionary<string, string>();
            for (var step = 0; step < 20; step++)
            {
                var path = paths[random.Next(paths.Length)];
                var chars = new char[random.Next(0, 12)];
                for (var i = 0; i < chars.Length; i++)
                {
                    chars[i] = alphabet[random.Next(alphabet.Length)];
                }

                var value = new string(chars);
                m.Set(path, value).EnsureSucceeded();
                expected[path] = value;
            }

            var text = m.ToEr7String();
            using var reparsed = TestSupport.Parse(text);
            foreach (var (path, value) in expected)
            {
                Assert.Equal(value, reparsed.Get(path).Text);
            }

            Hl7Assert.UntouchedSegmentsIdentical(Original, text, "PID", "PV1", "NK1", "EVN", "ZPI", "OBX");
        }
    }

    [Theory]
    [InlineData("PID-3.9999996")]
    [InlineData("PID-3.1.101")]
    [InlineData("PID-3.101")]
    [InlineData("PID-1001")]
    [InlineData("ZPI-5000000")]
    public void Positions_past_the_limits_are_rejected_without_building_them(string path)
    {
        using var m = TestSupport.Adt();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = m.Set(path, "X");
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.False(result.Succeeded);
        Assert.Equal(Hl7V2DiagnosticCodes.PositionOutOfRange, result.Diagnostic!.Code);
        Assert.False(m.IsModified);
        Assert.Equal(Original, m.ToEr7String());
        Assert.True(allocated < 64 * 1024, $"allocated {allocated} bytes");
    }

    [Fact]
    public void A_repetition_past_the_limit_is_rejected_without_building_it()
    {
        using var m = TestSupport.Adt();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = m.Set("PID-3[999999].1", "X");
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.False(result.Succeeded);
        Assert.Equal(Hl7V2DiagnosticCodes.TooManyRepetitions, result.Diagnostic!.Code);
        Assert.Equal(Original, m.ToEr7String());
        Assert.True(allocated < 64 * 1024, $"allocated {allocated} bytes");
    }

    [Fact]
    public void Positions_at_the_limits_are_allowed_and_the_limits_can_be_raised()
    {
        using var m = TestSupport.Adt();
        Assert.True(m.Set("PID-3.100", "X").Succeeded);
        Assert.True(m.Set("PID-3.1.100", "Y").Succeeded);
        Assert.Equal("X", m.Get("PID-3.100").Text);

        var options = new Hl7ParseOptions { Limits = new ParserLimits { MaxComponents = 200, MaxFieldsPerSegment = 2000 } };
        using var wide = Hl7V2Parser.Default.Parse(Original, options).Value!;
        Assert.True(wide.Set("PID-3.150", "Z").Succeeded);
        Assert.True(wide.Set("ZPI-1500", "W").Succeeded);
    }
}
