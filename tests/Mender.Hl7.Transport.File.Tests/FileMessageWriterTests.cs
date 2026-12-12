using System.Text;
using Mender.Hl7.Testing;
using Mender.Hl7.V2;

namespace Mender.Hl7.Transport.File.Tests;

public sealed class FileMessageWriterTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mender-out-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Writes_one_complete_file_per_call_with_no_temporary_files_left()
    {
        var writer = new FileMessageWriter(new FileWriterOptions { OutboxDirectory = _root });
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;

        var first = await writer.WriteAsync(message, TestContext.Current.CancellationToken);
        var second = await writer.WriteAsync(message, TestContext.Current.CancellationToken);

        Assert.NotEqual(first, second);
        Assert.Equal(2, Directory.GetFiles(_root).Length);
        Assert.Equal(SyntheticMessages.AdtA01V251, System.IO.File.ReadAllText(first));
        Assert.StartsWith("msg-", Path.GetFileName(first), StringComparison.Ordinal);
        Assert.EndsWith(".hl7", first, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Writes_several_messages_to_one_file_that_parses_back()
    {
        var writer = new FileMessageWriter(new FileWriterOptions { OutboxDirectory = _root, FilePrefix = "lab-", FileExtension = ".txt" });
        using var a = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;
        using var b = Hl7V2Parser.Default.Parse(SyntheticMessages.OruR01V23).Value!;

        var path = await writer.WriteAsync([a, b], TestContext.Current.CancellationToken);

        Assert.StartsWith("lab-", Path.GetFileName(path), StringComparison.Ordinal);
        var ids = new List<string>();
        await using var stream = System.IO.File.OpenRead(path);
        await foreach (var parsed in Hl7V2Parser.Default.ParseBatchAsync(stream, cancellationToken: TestContext.Current.CancellationToken))
        {
            using var m = parsed.Value!;
            ids.Add(m.ControlId);
        }

        Assert.Equal(["MSG00001", "LAB00042"], ids);
    }

    [Fact]
    public async Task Uses_the_message_character_set_and_the_configured_terminator()
    {
        var writer = new FileMessageWriter(new FileWriterOptions
        {
            OutboxDirectory = _root,
            WriteOptions = new Er7WriteOptions { SegmentTerminator = "\r\n" },
        });
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;
        message.Set("PID-5.1", "ZOË").EnsureSucceeded();

        var path = await writer.WriteAsync(message, TestContext.Current.CancellationToken);

        var bytes = await System.IO.File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("ZOË", text, StringComparison.Ordinal);
        Assert.Contains("\r\n", text, StringComparison.Ordinal);
        Assert.EndsWith("\r\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_outbox_is_api_misuse()
    {
        Assert.Throws<ArgumentException>(() => new FileMessageWriter(new FileWriterOptions()));
    }

    [Fact]
    public async Task An_empty_message_list_is_api_misuse()
    {
        var writer = new FileMessageWriter(new FileWriterOptions { OutboxDirectory = _root });
        await Assert.ThrowsAsync<ArgumentException>(() => writer.WriteAsync(Array.Empty<IReadOnlyHl7Message>(), TestContext.Current.CancellationToken));
    }
}
