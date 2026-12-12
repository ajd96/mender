using System.Diagnostics;
using System.Globalization;
using System.Text;
using Mender.Hl7.V2;
using Mender.Hl7.V2.Ack;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Mender.Hl7.Transport.File;

/// <summary>How a file ended up.</summary>
public enum FileOutcome
{
    /// <summary>Every message was accepted; the file was archived or deleted.</summary>
    Completed = 0,

    /// <summary>A message failed to parse or was not accepted, or the file was too large; it was moved to the error directory.</summary>
    Failed = 1,
}

/// <summary>What happened to one input file. The file name is the sender's and is not logged by the listener.</summary>
/// <param name="FileName">The input file's name.</param>
/// <param name="FileId">A short identifier for the file, used in logs instead of its name.</param>
/// <param name="Outcome">Where the file went.</param>
/// <param name="Messages">Messages found in the file, including ones that failed to parse.</param>
/// <param name="Accepted">Messages the handler accepted.</param>
/// <param name="Diagnostics">Problems found, by message: codes and fixed text, never values.</param>
/// <param name="FinalPath">Where the file is now, or null when it was deleted.</param>
public sealed record FileReceipt(
    string FileName,
    string FileId,
    FileOutcome Outcome,
    int Messages,
    int Accepted,
    IReadOnlyList<Hl7Diagnostic> Diagnostics,
    string? FinalPath);

/// <summary>
/// Watches an inbox directory for HL7 v2 files (single messages, concatenated messages or FHS/BHS batches),
/// hands each message to an <see cref="IHl7MessageHandler"/>, optionally writes ACK files, and then archives,
/// deletes or quarantines the file.
/// </summary>
/// <remarks>
/// <para>
/// A file is read only once its size and write time have been stable for <see cref="FileListenerOptions.StableFor"/>,
/// and temporary, partial and hidden files are skipped, so files still being written are left alone. Messages are
/// streamed, so memory use is bounded by the largest message, not the file.
/// </para>
/// <para>
/// When every message is accepted the file is archived (or deleted). Otherwise the whole file moves to the error
/// directory with a <c>.errors.txt</c> file listing each problem by message number and code; messages that were
/// accepted are not undone, and the ACK file records each message's outcome.
/// </para>
/// </remarks>
public sealed class FileListener : IAsyncDisposable
{
    private readonly FileListenerOptions _options;
    private readonly IHl7MessageHandler _handler;
    private readonly IHl7V2Parser _parser;
    private readonly IAckFactory _ackFactory;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Dictionary<string, Observation> _seen = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _wake = new(0);
    private readonly SemaphoreSlim _scanLock = new(1, 1);
    private long _nextFileId;

    /// <summary>Creates a listener. Directories that do not exist are created.</summary>
    /// <exception cref="ArgumentException">The options are invalid.</exception>
    public FileListener(
        FileListenerOptions options,
        IHl7MessageHandler handler,
        ILogger<FileListener>? logger = null,
        IHl7V2Parser? parser = null,
        IAckFactory? ackFactory = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(handler);
        options.Validate();
        _options = options;
        _handler = handler;
        _time = timeProvider ?? TimeProvider.System;
        _parser = parser ?? new Hl7V2Parser(options.ParseOptions);
        _ackFactory = ackFactory ?? new AckFactory(_time);
        _logger = logger ?? (ILogger)NullLogger.Instance;

        Directory.CreateDirectory(options.InboxDirectory);
        Directory.CreateDirectory(options.ErrorDirectory);
        if (options.ArchiveDirectory is { } archive)
        {
            Directory.CreateDirectory(archive);
        }

        if (options.AckDirectory is { } ack)
        {
            Directory.CreateDirectory(ack);
        }
    }

    /// <summary>The listener's name.</summary>
    public string Name => _options.Name;

    /// <summary>
    /// Scans the inbox until cancelled, waking early when the file system watcher sees a change.
    /// Cancelling stops between files; a file being processed when cancellation arrives stays in the inbox.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        FileSystemWatcher? watcher = null;
        if (_options.UseWatcher)
        {
            watcher = TryCreateWatcher();
        }

