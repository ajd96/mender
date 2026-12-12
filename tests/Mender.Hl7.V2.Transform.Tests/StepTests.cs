using Mender.Hl7.Testing;
using static Mender.Hl7.V2.Transform.Tests.TestSupport;

namespace Mender.Hl7.V2.Transform.Tests;

public class StepTests
{
    [Fact]
    public void Set_writes_plain_text_escaped_and_leaves_other_segments_untouched()
    {
        using var message = Adt();
        var result = Steps("""{"set":{"path":"PID-5.1","value":"SMITH|JR"}}""").Apply(message, TestContext.Current.CancellationToken);

        Assert.Equal(TransformOutcome.Applied, result.Outcome);
        Assert.Equal(@"SMITH\F\JR", message.Get("PID-5.1").Raw);
        Hl7Assert.UntouchedSegmentsIdentical(SyntheticMessages.AdtA01V251, message.ToEr7String(), "PID");
        var change = Assert.Single(result.Changes);
        Assert.Equal(Hl7ChangeKind.Set, change.Kind);
        Assert.Equal("test/steps[0].set", change.Step);
    }

    [Fact]
    public void Set_raw_keeps_lower_level_separators()
    {
        using var message = Adt();
        Steps("""{"set":{"path":"PID-5","value":"NEW^NAME","raw":true}}""").Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal("NEW", message.Get("PID-5.1").Text);
        Assert.Equal("NAME", message.Get("PID-5.2").Text);
    }

    [Fact]
    public void Set_with_append_adds_a_repetition()
    {
        using var message = Adt();
        Steps("""{"set":{"path":"PID-3[+].1","value":"X1"}}""").Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal("X1", message.Get("PID-3[3].1").Text);
    }

    [Fact]
    public void Wildcard_segment_paths_write_every_occurrence_and_when_sees_the_current_one()
    {
        using var message = Oru();
        var result = Steps("""{"set":{"path":"OBX[*]-5","value":"999","when":"OBX-3.1 == 'WBC'"}}""").Apply(message, TestContext.Current.CancellationToken);

        Assert.Equal("135", message.Get("OBX[1]-5").Text);
        Assert.Equal("999", message.Get("OBX[2]-5").Text);
        Assert.Single(result.Changes);
        Assert.Equal("OBX", result.Changes[0].Path[..3]);
    }

    [Fact]
    public void Wildcard_repetition_paths_write_every_repetition_and_when_sees_the_current_one()
    {
        using var message = Adt();
        Steps("""{"set":{"path":"PID-3[*].4.1","value":"NHSE","when":"PID-3.5 == 'NH'"}}""").Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal("HOSP", message.Get("PID-3[1].4.1").Text);
        Assert.Equal("NHSE", message.Get("PID-3[2].4.1").Text);
    }

    [Fact]
    public void Clear_and_null_write_empty_and_hl7_null()
    {
        using var message = Adt();
        Steps("""{"clear":{"path":"PID-8"}},{"null":{"path":"PID-13"}}""").Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal(Hl7ValueState.Empty, message.GetState("PID-8"));
        Assert.Equal(Hl7ValueState.Null, message.GetState("PID-13"));
        Assert.Equal([Hl7ChangeKind.Clear, Hl7ChangeKind.Null], message.Changes.Select(c => c.Kind));
    }

    [Fact]
    public void Copy_copies_the_er7_text_and_keeps_the_source()
    {
        using var message = Adt();
        Steps("""{"copy":{"from":"PID-3[1].1","to":"PID-2.1","when":"not exists PID-2.1"}}""").Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal("100001", message.Get("PID-2.1").Text);
        Assert.Equal("100001", message.Get("PID-3[1].1").Text);
    }

    [Fact]
    public void Copy_keeps_escapes_and_composite_structure()
    {
        using var message = Adt();
        Steps("""{"copy":{"from":"OBX-5","to":"NTE-3"}}""").Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal(Hl7ValueState.Empty, message.GetState("NTE-3")); // no NTE segment: nothing to copy to

        using var other = Adt();
        Steps("""{"copy":{"from":"PID-5","to":"NK1-2"}}""").Apply(other, TestContext.Current.CancellationToken);
        Assert.Equal("TESTPATIENT", other.Get("NK1-2.1").Text);
        Assert.Equal("ALEX", other.Get("NK1-2.2").Text);
    }

