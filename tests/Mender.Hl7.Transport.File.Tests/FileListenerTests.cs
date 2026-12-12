using System.Collections.Concurrent;
using System.Text;
using Mender.Hl7.Testing;
using Mender.Hl7.V2;

namespace Mender.Hl7.Transport.File.Tests;

public sealed class FileListenerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mender-file-").FullName;
    private readonly ManualTimeProvider _clock = new();

    public FileListenerTests()
    {
        Inbox = Path.Combine(_root, "in");
        Archive = Path.Combine(_root, "archive");
        Errors = Path.Combine(_root, "error");
        Acks = Path.Combine(_root, "ack");
    }

    private string Inbox { get; }

    private string Archive { get; }

    private string Errors { get; }

    private string Acks { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task A_dropped_file_is_handled_and_archived_byte_for_byte()
    {
        var handler = new RecordingHandler();
        await using var listener = Listener(handler);
        Drop("adt.hl7", SyntheticMessages.AdtA01V251);

        var receipts = await listener.ProcessPendingAsync(Ct);

        var receipt = Assert.Single(receipts);
        Assert.Equal(FileOutcome.Completed, receipt.Outcome);
        Assert.Equal((1, 1), (receipt.Messages, receipt.Accepted));
        Assert.Equal(["MSG00001"], handler.ControlIds);
        Assert.Empty(Directory.GetFiles(Inbox));
        Assert.Equal(Path.Combine(Archive, "adt.hl7"), receipt.FinalPath);
        Assert.Equal(SyntheticMessages.AdtA01V251, System.IO.File.ReadAllText(receipt.FinalPath!));
    }

    [Fact]
    public async Task Every_message_in_a_batch_file_is_handled()
    {
        var handler = new RecordingHandler();
        await using var listener = Listener(handler);
        Drop("batch.hl7", SyntheticMessages.BatchFile);

        var receipt = Assert.Single(await listener.ProcessPendingAsync(Ct));

        Assert.Equal(["B0001", "B0002"], handler.ControlIds);
        Assert.Equal(FileOutcome.Completed, receipt.Outcome);
        Assert.Equal(2, receipt.Messages);
    }

    [Fact]
    public async Task Files_are_processed_in_name_order()
    {
        var handler = new RecordingHandler();
        await using var listener = Listener(handler);
        Drop("b.hl7", SyntheticMessages.OruR01V23);
        Drop("a.hl7", SyntheticMessages.AdtA01V251);

        await listener.ProcessPendingAsync(Ct);

        Assert.Equal(["MSG00001", "LAB00042"], handler.ControlIds);
    }

    [Fact]
    public async Task Ack_files_carry_one_ack_per_message()
    {
        var handler = new RecordingHandler();
        await using var listener = Listener(handler, o => o.AckDirectory = Acks);
        Drop("batch.hl7", SyntheticMessages.BatchFile);

        await listener.ProcessPendingAsync(Ct);

        var ackFile = Path.Combine(Acks, "batch.ack.hl7");
        var acks = await ParseAllAsync(ackFile);
        Assert.Equal(["B0001", "B0002"], acks.Select(a => a.Get("MSA-2").Text));
        Assert.All(acks, a => Assert.Equal("AA", a.Get("MSA-1").Text));
        Assert.DoesNotContain(Directory.GetFiles(Acks), f => Path.GetFileName(f).StartsWith('.'));
    }

    [Fact]
    public async Task A_rejected_message_sends_the_file_to_the_error_directory_with_a_report_without_values()
    {
        var handler = new RecordingHandler(m => m.ControlId == "B0002" ? HandlerResult.Reject("Unknown patient.", Hl7ErrorCodes.UnknownKeyIdentifier) : HandlerResult.Accept());
        await using var listener = Listener(handler, o => o.AckDirectory = Acks);
        Drop("batch.hl7", SyntheticMessages.BatchFile);

        var receipt = Assert.Single(await listener.ProcessPendingAsync(Ct));

        Assert.Equal(FileOutcome.Failed, receipt.Outcome);
        Assert.Equal((2, 1), (receipt.Messages, receipt.Accepted));
        Assert.Equal(Path.Combine(Errors, "batch.hl7"), receipt.FinalPath);
        Assert.True(System.IO.File.Exists(receipt.FinalPath));
        Assert.Empty(Directory.GetFiles(Archive));
        var report = System.IO.File.ReadAllText(receipt.FinalPath + ".errors.txt");
        Assert.Contains(FileTransportDiagnosticCodes.MessageNotAccepted, report, StringComparison.Ordinal);
        Assert.Contains("message 2", report, StringComparison.Ordinal);
        Assert.DoesNotContain("BATCH", report, StringComparison.Ordinal);
        Assert.DoesNotContain("700007", report, StringComparison.Ordinal);

        var acks = await ParseAllAsync(Path.Combine(Acks, "batch.ack.hl7"));
        Assert.Equal(["AA", "AR"], acks.Select(a => a.Get("MSA-1").Text));
    }

    [Fact]
    public async Task A_handler_that_throws_fails_the_file_and_the_listener_carries_on()
    {
        var handler = new RecordingHandler(m => m.ControlId == "MSG00001" ? throw new InvalidOperationException("bug") : HandlerResult.Accept());
        await using var listener = Listener(handler);
        Drop("a.hl7", SyntheticMessages.AdtA01V251);
        Drop("b.hl7", SyntheticMessages.OruR01V23);

        var receipts = await listener.ProcessPendingAsync(Ct);

        Assert.Equal([FileOutcome.Failed, FileOutcome.Completed], receipts.Select(r => r.Outcome));
        Assert.Contains(receipts[0].Diagnostics, d => d.Code == FileTransportDiagnosticCodes.HandlerFailed);
    }

    [Fact]
    public async Task An_unparseable_file_is_quarantined_without_calling_the_handler()
    {
        var handler = new RecordingHandler();
        await using var listener = Listener(handler);
        Drop("junk.hl7", "this is not HL7\rat all\r");

        var receipt = Assert.Single(await listener.ProcessPendingAsync(Ct));

        Assert.Equal(FileOutcome.Failed, receipt.Outcome);
        Assert.Empty(handler.ControlIds);
        Assert.True(System.IO.File.Exists(Path.Combine(Errors, "junk.hl7")));
        Assert.True(System.IO.File.Exists(Path.Combine(Errors, "junk.hl7.errors.txt")));
    }

    [Fact]
    public async Task An_empty_file_is_quarantined()
    {
        await using var listener = Listener(new RecordingHandler());
        Drop("empty.hl7", string.Empty);
        var receipt = Assert.Single(await listener.ProcessPendingAsync(Ct));
        Assert.Contains(receipt.Diagnostics, d => d.Code == FileTransportDiagnosticCodes.NoMessages);
    }

    [Fact]
    public async Task An_oversize_file_is_quarantined_unread()
    {
        var handler = new RecordingHandler();
        await using var listener = Listener(handler, o => o.MaxFileBytes = 100);
        Drop("big.hl7", SyntheticMessages.AdtA01V251);

        var receipt = Assert.Single(await listener.ProcessPendingAsync(Ct));

        Assert.Contains(receipt.Diagnostics, d => d.Code == FileTransportDiagnosticCodes.FileTooLarge);
        Assert.Empty(handler.ControlIds);
        Assert.True(System.IO.File.Exists(Path.Combine(Errors, "big.hl7")));
    }

    [Fact]
    public async Task A_file_still_being_written_waits_until_it_is_stable()
    {
        var handler = new RecordingHandler();
        await using var listener = Listener(handler, o => o.StableFor = TimeSpan.FromSeconds(1));
        var path = Drop("slow.hl7", SyntheticMessages.AdtA01V251[..40]);

        Assert.Empty(await listener.ProcessPendingAsync(Ct)); // first sighting

        _clock.Advance(TimeSpan.FromMilliseconds(600));
        System.IO.File.AppendAllText(path, SyntheticMessages.AdtA01V251[40..]);
        Assert.Empty(await listener.ProcessPendingAsync(Ct)); // grew: the clock restarts

        _clock.Advance(TimeSpan.FromMilliseconds(600));
        Assert.Empty(await listener.ProcessPendingAsync(Ct)); // stable, but not for long enough

        _clock.Advance(TimeSpan.FromMilliseconds(600));
        var receipt = Assert.Single(await listener.ProcessPendingAsync(Ct));
        Assert.Equal(FileOutcome.Completed, receipt.Outcome);
        Assert.Equal(["MSG00001"], handler.ControlIds);
    }

    [Theory]
    [InlineData(".hidden.hl7")]
    [InlineData("upload.hl7.tmp")]
    [InlineData("upload.hl7.part")]
    [InlineData("upload.hl7.filepart")]
    public async Task Temporary_and_hidden_files_are_ignored(string name)
    {
        var handler = new RecordingHandler();
        await using var listener = Listener(handler);
        Drop(name, SyntheticMessages.AdtA01V251);

        Assert.Empty(await listener.ProcessPendingAsync(Ct));
        Assert.True(System.IO.File.Exists(Path.Combine(Inbox, name)));
    }

    [Fact]
    public async Task The_search_pattern_limits_which_files_are_read()
    {
        var handler = new RecordingHandler();
        await using var listener = Listener(handler, o => o.SearchPattern = "*.hl7");
        Drop("notes.txt", SyntheticMessages.AdtA01V251);
        Drop("msg.hl7", SyntheticMessages.OruR01V23);

        Assert.Single(await listener.ProcessPendingAsync(Ct));
        Assert.True(System.IO.File.Exists(Path.Combine(Inbox, "notes.txt")));
    }

    [Fact]
    public async Task Archiving_a_name_that_already_exists_keeps_both_files()
    {
        await using var listener = Listener(new RecordingHandler());
        Drop("same.hl7", SyntheticMessages.AdtA01V251);
        await listener.ProcessPendingAsync(Ct);
        Drop("same.hl7", SyntheticMessages.OruR01V23);
        var second = Assert.Single(await listener.ProcessPendingAsync(Ct));

        Assert.Equal(2, Directory.GetFiles(Archive).Length);
        Assert.NotEqual(Path.Combine(Archive, "same.hl7"), second.FinalPath);
        Assert.Equal(SyntheticMessages.OruR01V23, System.IO.File.ReadAllText(second.FinalPath!));
        Assert.Equal(SyntheticMessages.AdtA01V251, System.IO.File.ReadAllText(Path.Combine(Archive, "same.hl7")));
    }

    [Fact]
    public async Task Delete_mode_removes_accepted_files()
    {
        await using var listener = Listener(new RecordingHandler(), o =>
        {
            o.CompletionAction = FileCompletionAction.Delete;
            o.ArchiveDirectory = null;
        });
        Drop("a.hl7", SyntheticMessages.AdtA01V251);

        var receipt = Assert.Single(await listener.ProcessPendingAsync(Ct));

        Assert.Null(receipt.FinalPath);
        Assert.Empty(Directory.GetFiles(Inbox));
    }

    [Fact]
    public async Task At_most_MaxFilesPerScan_files_are_read_per_scan()
    {
        await using var listener = Listener(new RecordingHandler(), o => o.MaxFilesPerScan = 2);
        for (var i = 0; i < 5; i++)
        {
            Drop($"m{i}.hl7", SyntheticMessages.AdtA01V251);
        }

        Assert.Equal(2, (await listener.ProcessPendingAsync(Ct)).Count);
        Assert.Equal(2, (await listener.ProcessPendingAsync(Ct)).Count);
        Assert.Single(await listener.ProcessPendingAsync(Ct));
    }

    [Fact]
    public async Task Cancellation_leaves_the_file_in_the_inbox()
    {
        using var cts = new CancellationTokenSource();
        var handler = new RecordingHandler(_ =>
        {
            cts.Cancel();
            cts.Token.ThrowIfCancellationRequested();
            return HandlerResult.Accept();
        });
        await using var listener = Listener(handler);
        Drop("a.hl7", SyntheticMessages.AdtA01V251);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => listener.ProcessPendingAsync(cts.Token));

        Assert.True(System.IO.File.Exists(Path.Combine(Inbox, "a.hl7")));
        Assert.Empty(Directory.GetFiles(Archive));
        Assert.Empty(Directory.GetFiles(Errors));
    }

    [Fact]
    public async Task The_handler_sees_the_listener_name_and_a_file_id_not_the_file_name()
    {
        var handler = new RecordingHandler();
        await using var listener = Listener(handler, o => o.Name = "lab-drop");
        Drop("patient-100001.hl7", SyntheticMessages.AdtA01V251);

        var receipt = Assert.Single(await listener.ProcessPendingAsync(Ct));

        var context = Assert.Single(handler.Contexts);
        Assert.Equal("lab-drop", context.Listener);
        Assert.Equal(receipt.FileId, context.ConnectionId);
        Assert.DoesNotContain("100001", context.ConnectionId, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_watches_the_inbox_and_stops_when_cancelled()
    {
        var handler = new RecordingHandler();
        await using var listener = new FileListener(Options(o =>
        {
            o.StableFor = TimeSpan.Zero;
            o.PollInterval = TimeSpan.FromMilliseconds(200);
        }), handler);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var run = listener.RunAsync(cts.Token);

        var writer = new FileMessageWriter(new FileWriterOptions { OutboxDirectory = Inbox });
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.OruR01V23).Value!;
        await writer.WriteAsync(message, Ct);

        await handler.WaitForAsync(1, TimeSpan.FromSeconds(10));
        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.Equal(["LAB00042"], handler.ControlIds);
        Assert.Single(Directory.GetFiles(Archive));
    }

    [Fact]
    public async Task RunAsync_polls_when_the_watcher_is_off()
    {
        var handler = new RecordingHandler();
        await using var listener = new FileListener(Options(o =>
        {
            o.StableFor = TimeSpan.Zero;
            o.PollInterval = TimeSpan.FromMilliseconds(100);
            o.UseWatcher = false;
        }), handler);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var run = listener.RunAsync(cts.Token);
        Drop("a.hl7", SyntheticMessages.AdtA01V251);

        await handler.WaitForAsync(1, TimeSpan.FromSeconds(10));
        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal(["MSG00001"], handler.ControlIds);
    }

    [Theory]
    [InlineData("inbox")]
    [InlineData("error")]
    [InlineData("archive")]
    [InlineData("same")]
    public void Invalid_options_are_rejected(string problem)
    {
        var options = Options();
        switch (problem)
        {
            case "inbox":
                options.InboxDirectory = " ";
                break;
            case "error":
                options.ErrorDirectory = string.Empty;
                break;
            case "archive":
                options.ArchiveDirectory = null;
                break;
            default:
                options.ErrorDirectory = Inbox + Path.DirectorySeparatorChar;
                break;
        }

        Assert.Throws<ArgumentException>(() => new FileListener(options, new RecordingHandler()));
    }

    private FileListenerOptions Options(Action<FileListenerOptions>? configure = null)
    {
        var options = new FileListenerOptions
        {
            InboxDirectory = Inbox,
            ArchiveDirectory = Archive,
            ErrorDirectory = Errors,
            StableFor = TimeSpan.Zero,
        };
        configure?.Invoke(options);
        return options;
    }

    private FileListener Listener(RecordingHandler handler, Action<FileListenerOptions>? configure = null) =>
        new(Options(configure), handler, timeProvider: _clock);

    private string Drop(string name, string content)
    {
        Directory.CreateDirectory(Inbox);
        var path = Path.Combine(Inbox, name);
        System.IO.File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    private static async Task<List<Hl7Message>> ParseAllAsync(string path)
    {
        var result = new List<Hl7Message>();
        await using var stream = System.IO.File.OpenRead(path);
        await foreach (var parsed in Hl7V2Parser.Default.ParseBatchAsync(stream, cancellationToken: Ct))
        {
            result.Add(parsed.Value!);
        }

        return result;
    }
}

internal sealed class RecordingHandler(Func<Hl7Message, HandlerResult>? decide = null) : IHl7MessageHandler
{
    private readonly ConcurrentQueue<string> _controlIds = new();
    private readonly ConcurrentQueue<Hl7InboundContext> _contexts = new();
    private readonly SemaphoreSlim _signal = new(0);

    public IReadOnlyList<string> ControlIds => [.. _controlIds];

    public IReadOnlyList<Hl7InboundContext> Contexts => [.. _contexts];

    public ValueTask<HandlerResult> HandleAsync(Hl7InboundContext context, CancellationToken cancellationToken)
    {
        _controlIds.Enqueue(context.Message.ControlId);
        _contexts.Enqueue(context);
        try
        {
            return ValueTask.FromResult(decide?.Invoke(context.Message) ?? HandlerResult.Accept());
        }
        finally
        {
            _signal.Release();
        }
    }

    public async Task WaitForAsync(int count, TimeSpan timeout)
    {
        for (var i = 0; i < count; i++)
        {
            Assert.True(await _signal.WaitAsync(timeout), "The handler was not called in time.");
        }
    }
}

/// <summary>A clock that moves only when told to.</summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private long _ticks = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero).UtcTicks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Read(ref _ticks);

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
}
