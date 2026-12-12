using Mender.Hl7.Testing;

namespace Mender.Hl7.V2.Tests;

public class CheckpointTests
{
    [Fact]
    public void Restore_undoes_value_and_structural_edits_made_after_the_checkpoint()
    {
        using var m = TestSupport.Adt();
        m.Set("PID-5.1", "BEFORE").EnsureSucceeded();
        var before = m.ToEr7String();
        var changeCount = m.Changes.Count;

        var checkpoint = m.CreateCheckpoint();
        m.Set("PID-5.1", "AFTER").EnsureSucceeded();
        m.SetNull("PID-8").EnsureSucceeded();
        Assert.Equal(1, m.RemoveSegments("ZPI"));
        m.AddSegment("ZXX").Set("1", "NEW");
        m.ChangeVersion(Hl7Version.V24).EnsureSucceeded();

        m.RestoreCheckpoint(checkpoint);

        Assert.Equal(before, m.ToEr7String());
        Assert.Equal(changeCount, m.Changes.Count);
        Assert.Equal(Hl7Version.V251, m.Version);
        Assert.Equal("BEFORE", m.Get("PID-5.1").Text);
    }

    [Fact]
    public void Restore_on_an_unedited_message_leaves_it_unmodified()
    {
        using var m = TestSupport.Adt();
        var checkpoint = m.CreateCheckpoint();
        m.Set("PID-5.1", "X").EnsureSucceeded();
        m.ChangeEncodingCharacters(new EncodingCharacters('|', '^', '~', '\\', '&', '#')).EnsureSucceeded();

        m.RestoreCheckpoint(checkpoint);

        Assert.False(m.IsModified);
        Assert.Equal(SyntheticMessages.AdtA01V251, m.ToEr7String());
    }

    [Fact]
    public void Handles_taken_before_the_checkpoint_still_work_after_restore()
    {
        using var m = TestSupport.Adt();
        Assert.True(m.TryGetSegment("ZPI", 1, out var zpi));
        var checkpoint = m.CreateCheckpoint();
        m.RemoveSegment(zpi).EnsureSucceeded();
        Assert.False(m.Contains(zpi));

        m.RestoreCheckpoint(checkpoint);

        Assert.True(m.Contains(zpi));
        Assert.Equal("LOCAL-EXTENSION", m.Get(zpi, "2").Text);
    }

    [Fact]
    public void A_checkpoint_can_be_restored_more_than_once()
    {
        using var m = TestSupport.Adt();
        var checkpoint = m.CreateCheckpoint();
        m.Set("PID-5.1", "ONE").EnsureSucceeded();
        m.RestoreCheckpoint(checkpoint);
        m.Set("PID-5.1", "TWO").EnsureSucceeded();
        m.RestoreCheckpoint(checkpoint);
        Assert.Equal("TESTPATIENT", m.Get("PID-5.1").Text);
    }

    [Fact]
    public void Restoring_another_messages_checkpoint_is_api_misuse()
    {
        using var a = TestSupport.Adt();
        using var b = TestSupport.Adt();
        var checkpoint = a.CreateCheckpoint();
        Assert.Throws<ArgumentException>(() => b.RestoreCheckpoint(checkpoint));
    }

    [Fact]
    public void Frozen_messages_reject_restore()
    {
        using var m = TestSupport.Adt();
        var frozen = (Hl7Message)m.Freeze();
        var checkpoint = frozen.CreateCheckpoint();
        Assert.Throws<InvalidOperationException>(() => frozen.RestoreCheckpoint(checkpoint));
    }
}