    [Fact]
    public void Copy_of_null_and_empty_keeps_the_state()
    {
        using var message = Adt();
        message.SetNull("PID-13").EnsureSucceeded();
        Steps("""{"copy":{"from":"PID-13","to":"PID-14"}},{"copy":{"from":"PID-2","to":"PID-8"}}""").Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal(Hl7ValueState.Null, message.GetState("PID-14"));
        Assert.Equal(Hl7ValueState.Empty, message.GetState("PID-8"));
    }

    [Fact]
    public void Move_copies_then_clears_the_source()
    {
        using var message = Adt();
        Steps("""{"move":{"from":"ZPI-2","to":"PID-2"}}""").Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal("LOCAL-EXTENSION", message.Get("PID-2").Text);
        Assert.Equal(Hl7ValueState.Empty, message.GetState("ZPI-2"));
    }

    [Fact]
    public void Copy_with_when_false_does_nothing()
    {
        using var message = Adt();
        var result = Steps("""{"copy":{"from":"PID-3[1].1","to":"PID-2.1","when":"exists PID-2.1"}}""").Apply(message, TestContext.Current.CancellationToken);
        Assert.Empty(result.Changes);
        Assert.False(message.IsModified);
    }

    [Fact]
    public void Add_appends_a_segment_with_fields()
    {
        using var message = Adt();
        Steps("""{"add":{"segment":"ZAB","fields":{"1":"A","3.2":"LOCAL|X"}}}""").Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal("ZAB", message.Segments[^1].SegmentId);
        Assert.Equal("A", message.Get("ZAB-1").Text);
        Assert.Equal("LOCAL|X", message.Get("ZAB-3.2").Text);
    }

    [Fact]
    public void Add_places_a_segment_after_or_before_an_anchor()
    {
        using var message = Oru();
        Steps("""{"add":{"segment":"NTE","after":"OBX[*]","fields":{"3":"last"}}},{"add":{"segment":"NTE","before":"OBX","fields":{"3":"first"}}}""").Apply(message, TestContext.Current.CancellationToken);
        var ids = message.Segments.Select(s => s.SegmentId).ToList();
        Assert.Equal(["MSH", "PID", "OBR", "NTE", "OBX", "OBX", "NTE"], ids);
        Assert.Equal("first", message.Get("NTE[1]-3").Text);
        Assert.Equal("last", message.Get("NTE[2]-3").Text);
    }

    [Fact]
    public void Add_with_a_missing_anchor_is_skipped_when_lenient()
    {
        using var message = Adt();
        var result = Steps("""{"add":{"segment":"ZAB","after":"OBR"}}""").Apply(message, TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded);
        Assert.False(message.IsModified);
    }

