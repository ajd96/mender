using System.Collections.Concurrent;
using Mender.Hl7.Testing;
using Mender.Hl7.V2;
using Microsoft.Extensions.Logging;

namespace Mender.Hl7.Transport.File.Tests;

public sealed class FailureAndLoggingTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mender-fail-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Inbox => Path.Combine(_root, "in");

    private string Archive => Path.Combine(_root, "archive");

    private FileListenerOptions Options(Action<FileListenerOptions>? configure = null)
    {
        var options = new FileListenerOptions
        {
            InboxDirectory = Inbox,
            ArchiveDirectory = Archive,
            ErrorDirectory = Path.Combine(_root, "error"),
            StableFor = TimeSpan.Zero,
            PollInterval = TimeSpan.FromMilliseconds(100),
        };
        configure?.Invoke(options);
        return options;
    }

    [Fact]
    public async Task Logs_never_contain_file_names_or_message_values()
    {
        var logger = new CapturingLogger();
        var handler = new RecordingHandler(m => m.ControlId == "LAB00042" ? throw new InvalidOperationException("bug") : HandlerResult.Accept());
        await using var listener = new FileListener(Options(), handler, logger);
        System.IO.File.WriteAllText(Path.Combine(Inbox, "patient-100001.hl7"), SyntheticMessages.AdtA01V251);
        System.IO.File.WriteAllText(Path.Combine(Inbox, "patient-200002.hl7"), SyntheticMessages.OruR01V23);

        await listener.ProcessPendingAsync(Ct);

        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Information && e.Text.Contains("1 of 1 messages accepted", StringComparison.Ordinal));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error && e.Text.Contains("handler failed", StringComparison.Ordinal));
        Assert.All(logger.Entries, e =>
        {
            Assert.DoesNotContain("patient-", e.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("100001", e.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("TESTPATIENT", e.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("SAMPLE", e.Text, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task A_file_that_cannot_be_moved_stays_in_the_inbox_and_is_retried()
    {
        var logger = new CapturingLogger();
        var handler = new RecordingHandler();
        await using var listener = new FileListener(Options(), handler, logger);
        System.IO.File.WriteAllText(Path.Combine(Inbox, "a.hl7"), SyntheticMessages.AdtA01V251);

        // Replace the archive directory with a file, so the move fails.
        Directory.Delete(Archive);
        System.IO.File.WriteAllText(Archive, "blocker");
        Assert.Empty(await listener.ProcessPendingAsync(Ct));
        Assert.True(System.IO.File.Exists(Path.Combine(Inbox, "a.hl7")));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Text.Contains("could not be read or moved", StringComparison.Ordinal));

        System.IO.File.Delete(Archive);
        Directory.CreateDirectory(Archive);
        var receipt = Assert.Single(await listener.ProcessPendingAsync(Ct));
        Assert.Equal(FileOutcome.Completed, receipt.Outcome);
    }

    [Fact]
    public async Task RunAsync_survives_a_missing_inbox_and_resumes()
    {
        var logger = new CapturingLogger();
        var handler = new RecordingHandler();
        await using var listener = new FileListener(Options(o => o.UseWatcher = false), handler, logger);
        Directory.Delete(Inbox);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var run = listener.RunAsync(cts.Token);

        await WaitUntilAsync(() => logger.Entries.Any(e => e.Text.Contains("scan failed", StringComparison.Ordinal)));
        Directory.CreateDirectory(Inbox);
        System.IO.File.WriteAllText(Path.Combine(Inbox, "a.hl7"), SyntheticMessages.AdtA01V251);
        await handler.WaitForAsync(1, TimeSpan.FromSeconds(10));
        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.Contains(logger.Entries, e => e.Text.Contains("started", StringComparison.Ordinal));
        Assert.Contains(logger.Entries, e => e.Text.Contains("stopped", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_waits_for_a_growing_file_to_settle()
    {
        var handler = new RecordingHandler();
        await using var listener = new FileListener(Options(o =>
        {
            o.StableFor = TimeSpan.FromMilliseconds(300);
            o.PollInterval = TimeSpan.FromSeconds(5);
        }), handler);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var run = listener.RunAsync(cts.Token);

        System.IO.File.WriteAllText(Path.Combine(Inbox, "a.hl7"), SyntheticMessages.AdtA01V251);

        // The poll interval is long, so this only passes if the listener rechecks pending files after StableFor.
        await handler.WaitForAsync(1, TimeSpan.FromSeconds(4));
        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task Custom_acks_from_the_handler_are_written_as_given()
    {
        var acks = Path.Combine(_root, "ack");
        using var custom = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA08V21).Value!;
        var handler = new RecordingHandler(_ => HandlerResult.WithAck(custom));
        await using var listener = new FileListener(Options(o => o.AckDirectory = acks), handler);
        System.IO.File.WriteAllText(Path.Combine(Inbox, "a.hl7"), SyntheticMessages.AdtA01V251);

        await listener.ProcessPendingAsync(Ct);

        Assert.Equal(SyntheticMessages.AdtA08V21, System.IO.File.ReadAllText(Path.Combine(acks, "a.ack.hl7")));
    }

    [Fact]
    public async Task No_ack_file_is_written_when_the_message_asks_for_none()
    {
        var acks = Path.Combine(_root, "ack");
        await using var listener = new FileListener(Options(o => o.AckDirectory = acks), new RecordingHandler());

        // MSH-15 = NE and MSH-16 = NE: enhanced mode, never acknowledge.
        var noAck = SyntheticMessages.AdtA01V251.Replace("|AL|NE|", "|NE|NE|", StringComparison.Ordinal);
        System.IO.File.WriteAllText(Path.Combine(Inbox, "a.hl7"), noAck);

        var receipt = Assert.Single(await listener.ProcessPendingAsync(Ct));

        Assert.Equal(FileOutcome.Completed, receipt.Outcome);
        Assert.Empty(Directory.GetFiles(acks));
    }

    [Fact]
    public void Listener_and_writer_summaries_hold_no_paths()
    {
        var listener = new FileListener(Options(o => o.Name = "drop"), new RecordingHandler());
        Assert.Equal("FileListener drop", listener.ToString());
        Assert.Equal("drop", listener.Name);
        Assert.Equal("FileMessageWriter", new FileMessageWriter(new FileWriterOptions { OutboxDirectory = Path.Combine(_root, "out") }).ToString());
    }

    [Fact]
    public async Task A_failed_atomic_write_leaves_no_temporary_file()
    {
        var outbox = Path.Combine(_root, "out");
        var writer = new FileMessageWriter(new FileWriterOptions { OutboxDirectory = outbox });
        using var message = Hl7V2Parser.Default.Parse(SyntheticMessages.AdtA01V251).Value!;
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer.WriteAsync(message, cancelled.Token));

        Assert.Empty(Directory.GetFiles(outbox));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the condition.");
            await Task.Delay(20, Ct);
        }
    }
}

internal sealed class CapturingLogger : ILogger<FileListener>
{
    private readonly ConcurrentQueue<(LogLevel Level, string Text)> _entries = new();

    public IReadOnlyList<(LogLevel Level, string Text)> Entries => [.. _entries];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        _entries.Enqueue((logLevel, formatter(state, exception)));
}
