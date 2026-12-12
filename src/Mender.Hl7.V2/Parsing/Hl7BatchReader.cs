using System.Runtime.CompilerServices;
using System.Text;

namespace Mender.Hl7.V2;

/// <summary>
/// Streams messages out of HL7 batch files (FHS/BHS ... BTS/FTS) or plain files of concatenated messages.
/// Memory use is bounded by the largest single message.
/// </summary>
internal static class Hl7BatchReader
{
    private const int ChunkSize = 16 * 1024;

    public static async IAsyncEnumerable<Result<Hl7Message>> ReadAsync(
        TextReader reader,
        Hl7ParseOptions options,
        bool disposeReader,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        try
        {
            var current = new StringBuilder();
            var orphaned = false;
            var discarding = false;
            await foreach (var segment in ReadSegmentsAsync(reader, options.Limits.MaxMessageLength, cancellationToken).ConfigureAwait(false))
            {
                if (segment is null)
                {
                    // An over-long line: drop the message it belongs to.
                    current.Clear();
                    if (!discarding)
                    {
                        discarding = true;
                        yield return TooLarge();
                    }

                    continue;
                }

                if (IsEnvelope(segment))
                {
                    continue;
                }

                if (segment.StartsWith("MSH", StringComparison.Ordinal))
                {
                    if (current.Length > 0 && !discarding)
                    {
                        yield return ParseText(current.ToString(), options);
                    }

                    if (orphaned)
                    {
                        yield return Orphan();
                        orphaned = false;
                    }

                    current.Clear();
                    discarding = false;
                    current.Append(segment).Append('\r');
                    continue;
                }

                if (current.Length == 0 && !discarding)
                {
                    orphaned = true;
                    continue;
                }

                if (discarding)
                {
                    continue;
                }

                current.Append(segment).Append('\r');
                if (current.Length > options.Limits.MaxMessageLength)
                {
                    current.Clear();
                    discarding = true;
                    yield return TooLarge();
                }
            }

            if (current.Length > 0 && !discarding)
            {
                yield return ParseText(current.ToString(), options);
            }

            if (orphaned)
            {
                yield return Orphan();
            }
        }
        finally
        {
            if (disposeReader)
            {
                reader.Dispose();
            }
        }
    }

    private static Result<Hl7Message> ParseText(string text, Hl7ParseOptions options) =>
        Hl7V2Parser.ParseInternal(text.AsSpan(), options);

    private static Result<Hl7Message> TooLarge() =>
        Result<Hl7Message>.Failure(Hl7Diagnostic.Error(
            Hl7V2DiagnosticCodes.MessageTooLarge,
            "A message in the batch exceeds the size limit and was skipped."));

    private static Result<Hl7Message> Orphan() =>
        Result<Hl7Message>.Failure(Hl7Diagnostic.Error(
            Hl7V2DiagnosticCodes.MissingMsh,
            "Segments were found outside any message (before the first MSH) and were skipped."));

    private static bool IsEnvelope(string segment) =>
        segment.StartsWith("FHS", StringComparison.Ordinal)
        || segment.StartsWith("BHS", StringComparison.Ordinal)
        || segment.StartsWith("BTS", StringComparison.Ordinal)
        || segment.StartsWith("FTS", StringComparison.Ordinal);

    /// <summary>Yields non-empty segments split on CR, LF or CRLF; null marks a line over the size limit.</summary>
    private static async IAsyncEnumerable<string?> ReadSegmentsAsync(
        TextReader reader,
        int maxSegmentLength,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var buffer = new char[ChunkSize];
        var pending = new StringBuilder();
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            var start = 0;
            for (var i = 0; i < read; i++)
            {
                var c = buffer[i];
                if (c is not ('\r' or '\n'))
                {
                    continue;
                }

                pending.Append(buffer, start, i - start);
                start = i + 1;
                if (pending.Length > 0)
                {
                    var text = pending.ToString();
                    pending.Clear();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        yield return text.TrimStart('﻿');
                    }
                }
            }

            pending.Append(buffer, start, read - start);
            if (pending.Length > maxSegmentLength)
            {
                // A single unterminated line larger than a whole message: drop it and resynchronise on the next line.
                pending.Clear();
                yield return null;
            }
        }

        if (pending.Length > 0)
        {
            var text = pending.ToString();
            if (!string.IsNullOrWhiteSpace(text))
            {
                yield return text.TrimStart('﻿');
            }
        }
    }
}