        FileLog.Started(_logger, Name);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await ProcessPendingAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
#pragma warning disable CA1031 // A failed scan must not stop the listener; it is logged and retried.
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    FileLog.ScanFailed(_logger, ex, Name);
                }

                try
                {
                    // A pending file that is not yet stable needs another look sooner than the poll interval.
                    var wait = _seen.Count > 0 && _options.StableFor < _options.PollInterval ? _options.StableFor + TimeSpan.FromMilliseconds(50) : _options.PollInterval;
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    var delay = Task.Delay(wait, _time, timeout.Token);
                    var woken = _wake.WaitAsync(timeout.Token);
                    await Task.WhenAny(delay, woken).ConfigureAwait(false);
                    await timeout.CancelAsync().ConfigureAwait(false);
                    await Task.WhenAll(Quiet(delay), Quiet(woken)).ConfigureAwait(false);
                    while (_wake.CurrentCount > 0)
                    {
                        await _wake.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
        finally
        {
            watcher?.Dispose();
            FileLog.Stopped(_logger, Name);
        }
    }

    /// <summary>
    /// Scans the inbox once and processes every file that is ready, in name order.
    /// Returns what happened to each processed file.
    /// </summary>
    public async Task<IReadOnlyList<FileReceipt>> ProcessPendingAsync(CancellationToken cancellationToken)
    {
        await _scanLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var receipts = new List<FileReceipt>();
            foreach (var path in ReadyFiles())
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    receipts.Add(await ProcessFileAsync(path, cancellationToken).ConfigureAwait(false));
                }
                catch (IOException ex)
                {
                    FileLog.IoFailed(_logger, ex, Name);
                }
                catch (UnauthorizedAccessException ex)
                {
                    FileLog.IoFailed(_logger, ex, Name);
                }
                finally
                {
                    _seen.Remove(path);
                }
            }

            return receipts;
        }
        finally
        {
            _scanLock.Release();
        }
    }

    /// <summary>Stops the watcher's wake-ups. <see cref="RunAsync"/> stops through its cancellation token.</summary>
    public ValueTask DisposeAsync()
    {
        _wake.Dispose();
        _scanLock.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>A PHI-free summary.</summary>
    public override string ToString() => $"FileListener {Name}";

    private List<string> ReadyFiles()
    {
        var now = _time.GetTimestamp();
        var present = new HashSet<string>(StringComparer.Ordinal);
        var ready = new List<string>();
        var candidates = Directory.GetFiles(_options.InboxDirectory, _options.SearchPattern, SearchOption.TopDirectoryOnly);
        Array.Sort(candidates, StringComparer.Ordinal);
        foreach (var path in candidates)
        {
            if (FilePaths.IsIgnored(Path.GetFileName(path)))
            {
                continue;
            }

            FileInfo info;
            try
            {
                info = new FileInfo(path);
                if (!info.Exists || (info.Attributes & FileAttributes.Hidden) != 0)
                {
                    continue;
                }
            }
            catch (IOException)
            {
                continue;
            }

            present.Add(path);
            var observation = new Observation(info.Length, info.LastWriteTimeUtc, now);
            if (_options.StableFor == TimeSpan.Zero)
            {
                ready.Add(path);
            }
            else if (_seen.TryGetValue(path, out var previous) && previous.SameContent(observation))
            {
                if (_time.GetElapsedTime(previous.Timestamp, now) >= _options.StableFor)
                {
                    ready.Add(path);
                }
            }
            else
            {
                _seen[path] = observation;
            }

            if (ready.Count >= _options.MaxFilesPerScan)
            {
                break;
            }
        }

        foreach (var key in _seen.Keys.ToList())
        {
            if (!present.Contains(key) && ready.Count < _options.MaxFilesPerScan)
            {
                _seen.Remove(key);
            }
        }

        return ready;
    }

    private async Task<FileReceipt> ProcessFileAsync(string path, CancellationToken cancellationToken)
    {
        var fileName = Path.GetFileName(path);
        var fileId = Interlocked.Increment(ref _nextFileId).ToString("x", CultureInfo.InvariantCulture) + "-" +
                     _time.GetUtcNow().ToUnixTimeMilliseconds().ToString("x", CultureInfo.InvariantCulture);
        using var activity = Hl7Telemetry.ActivitySource.StartActivity("hl7.file.receive");
        activity?.SetTag("hl7.listener", Name);

        var diagnostics = new List<Hl7Diagnostic>();
        var messages = 0;
        var accepted = 0;
        var acks = new StringBuilder();

        if (new FileInfo(path).Length > _options.MaxFileBytes)
        {
            diagnostics.Add(Hl7Diagnostic.Error(FileTransportDiagnosticCodes.FileTooLarge, "The file is larger than the configured limit."));
        }
        else
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 16 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await foreach (var parsed in _parser.ParseBatchAsync(stream, _options.ParseOptions, cancellationToken).ConfigureAwait(false))
            {
                messages++;
                var location = "message " + messages.ToString(CultureInfo.InvariantCulture);
                if (!parsed.IsSuccess)
                {
                    foreach (var d in parsed.Diagnostics)
                    {
                        diagnostics.Add(d with { Location = location });
                    }

                    continue;
                }

                using var message = parsed.Value;
                var result = await HandleAsync(message, fileId, location, diagnostics, cancellationToken).ConfigureAwait(false);
                if (result.Outcome == Hl7Outcome.Accept)
                {
                    accepted++;
                }

                if (_options.AckDirectory is not null)
                {
                    AppendAck(acks, message, result);
                }
            }

            if (messages == 0)
            {
                diagnostics.Add(Hl7Diagnostic.Error(FileTransportDiagnosticCodes.NoMessages, "The file holds no HL7 message."));
            }
        }

        if (_options.AckDirectory is { } ackDirectory && acks.Length > 0)
        {
            var ackPath = FilePaths.Unique(ackDirectory, Path.GetFileNameWithoutExtension(fileName) + ".ack.hl7", _time.GetUtcNow());
            await FilePaths.WriteAtomicAsync(ackPath, _options.DefaultEncoding.GetBytes(acks.ToString()), cancellationToken).ConfigureAwait(false);
        }

        var outcome = messages > 0 && accepted == messages && diagnostics.Count == 0 ? FileOutcome.Completed : FileOutcome.Failed;
        string? finalPath;
        if (outcome == FileOutcome.Completed)
        {
            if (_options.CompletionAction == FileCompletionAction.Delete)
            {
                System.IO.File.Delete(path);
                finalPath = null;
            }
            else
            {
                finalPath = FilePaths.Unique(_options.ArchiveDirectory!, fileName, _time.GetUtcNow());
                System.IO.File.Move(path, finalPath);
            }
        }
        else
        {
            finalPath = FilePaths.Unique(_options.ErrorDirectory, fileName, _time.GetUtcNow());
            await FilePaths.WriteAtomicAsync(finalPath + ".errors.txt", Encoding.UTF8.GetBytes(ErrorReport(fileId, messages, accepted, diagnostics)), cancellationToken).ConfigureAwait(false);
            System.IO.File.Move(path, finalPath);
        }

        var tag = outcome == FileOutcome.Completed ? "completed" : "failed";
        Hl7Telemetry.FilesProcessed.Add(1, new KeyValuePair<string, object?>("hl7.listener", Name), new KeyValuePair<string, object?>("hl7.file.outcome", tag));
        activity?.SetTag("hl7.file.outcome", tag);
        activity?.SetTag("hl7.file.messages", messages);
        if (outcome != FileOutcome.Completed)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
        }

        FileLog.Processed(_logger, Name, fileId, accepted, messages, outcome);
        return new FileReceipt(fileName, fileId, outcome, messages, accepted, diagnostics, finalPath);
    }

    private async Task<HandlerResult> HandleAsync(Hl7Message message, string fileId, string location, List<Hl7Diagnostic> diagnostics, CancellationToken cancellationToken)
    {
        HandlerResult result;
        try
        {
            result = await _handler.HandleAsync(new Hl7InboundContext(message, Name, fileId, null), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // A handler failure must become an error outcome, whatever it is.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            FileLog.HandlerFailed(_logger, ex, Name, message.MessageType, fileId);
            diagnostics.Add(Hl7Diagnostic.Error(FileTransportDiagnosticCodes.HandlerFailed, "The handler failed.", location));
            return HandlerResult.Error("Application internal error.");
        }

        if (result.Outcome != Hl7Outcome.Accept)
        {
            // ErrorText comes from the handler and should be PHI-free, but only the code is recorded.
            diagnostics.Add(Hl7Diagnostic.Error(
                FileTransportDiagnosticCodes.MessageNotAccepted,
                result.Outcome == Hl7Outcome.Reject ? "The handler rejected the message (error code " + result.ErrorCode + ")." : "The handler reported an error (error code " + result.ErrorCode + ").",
                location));
        }

        return result;
    }

    private void AppendAck(StringBuilder acks, Hl7Message message, HandlerResult result)
    {
        if (result.CustomAck is { } custom)
        {
            acks.Append(custom.ToEr7String(new Er7WriteOptions { TerminateLastSegment = true }));
            return;
        }

        var kind = AckFactory.IsEnhancedMode(message) ? AckKind.Commit : AckKind.Application;
        if (!AckFactory.ShouldSendAck(message, kind, result.Outcome))
        {
            return;
        }

        using var ack = _ackFactory.Create(message, result.Outcome, new AckOptions
        {
            Kind = kind,
            ErrorText = result.ErrorText,
            ErrorCode = result.ErrorCode,
        });
        acks.Append(ack.ToEr7String(new Er7WriteOptions { TerminateLastSegment = true }));
    }

    private static string ErrorReport(string fileId, int messages, int accepted, List<Hl7Diagnostic> diagnostics)
    {
        var report = new StringBuilder();
        report.Append(CultureInfo.InvariantCulture, $"file {fileId}: {accepted} of {messages} messages accepted\n");
        foreach (var d in diagnostics)
        {
            // Hl7Diagnostic.ToString never includes values.
            report.Append(d.ToString()).Append('\n');
        }

        return report.ToString();
    }

    private FileSystemWatcher? TryCreateWatcher()
    {
        try
        {
            var watcher = new FileSystemWatcher(_options.InboxDirectory, _options.SearchPattern)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            watcher.Created += (_, _) => Wake();
            watcher.Renamed += (_, _) => Wake();
            watcher.Changed += (_, _) => Wake();
            watcher.Error += (_, e) => FileLog.WatcherFailed(_logger, e.GetException(), Name);
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
#pragma warning disable CA1031 // Polling still works without the watcher.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            FileLog.WatcherFailed(_logger, ex, Name);
            return null;
        }
    }

    private void Wake()
    {
        try
        {
            if (_wake.CurrentCount == 0)
            {
                _wake.Release();
            }
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static async Task Quiet(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private readonly record struct Observation(long Length, DateTime LastWriteUtc, long Timestamp)
    {
        public bool SameContent(Observation other) => Length == other.Length && LastWriteUtc == other.LastWriteUtc;
    }
}