    [Fact]
    public void Remove_removes_every_occurrence_or_one()
    {
        using var all = Oru();
        Steps("""{"remove":{"segment":"OBX"}}""").Apply(all, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(all.Segments, s => s.SegmentId == "OBX");

        using var one = Oru();
        Steps("""{"remove":{"segment":"OBX[2]"}}""").Apply(one, TestContext.Current.CancellationToken);
        Assert.Single(one.FindSegments("OBX"));
        Assert.Equal("HB", one.Get("OBX-3.1").Text);
    }

    [Fact]
    public void Remove_with_when_tests_each_occurrence()
    {
        using var message = Oru();
        Steps("""{"remove":{"segment":"OBX","when":"OBX-3.1 == 'HB'"}}""").Apply(message, TestContext.Current.CancellationToken);
        var obx = Assert.Single(message.FindSegments("OBX"));
        Assert.Equal("WBC", message.Get(obx, "3.1").Text);
    }

    [Fact]
    public void MoveSegment_moves_segments_after_an_anchor_in_order()
    {
        using var message = Oru();
        Steps("""{"moveSegment":{"segment":"OBX","after":"PID"}}""").Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal(["MSH", "PID", "OBX", "OBX", "OBR"], message.Segments.Select(s => s.SegmentId));
        Assert.Equal("HB", message.Get("OBX[1]-3.1").Text);
    }

    [Fact]
    public void ForEach_segment_binds_unindexed_paths_to_the_current_occurrence()
    {
        using var message = Oru();
        Steps("""
            {"forEach":{"segment":"OBX","when":"OBX-2 == 'NM'","steps":[
              {"copy":{"from":"OBX-3.1","to":"OBX-4"}},
              {"set":{"path":"OBX-6.3","value":"UCUM"}}
            ]}}
            """).Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal("HB", message.Get("OBX[1]-4").Text);
        Assert.Equal("WBC", message.Get("OBX[2]-4").Text);
        Assert.Equal("UCUM", message.Get("OBX[2]-6.3").Text);
    }

    [Fact]
    public void ForEach_repetition_binds_unindexed_repetitions_of_that_field()
    {
        using var message = Adt();
        Steps("""
            {"forEach":{"path":"PID-3[*]","steps":[
              {"set":{"path":"PID-3.6","value":"CHECKED","when":"PID-3.5 == 'NH'"}}
            ]}}
            """).Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal(string.Empty, message.Get("PID-3[1].6").Text);
        Assert.Equal("CHECKED", message.Get("PID-3[2].6").Text);
    }

    [Fact]
    public void ForEach_can_remove_the_current_segment()
    {
        using var message = Oru();
        Steps("""
            {"forEach":{"segment":"OBX","steps":[
              {"remove":{"segment":"OBX","when":"OBX-5 == '135'"}},
              {"set":{"path":"OBX-11","value":"C"}}
            ]}}
            """).Apply(message, TestContext.Current.CancellationToken);
        var obx = Assert.Single(message.FindSegments("OBX"));
        Assert.Equal("C", message.Get(obx, "11").Text);
    }

    [Fact]
    public void Nested_forEach_sees_both_bindings()
    {
        using var message = Oru();
        message.InsertSegmentAfter(message.FindSegments("OBX")[0], "NTE").Set("3", "first");
        message.AddSegment("NTE").Set("3", "second");
        Steps("""
            {"forEach":{"segment":"OBX","steps":[
              {"forEach":{"segment":"NTE","steps":[ {"copy":{"from":"OBX-3.1","to":"NTE-4"}} ]}}
            ]}}
            """).Apply(message, TestContext.Current.CancellationToken);
        // The inner loop visits every NTE for each OBX, so the last OBX wins.
        Assert.Equal("WBC", message.Get("NTE[1]-4").Text);
        Assert.Equal("WBC", message.Get("NTE[2]-4").Text);
    }

    [Fact]
    public void Custom_steps_run_by_name_and_their_changes_carry_the_step_name()
    {
        var step = new DelegateStep("stamp", m => m.Set("MSH-5", "STAMPED"));
        var compiler = new TransformCompiler(customSteps: [step]);
        var transform = Compile(Definition("""{"custom":{"name":"stamp","when":"MSH-3 == 'SENDAPP'"}}"""), compiler);
        using var message = Adt();
        var result = transform.Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal(1, step.Calls);
        Assert.Equal("STAMPED", message.Get("MSH-5").Text);
        Assert.Equal("stamp", Assert.Single(result.Changes).Step);
    }

    [Fact]
    public void Named_steps_label_their_changes()
    {
        using var message = Adt();
        var result = Steps("""{"set":{"path":"MSH-5","value":"EPR","name":"route-to-epr"}}""").Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal("route-to-epr", Assert.Single(result.Changes).Step);
        Assert.Null(message.ChangeLogOptions.Step);
    }

    [Fact]
    public void Sample_transform_normalises_a_lab_result()
    {
        var transform = SampleCompiler().Compile(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "lab-in-normalise.json"))).Value!;
        using var message = Oru();
        var result = transform.Apply(message, TestContext.Current.CancellationToken);

        Assert.Equal(TransformOutcome.Applied, result.Outcome);
        Assert.Equal("EPR", message.Get("MSH-5").Text);
        Assert.Equal("200002", message.Get("PID-2.1").Text);
        Assert.Equal("PATH-LAB", message.Get("PID-3.4.1").Text);
        Assert.Equal("UCUM", message.Get("OBX[1]-6.3").Text);
        Assert.Equal("UCUM", message.Get("OBX[2]-6.3").Text);
        Assert.Equal("F", message.Get("OBX[1]-11").Text);
    }
}
