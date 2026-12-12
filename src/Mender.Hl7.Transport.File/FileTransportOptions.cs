using System.Text;

namespace Mender.Hl7.Transport.File;

/// <summary>What happens to an input file once every message in it has been accepted.</summary>
public enum FileCompletionAction
{
    /// <summary>Move the file to <see cref="FileListenerOptions.ArchiveDirectory"/> (the default).</summary>
    Archive = 0,

    /// <summary>Delete the file.</summary>
    Delete = 1,
}

/// <summary>Options for a <see cref="FileListener"/>.</summary>
public sealed class FileListenerOptions
{
    /// <summary>Listener name, used in logs, traces and <see cref="Mender.Hl7.V2.Hl7InboundContext.Listener"/>.</summary>
    public string Name { get; set; } = "file";

    /// <summary>Directory watched for new files. Required.</summary>
    public string InboxDirectory { get; set; } = string.Empty;

    /// <summary>Where fully accepted files go when <see cref="CompletionAction"/> is <see cref="FileCompletionAction.Archive"/>.</summary>
    public string? ArchiveDirectory { get; set; }

    /// <summary>
    /// Where a file goes when any message in it failed to parse or was not accepted, with a
    /// <c>.errors.txt</c> file beside it that lists each problem by message number and code (never values). Required.
    /// </summary>
    public string ErrorDirectory { get; set; } = string.Empty;

    /// <summary>When set, the ACKs for each input file are written here as one file, <c>&lt;name&gt;.ack.hl7</c>.</summary>
    public string? AckDirectory { get; set; }

    /// <summary>File name pattern to pick up. Default <c>*</c>. Hidden files and <c>.tmp</c>, <c>.part</c> and <c>.filepart</c> files are always skipped.</summary>
    public string SearchPattern { get; set; } = "*";

    /// <summary>What to do with a fully accepted file. Default <see cref="FileCompletionAction.Archive"/>.</summary>
    public FileCompletionAction CompletionAction { get; set; } = FileCompletionAction.Archive;

    /// <summary>How often to scan the inbox even when no change is signalled. Default two seconds.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long a file's size and write time must stay unchanged before it is read, so files still being
    /// written are left alone. Default one second; zero reads files as soon as they are seen. Senders that
    /// write a temporary name and rename it (as <see cref="FileMessageWriter"/> does) are safe with zero.
    /// </summary>
    public TimeSpan StableFor { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Largest file accepted, in bytes. Larger files go to the error directory unread. Default 256 MiB.</summary>
    public long MaxFileBytes { get; set; } = 256L * 1024 * 1024;

    /// <summary>Most files processed in one scan. Default 100.</summary>
    public int MaxFilesPerScan { get; set; } = 100;

    /// <summary>Use a file system watcher to notice new files between scans. Default true.</summary>
    public bool UseWatcher { get; set; } = true;

    /// <summary>Parse options for messages read from files.</summary>
    public Mender.Hl7.V2.Hl7ParseOptions ParseOptions { get; set; } = Mender.Hl7.V2.Hl7ParseOptions.Default;

    /// <summary>Encoding for ACK files when the ACK's MSH-18 names none. Default UTF-8 without a byte order mark.</summary>
    public Encoding DefaultEncoding { get; set; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Throws <see cref="ArgumentException"/> when a required option is missing or out of range.</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(InboxDirectory))
        {
            throw new ArgumentException("InboxDirectory is required.", nameof(InboxDirectory));
        }

        if (string.IsNullOrWhiteSpace(ErrorDirectory))
        {
            throw new ArgumentException("ErrorDirectory is required.", nameof(ErrorDirectory));
        }

        if (CompletionAction == FileCompletionAction.Archive && string.IsNullOrWhiteSpace(ArchiveDirectory))
        {
            throw new ArgumentException("ArchiveDirectory is required when CompletionAction is Archive.", nameof(ArchiveDirectory));
        }

        if (PollInterval <= TimeSpan.Zero || StableFor < TimeSpan.Zero || MaxFileBytes <= 0 || MaxFilesPerScan <= 0)
        {
            throw new ArgumentException("PollInterval, MaxFileBytes and MaxFilesPerScan must be positive and StableFor must not be negative.");
        }

        var inbox = FilePaths.Normalize(InboxDirectory);
        foreach (var other in new[] { ArchiveDirectory, ErrorDirectory, AckDirectory })
        {
            if (other is not null && string.Equals(FilePaths.Normalize(other), inbox, FilePaths.Comparison))
            {
                throw new ArgumentException("The archive, error and ACK directories must differ from the inbox.");
            }
        }
    }
}

/// <summary>Options for a <see cref="FileMessageWriter"/>.</summary>
public sealed class FileWriterOptions
{
    /// <summary>Directory the files are written to. Required.</summary>
    public string OutboxDirectory { get; set; } = string.Empty;

    /// <summary>Start of each file name. Default <c>msg-</c>.</summary>
    public string FilePrefix { get; set; } = "msg-";

    /// <summary>File name extension. Default <c>.hl7</c>.</summary>
    public string FileExtension { get; set; } = ".hl7";

    /// <summary>Encoding used when the message's MSH-18 names none. Default UTF-8 without a byte order mark.</summary>
    public Encoding DefaultEncoding { get; set; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>ER7 write options, e.g. the segment terminator.</summary>
    public Mender.Hl7.V2.Er7WriteOptions? WriteOptions { get; set; }
}

/// <summary>Stable diagnostic codes written to <c>.errors.txt</c> files.</summary>
public static class FileTransportDiagnosticCodes
{
    /// <summary>The file is larger than <see cref="FileListenerOptions.MaxFileBytes"/>.</summary>
    public const string FileTooLarge = "HL7-FILE-0001";

    /// <summary>The file holds no message.</summary>
    public const string NoMessages = "HL7-FILE-0002";

    /// <summary>The handler threw; the message was treated as an error.</summary>
    public const string HandlerFailed = "HL7-FILE-0003";

    /// <summary>The handler returned an error or rejection.</summary>
    public const string MessageNotAccepted = "HL7-FILE-0004";
}

internal static class FilePaths
{
    public static StringComparison Comparison { get; } =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static string Normalize(string directory) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));

    /// <summary>Temporary, partial and hidden files are never picked up.</summary>
    public static bool IsIgnored(string fileName) =>
        fileName.StartsWith('.') ||
        fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
        fileName.EndsWith(".part", StringComparison.OrdinalIgnoreCase) ||
        fileName.EndsWith(".filepart", StringComparison.OrdinalIgnoreCase);

    /// <summary>A path in <paramref name="directory"/> for <paramref name="fileName"/> that does not exist yet.</summary>
    public static string Unique(string directory, string fileName, DateTimeOffset now)
    {
        var candidate = Path.Combine(directory, fileName);
        if (!System.IO.File.Exists(candidate))
        {
            return candidate;
        }

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        var stamp = now.UtcDateTime.ToString("yyyyMMdd'T'HHmmssfff", System.Globalization.CultureInfo.InvariantCulture);
        for (var n = 0; ; n++)
        {
            var suffix = n == 0 ? stamp : stamp + "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            candidate = Path.Combine(directory, stem + "." + suffix + extension);
            if (!System.IO.File.Exists(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>Writes bytes to a hidden temporary file and renames it, so readers never see a partial file.</summary>
    public static async Task WriteAtomicAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(path)!;
        var temp = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            System.IO.File.Move(temp, path, overwrite: false);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    public static void TryDelete(string path)
    {
        try
        {
            System.IO.File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
