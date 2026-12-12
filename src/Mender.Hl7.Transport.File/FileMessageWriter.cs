using System.Globalization;
using System.Text;
using Mender.Hl7.V2;

namespace Mender.Hl7.Transport.File;

/// <summary>
/// Writes outbound HL7 v2 messages to an outbox directory. Each file is written under a hidden temporary name
/// and renamed when complete, so a receiver never reads a partial file.
/// </summary>
public sealed class FileMessageWriter
{
    private readonly FileWriterOptions _options;
    private readonly TimeProvider _time;
    private long _sequence;

    /// <summary>Creates a writer. The outbox is created if it does not exist.</summary>
    /// <exception cref="ArgumentException">The outbox directory is missing.</exception>
    public FileMessageWriter(FileWriterOptions options, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.OutboxDirectory))
        {
            throw new ArgumentException("OutboxDirectory is required.", nameof(options));
        }

        _options = options;
        _time = timeProvider ?? TimeProvider.System;
        Directory.CreateDirectory(options.OutboxDirectory);
    }

    /// <summary>Writes one message to a new file and returns its path.</summary>
    public Task<string> WriteAsync(IReadOnlyHl7Message message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        return WriteAsync([message], cancellationToken);
    }

    /// <summary>
    /// Writes messages, one after another, to a single new file and returns its path. The file is encoded with the
    /// first message's MSH-18 character set, or <see cref="FileWriterOptions.DefaultEncoding"/>.
    /// </summary>
    /// <exception cref="ArgumentException">No messages were given.</exception>
    public async Task<string> WriteAsync(IReadOnlyList<IReadOnlyHl7Message> messages, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        if (messages.Count == 0)
        {
            throw new ArgumentException("At least one message is required.", nameof(messages));
        }

        var options = _options.WriteOptions ?? new Er7WriteOptions();
        if (options.TerminateLastSegment is null)
        {
            options = new Er7WriteOptions { SegmentTerminator = options.SegmentTerminator, TerminateLastSegment = true };
        }

        var text = new StringBuilder();
        foreach (var message in messages)
        {
            text.Append(message.ToEr7String(options));
        }

        var encoding = Hl7CharacterSets.ResolveForMessage(messages[0]) ?? _options.DefaultEncoding;
        var path = NextPath();
        await FilePaths.WriteAtomicAsync(path, encoding.GetBytes(text.ToString()), cancellationToken).ConfigureAwait(false);
        return path;
    }

    /// <summary>A PHI-free summary.</summary>
    public override string ToString() => "FileMessageWriter";

    private string NextPath()
    {
        var stamp = _time.GetUtcNow().UtcDateTime.ToString("yyyyMMdd'T'HHmmssfff", CultureInfo.InvariantCulture);
        var sequence = Interlocked.Increment(ref _sequence).ToString("D6", CultureInfo.InvariantCulture);
        var name = _options.FilePrefix + stamp + "-" + sequence + "-" + Guid.NewGuid().ToString("N")[..8] + _options.FileExtension;
        return FilePaths.Unique(_options.OutboxDirectory, name, _time.GetUtcNow());
    }
}
