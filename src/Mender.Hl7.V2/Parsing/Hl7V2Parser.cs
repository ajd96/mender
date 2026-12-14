using System.Buffers;
using System.Diagnostics;
using System.IO.Pipelines;
using System.Text;
using Mender.Hl7.V2.Internal;

namespace Mender.Hl7.V2;

/// <summary>Parses HL7 v2 ER7 text into <see cref="Hl7Message"/> objects.</summary>
public interface IHl7V2Parser
{
    /// <summary>Parses one message from text.</summary>
    Result<Hl7Message> Parse(string er7, Hl7ParseOptions? options = null);

    /// <summary>Parses one message from text.</summary>
    Result<Hl7Message> Parse(ReadOnlySpan<char> er7, Hl7ParseOptions? options = null);

    /// <summary>Parses one message from bytes, decoding with the character set in MSH-18.</summary>
    Result<Hl7Message> Parse(ReadOnlySpan<byte> bytes, Hl7ParseOptions? options = null);

    /// <summary>Parses one message from a byte sequence, decoding with the character set in MSH-18.</summary>
    Result<Hl7Message> Parse(ReadOnlySequence<byte> bytes, Hl7ParseOptions? options = null);

    /// <summary>
    /// Streams the messages of a batch or file (FHS/BHS/BTS/FTS envelopes are skipped) with constant memory per message.
    /// The stream is decoded with <see cref="Hl7ParseOptions.DefaultEncoding"/> (a byte-order mark wins).
    /// </summary>
    IAsyncEnumerable<Result<Hl7Message>> ParseBatchAsync(Stream stream, Hl7ParseOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Streams the messages of a batch or file read from a pipe.</summary>
    IAsyncEnumerable<Result<Hl7Message>> ParseBatchAsync(PipeReader reader, Hl7ParseOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Streams the messages of a batch or file read from text.</summary>
    IAsyncEnumerable<Result<Hl7Message>> ParseBatchAsync(TextReader reader, Hl7ParseOptions? options = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// The ER7 parser. Stateless and thread-safe: one instance can be shared.
/// </summary>
/// <remarks>
/// Parsing copies the text into a pooled buffer and indexes only segment boundaries; fields are
/// indexed on first access. In <see cref="ParseMode.Lenient"/> mode (the default) non-conformant
/// input is accepted with warnings in <see cref="Result{T}.Diagnostics"/>.
/// </remarks>
public sealed class Hl7V2Parser : IHl7V2Parser
{
    private readonly Hl7ParseOptions _defaults;

    /// <summary>Creates a parser with default options.</summary>
    public Hl7V2Parser()
        : this(null)
    {
    }

    /// <summary>Creates a parser whose methods use <paramref name="defaults"/> when no options are passed.</summary>
    public Hl7V2Parser(Hl7ParseOptions? defaults) => _defaults = defaults ?? Hl7ParseOptions.Default;

    /// <summary>A shared parser with default options.</summary>
    public static Hl7V2Parser Default { get; } = new();

    /// <inheritdoc />
    public Result<Hl7Message> Parse(string er7, Hl7ParseOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(er7);
        return Parse(er7.AsSpan(), options);
    }

    /// <inheritdoc />
    public Result<Hl7Message> Parse(ReadOnlySpan<char> er7, Hl7ParseOptions? options = null)
    {
        using var activity = Hl7Telemetry.ActivitySource.StartActivity("hl7.parse");
        var result = ParseInternal(er7, options ?? _defaults);
        Record(result, activity);
        return result;
    }

    /// <inheritdoc />
    public Result<Hl7Message> Parse(ReadOnlySpan<byte> bytes, Hl7ParseOptions? options = null)
    {
        options ??= _defaults;
        using var activity = Hl7Telemetry.ActivitySource.StartActivity("hl7.parse");
        var result = ParseBytes(bytes, options);
        Record(result, activity);
        return result;
    }

    /// <inheritdoc />
    public Result<Hl7Message> Parse(ReadOnlySequence<byte> bytes, Hl7ParseOptions? options = null)
    {
        if (bytes.IsSingleSegment)
        {
            return Parse(bytes.FirstSpan, options);
        }

        if (bytes.Length > int.MaxValue)
        {
            return Result<Hl7Message>.Failure(Hl7Diagnostic.Error(Hl7V2DiagnosticCodes.MessageTooLarge, "The message exceeds the size limit."));
        }

        var length = (int)bytes.Length;
        var rented = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            bytes.CopyTo(rented);
            return Parse(rented.AsSpan(0, length), options);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <inheritdoc />
    public IAsyncEnumerable<Result<Hl7Message>> ParseBatchAsync(Stream stream, Hl7ParseOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= _defaults;
        var reader = new StreamReader(stream, options.DefaultEncoding, detectEncodingFromByteOrderMarks: true, bufferSize: 16 * 1024, leaveOpen: true);
        return Hl7BatchReader.ReadAsync(reader, options, disposeReader: true, cancellationToken);
    }

    /// <inheritdoc />
    public IAsyncEnumerable<Result<Hl7Message>> ParseBatchAsync(PipeReader reader, Hl7ParseOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return ParseBatchAsync(reader.AsStream(leaveOpen: true), options, cancellationToken);
    }

    /// <inheritdoc />
    public IAsyncEnumerable<Result<Hl7Message>> ParseBatchAsync(TextReader reader, Hl7ParseOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return Hl7BatchReader.ReadAsync(reader, options ?? _defaults, disposeReader: false, cancellationToken);
    }

    internal static Result<Hl7Message> ParseInternal(ReadOnlySpan<char> er7, Hl7ParseOptions options)
    {
        var diagnostics = new List<Hl7Diagnostic>();
        if (er7.Length > options.Limits.MaxMessageLength)
        {
            return Fail(diagnostics, Hl7V2DiagnosticCodes.MessageTooLarge, "The message exceeds the size limit.");
        }

        if (options.Mode == ParseMode.Repair)
        {
            var repaired = Repair(er7);
            return ParseOwned(repaired.ToCharArray(), repaired.Length, pooled: false, options, diagnostics);
        }

        var buffer = ArrayPool<char>.Shared.Rent(Math.Max(er7.Length, 1));
        er7.CopyTo(buffer);
        return ParseOwned(buffer, er7.Length, pooled: true, options, diagnostics);
    }

    private static Result<Hl7Message> ParseBytes(ReadOnlySpan<byte> bytes, Hl7ParseOptions options)
    {
        var diagnostics = new List<Hl7Diagnostic>();
        if (bytes.Length > (long)options.Limits.MaxMessageLength * 4)
        {
            return Fail(diagnostics, Hl7V2DiagnosticCodes.MessageTooLarge, "The message exceeds the size limit.");
        }

        Encoding encoding;
        var bom = 0;
        if (bytes.StartsWith(Utf8Bom))
        {
            encoding = new UTF8Encoding(false);
            bom = 3;
        }
        else if (bytes.StartsWith(Utf32LeBom))
        {
            encoding = new UTF32Encoding(bigEndian: false, byteOrderMark: false);
            bom = 4;
        }
        else if (bytes.StartsWith(Utf16LeBom))
        {
            encoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: false);
            bom = 2;
        }
        else if (bytes.StartsWith(Utf16BeBom))
        {
            encoding = new UnicodeEncoding(bigEndian: true, byteOrderMark: false);
            bom = 2;
        }
        else
        {
            var msh18 = Hl7CharacterSets.ReadMsh18(bytes);
            if (string.IsNullOrEmpty(msh18))
            {
                encoding = options.DefaultEncoding;
            }
            else if (!Hl7CharacterSets.TryGetEncoding(msh18, out encoding))
            {
                encoding = options.DefaultEncoding;
                diagnostics.Add(Hl7Diagnostic.Warning(
                    Hl7V2DiagnosticCodes.UnknownCharacterSet,
                    "MSH-18 names a character set that is unknown or not registered; the default encoding was used.",
                    "MSH-18"));
            }
        }

        var payload = bytes[bom..];
        var buffer = ArrayPool<char>.Shared.Rent(Math.Max(encoding.GetMaxCharCount(payload.Length), 1));
        var length = encoding.GetChars(payload, buffer);
        if (options.Mode == ParseMode.Repair)
        {
            var repaired = Repair(buffer.AsSpan(0, length));
            ArrayPool<char>.Shared.Return(buffer);
            return ParseOwned(repaired.ToCharArray(), repaired.Length, pooled: false, options, diagnostics);
        }

        return ParseOwned(buffer, length, pooled: true, options, diagnostics);
    }

    private static Result<Hl7Message> ParseOwned(char[] buffer, int length, bool pooled, Hl7ParseOptions options, List<Hl7Diagnostic> diagnostics)
    {
        var result = ParseCore(buffer, length, pooled, options, diagnostics);
        if (!result.IsSuccess && pooled)
        {
            ArrayPool<char>.Shared.Return(buffer);
        }

        return result;
    }

    private static Result<Hl7Message> ParseCore(char[] buffer, int length, bool pooled, Hl7ParseOptions options, List<Hl7Diagnostic> diagnostics)
    {
        ReadOnlySpan<char> text = buffer.AsSpan(0, length);
        var strict = options.Mode == ParseMode.Strict;
        var limits = options.Limits;

        if (length > limits.MaxMessageLength)
        {
            return Fail(diagnostics, Hl7V2DiagnosticCodes.MessageTooLarge, "The message exceeds the size limit.");
        }

        // Skip a byte-order mark and leading whitespace.
        var pos = 0;
        while (pos < length && (text[pos] == '﻿' || char.IsWhiteSpace(text[pos])))
        {
            pos++;
        }

        if (pos >= length)
        {
            return Fail(diagnostics, Hl7V2DiagnosticCodes.EmptyInput, "The input is empty.");
        }

        if (!text[pos..].StartsWith("MSH", StringComparison.Ordinal))
        {
            var rest = text[pos..];
            if (rest.StartsWith("FHS", StringComparison.Ordinal) || rest.StartsWith("BHS", StringComparison.Ordinal))
            {
                if (strict)
                {
                    return Fail(diagnostics, Hl7V2DiagnosticCodes.BatchSegmentIgnored, "Batch envelopes (FHS/BHS) need ParseBatchAsync.");
                }

                diagnostics.Add(Hl7Diagnostic.Warning(Hl7V2DiagnosticCodes.BatchSegmentIgnored, "Batch envelope segments before MSH were skipped; use ParseBatchAsync for batches."));
            }
            else if (strict)
            {
                return Fail(diagnostics, Hl7V2DiagnosticCodes.MissingMsh, "The message must start with an MSH segment.");
            }

            var msh = FindMshAtLineStart(text, pos);
            if (msh < 0)
            {
                return Fail(diagnostics, Hl7V2DiagnosticCodes.MissingMsh, "No MSH segment was found.");
            }

            diagnostics.Add(Hl7Diagnostic.Warning(Hl7V2DiagnosticCodes.LeadingContentSkipped, "Content before the MSH segment was skipped."));
            pos = msh;
        }
        else if (pos > 0)
        {
            if (strict)
            {
                return Fail(diagnostics, Hl7V2DiagnosticCodes.LeadingContentSkipped, "Whitespace before MSH is not allowed in strict mode.");
            }

            diagnostics.Add(Hl7Diagnostic.Warning(Hl7V2DiagnosticCodes.LeadingContentSkipped, "Whitespace before the MSH segment was skipped."));
        }

        // Delimiters from MSH-1 and MSH-2.
        if (pos + 8 > length)
        {
            return Fail(diagnostics, Hl7V2DiagnosticCodes.InvalidDelimiters, "The MSH segment is too short to hold its delimiters.");
        }

        var fieldSeparator = text[pos + 3];
        var encEnd = pos + 4;
        while (encEnd < length && text[encEnd] != fieldSeparator && text[encEnd] != '\r' && text[encEnd] != '\n')
        {
            encEnd++;
        }

        if (!EncodingCharacters.TryCreate(fieldSeparator, text[(pos + 4)..encEnd], out var delimiters, out var delimiterError))
        {
            return Fail(diagnostics, Hl7V2DiagnosticCodes.InvalidDelimiters, delimiterError ?? "Invalid delimiters.", "MSH-2");
        }

        // Segment boundaries.
        var expectedSegments = Math.Min(text[pos..].Count('\r') + 1, limits.MaxSegments + 1);
        var nodes = new List<SegmentNode>(expectedSegments);
        var idBase = SegmentNode.ReserveIds(expectedSegments);
        var terminatesLast = false;
        var nonStandardTerminator = false;
        var i = pos;
        while (i < length)
        {
            var rel = text[i..].IndexOfAny('\r', '\n');
            var end = rel < 0 ? length : i + rel;
            var segment = text[i..end];
            if (!segment.IsEmpty && !segment.IsWhiteSpace())
            {
                if (nodes.Count >= limits.MaxSegments)
                {
                    return Fail(diagnostics, Hl7V2DiagnosticCodes.TooManySegments, "The message exceeds the segment limit.");
                }

                if (segment.Length > limits.MaxFieldsPerSegment && segment.Count(fieldSeparator) > limits.MaxFieldsPerSegment)
                {
                    return Fail(diagnostics, Hl7V2DiagnosticCodes.TooManyFields, "A segment exceeds the field limit.", SafeSegmentId(segment));
                }

                var idLength = Math.Min(3, segment.Length);
                var id = ShortStringCache.Get(segment[..idLength]);
                if (idLength < 3 || !Hl7Path.IsSegmentId(id))
                {
                    if (strict)
                    {
                        return Fail(diagnostics, Hl7V2DiagnosticCodes.InvalidSegmentId, "A segment ID must be three upper-case letters or digits.", $"segment {nodes.Count + 1}");
                    }

                    diagnostics.Add(Hl7Diagnostic.Warning(Hl7V2DiagnosticCodes.InvalidSegmentId, "A segment has an invalid ID; it is kept but cannot be addressed by path.", $"segment {nodes.Count + 1}"));
                }
                else if (segment.Length > 3 && segment[3] != fieldSeparator)
                {
                    if (strict)
                    {
                        return Fail(diagnostics, Hl7V2DiagnosticCodes.MissingFieldSeparator, "The segment ID must be followed by the field separator.", id);
                    }

                    diagnostics.Add(Hl7Diagnostic.Warning(Hl7V2DiagnosticCodes.MissingFieldSeparator, "The segment ID is not followed by the field separator.", id));
                }

                nodes.Add(nodes.Count < expectedSegments
                    ? SegmentNode.CreateOriginal(idBase + nodes.Count, id, i, end - i)
                    : SegmentNode.CreateOriginal(id, i, end - i));
            }

            if (end >= length)
            {
                terminatesLast = false;
                break;
            }

            if (text[end] == '\r')
            {
                if (end + 1 < length && text[end + 1] == '\n')
                {
                    nonStandardTerminator = true;
                    i = end + 2;
                }
                else
                {
                    i = end + 1;
                }
            }
            else
            {
                nonStandardTerminator = true;
                i = end + 1;
            }

            terminatesLast = i >= length;
        }

        if (nonStandardTerminator)
        {
            if (strict)
            {
                return Fail(diagnostics, Hl7V2DiagnosticCodes.NonStandardTerminator, "Segments must end with a carriage return only.");
            }

            diagnostics.Add(Hl7Diagnostic.Warning(Hl7V2DiagnosticCodes.NonStandardTerminator, "Segments ended with LF or CRLF; output will use CR."));
        }

        if (nodes.Count == 0 || nodes[0].SegmentId != "MSH")
        {
            return Fail(diagnostics, Hl7V2DiagnosticCodes.MissingMsh, "The message must start with an MSH segment.");
        }

        // Version from MSH-12.1.
        var mshNode = nodes[0];
        var mshText = text.Slice(mshNode.Start, mshNode.Length);
        var msh12 = RawNav.Item(mshText, fieldSeparator, 12, out var hasMsh12);
        var versionText = hasMsh12
            ? RawNav.Item(RawNav.Item(msh12, delimiters.Repetition, 1, out _), delimiters.Component, 1, out _)
            : ReadOnlySpan<char>.Empty;
        Hl7Version version;
        if (versionText.IsEmpty)
        {
            version = options.DefaultVersion;
            diagnostics.Add(Hl7Diagnostic.Warning(Hl7V2DiagnosticCodes.MissingVersion, "MSH-12 is empty; the version is unknown.", "MSH-12"));
        }
        else
        {
            version = new Hl7Version(ShortStringCache.Get(versionText));
            if (!version.IsSupported)
            {
                diagnostics.Add(Hl7Diagnostic.Info(Hl7V2DiagnosticCodes.UnsupportedVersion, "MSH-12 names a version this library has no model for; the generic model is used.", "MSH-12"));
            }
        }

        var shared = new SharedText(buffer, length, pooled);
        var message = new Hl7Message(shared, nodes, delimiters, version, diagnostics, terminatesLast, options);
        return Result<Hl7Message>.Success(message, diagnostics);
    }

    private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

    private static ReadOnlySpan<byte> Utf32LeBom => [0xFF, 0xFE, 0x00, 0x00];

    private static ReadOnlySpan<byte> Utf16LeBom => [0xFF, 0xFE];

    private static ReadOnlySpan<byte> Utf16BeBom => [0xFE, 0xFF];

    private static int FindMshAtLineStart(ReadOnlySpan<char> text, int from)
    {
        var i = from;
        while (i < text.Length)
        {
            var rel = text[i..].IndexOf("MSH", StringComparison.Ordinal);
            if (rel < 0)
            {
                return -1;
            }

            var at = i + rel;
            if (at == 0 || text[at - 1] is '\r' or '\n')
            {
                return at;
            }

            i = at + 3;
        }

        return -1;
    }

    private static string Repair(ReadOnlySpan<char> input)
    {
        var mshAt = input.IndexOf("MSH", StringComparison.Ordinal);
        var fieldSeparator = mshAt >= 0 && mshAt + 3 < input.Length ? input[mshAt + 3] : '|';
        var sb = new StringBuilder(input.Length);
        var i = 0;
        while (i <= input.Length)
        {
            var rel = i < input.Length ? input[i..].IndexOfAny('\r', '\n') : -1;
            var end = rel < 0 ? input.Length : i + rel;
            var line = input[i..end].TrimEnd();
            while (line.Length > 4 && line[^1] == fieldSeparator)
            {
                line = line[..^1].TrimEnd();
            }

            if (!line.IsEmpty)
            {
                sb.Append(line).Append('\r');
            }

            if (rel < 0)
            {
                break;
            }

            i = end + 1;
        }

        return sb.ToString();
    }

    private static string SafeSegmentId(ReadOnlySpan<char> segment) =>
        segment.Length >= 3 && Hl7Path.IsSegmentId(segment[..3]) ? new string(segment[..3]) : "segment";

    private static Result<Hl7Message> Fail(List<Hl7Diagnostic> diagnostics, string code, string message, string? location = null)
    {
        diagnostics.Add(Hl7Diagnostic.Error(code, message, location));
        return Result<Hl7Message>.Failure(diagnostics);
    }

    private static void Record(Result<Hl7Message> result, Activity? activity)
    {
        if (result.IsSuccess)
        {
            var version = result.Value.Version.ToString();
            Hl7Telemetry.MessagesParsed.Add(1, new KeyValuePair<string, object?>("hl7.version", version));
            activity?.SetTag("hl7.version", version);
            activity?.SetTag("hl7.message_type", result.Value.MessageType);
        }
        else
        {
            var code = result.Diagnostics.Count > 0 ? result.Diagnostics[^1].Code : "unknown";
            Hl7Telemetry.ParseErrors.Add(1, new KeyValuePair<string, object?>("hl7.diagnostic.code", code));
            activity?.SetStatus(ActivityStatusCode.Error, code);
        }
    }
}
