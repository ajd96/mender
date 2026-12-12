using Mender.Hl7.V2;

namespace Mender.Hl7.Testing;

/// <summary>Thrown by <see cref="Hl7Assert"/> when an assertion fails.</summary>
public sealed class Hl7AssertException : Exception
{
    /// <summary>Creates the exception.</summary>
    public Hl7AssertException()
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public Hl7AssertException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and inner exception.</summary>
    public Hl7AssertException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Framework-agnostic assertions for HL7 messages. Failure messages show positions, not content.</summary>
public static class Hl7Assert
{
    /// <summary>Asserts that parsing and writing <paramref name="er7"/> gives back exactly the same text.</summary>
    public static void RoundTripsExactly(string er7, IHl7V2Parser? parser = null)
    {
        ArgumentNullException.ThrowIfNull(er7);
        parser ??= Hl7V2Parser.Default;
        var result = parser.Parse(er7);
        if (!result.IsSuccess)
        {
            throw new Hl7AssertException("The message failed to parse: " + string.Join("; ", result.Diagnostics));
        }

        using var message = result.Value;
        var written = message.ToEr7String();
        if (!string.Equals(er7, written, StringComparison.Ordinal))
        {
            throw new Hl7AssertException($"The round-trip changed the message at character {FirstDifference(er7, written)}.");
        }
    }

    /// <summary>Asserts that two messages have identical ER7 text.</summary>
    public static void Er7Equal(string expected, IReadOnlyHl7Message actual)
    {
        ArgumentNullException.ThrowIfNull(actual);
        var written = actual.ToEr7String();
        if (!string.Equals(expected, written, StringComparison.Ordinal))
        {
            throw new Hl7AssertException($"The messages differ at character {FirstDifference(expected, written)}.");
        }
    }

    /// <summary>
    /// Asserts that every segment of <paramref name="original"/> not listed in <paramref name="editedSegmentIds"/>
    /// appears unchanged in <paramref name="edited"/>, in the same order (NF-EDIT-01).
    /// </summary>
    public static void UntouchedSegmentsIdentical(string original, string edited, params string[] editedSegmentIds)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(edited);
        var skip = new HashSet<string>(editedSegmentIds, StringComparer.Ordinal);
        var before = original.Split('\r', StringSplitOptions.RemoveEmptyEntries).Where(s => !skip.Contains(Id(s))).ToList();
        var after = edited.Split('\r', StringSplitOptions.RemoveEmptyEntries).Where(s => !skip.Contains(Id(s))).ToList();
        if (before.Count != after.Count)
        {
            throw new Hl7AssertException($"Expected {before.Count} untouched segments but found {after.Count}.");
        }

        for (var i = 0; i < before.Count; i++)
        {
            if (!string.Equals(before[i], after[i], StringComparison.Ordinal))
            {
                throw new Hl7AssertException($"Untouched segment {i + 1} ({Id(before[i])}) changed.");
            }
        }
    }

    /// <summary>Name of the environment variable that, when set to <c>1</c>, makes <see cref="MatchesGoldenFile(IReadOnlyHl7Message, string, Hl7SnapshotOptions?)"/> write the golden file instead of comparing.</summary>
    public const string AcceptGoldenFilesVariable = "MENDER_ACCEPT_GOLDEN";

    /// <summary>
    /// Asserts that the snapshot text of <paramref name="actual"/> (see <see cref="Hl7Snapshot"/>) equals the golden file at
    /// <paramref name="goldenPath"/>. On a mismatch, or when the golden file is missing, the actual text is written next to it
    /// as <c>&lt;goldenPath&gt;.received</c> so it can be reviewed and copied over. Set the
    /// <see cref="AcceptGoldenFilesVariable"/> environment variable to <c>1</c> to write the golden file instead.
    /// </summary>
    public static void MatchesGoldenFile(IReadOnlyHl7Message actual, string goldenPath, Hl7SnapshotOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(actual);
        MatchesGoldenFile(Hl7Snapshot.ToText(actual, options), goldenPath);
    }

    /// <summary>Asserts that <paramref name="snapshotText"/> equals the golden file at <paramref name="goldenPath"/>; see the overload for messages.</summary>
    public static void MatchesGoldenFile(string snapshotText, string goldenPath)
    {
        ArgumentNullException.ThrowIfNull(snapshotText);
        ArgumentException.ThrowIfNullOrEmpty(goldenPath);
        var receivedPath = goldenPath + ".received";
        if (Environment.GetEnvironmentVariable(AcceptGoldenFilesVariable) == "1")
        {
            File.WriteAllText(goldenPath, snapshotText);
            File.Delete(receivedPath);
            return;
        }

        if (!File.Exists(goldenPath))
        {
            File.WriteAllText(receivedPath, snapshotText);
            throw new Hl7AssertException($"Golden file '{Path.GetFileName(goldenPath)}' does not exist. The actual text was written to '{Path.GetFileName(receivedPath)}'.");
        }

        // Golden files are compared with \n line endings, whatever git did to them on checkout.
        var expected = File.ReadAllText(goldenPath).Replace("\r\n", "\n", StringComparison.Ordinal);
        if (!string.Equals(expected, snapshotText, StringComparison.Ordinal))
        {
            File.WriteAllText(receivedPath, snapshotText);
            throw new Hl7AssertException($"The message differs from golden file '{Path.GetFileName(goldenPath)}' at line {FirstDifferentLine(expected, snapshotText)}. The actual text was written to '{Path.GetFileName(receivedPath)}'.");
        }

        File.Delete(receivedPath);
    }

    private static int FirstDifferentLine(string a, string b)
    {
        var line = 1;
        var n = Math.Min(a.Length, b.Length);
        for (var i = 0; i < n; i++)
        {
            if (a[i] != b[i])
            {
                return line;
            }

            if (a[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    private static string Id(string segment) => segment.Length >= 3 ? segment[..3] : segment;

    private static int FirstDifference(string a, string b)
    {
        var n = Math.Min(a.Length, b.Length);
        for (var i = 0; i < n; i++)
        {
            if (a[i] != b[i])
            {
                return i;
            }
        }

        return n;
    }
}
