using Mender.Hl7.Testing;

namespace Mender.Hl7.V2.Ack.Tests;

/// <summary>
/// WP-4.2 acceptance: golden ACKs for v2.1, 2.3, 2.5.1 and 2.9.1. The golden files are in <c>golden/</c>
/// next to this file; set MENDER_ACCEPT_GOLDEN=1 to rewrite them after a reviewed change.
/// </summary>
public class GoldenAckTests
{
    private static readonly AckFactory Factory = new(new FixedTimeProvider(new DateTimeOffset(2024, 5, 1, 12, 0, 0, TimeSpan.Zero)));

    private static readonly Hl7SnapshotOptions Exact = new() { ScrubVolatileHeaderFields = false };

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var version in new[] { "2.1", "2.3", "2.5.1", "2.9.1" })
        {
            foreach (var kind in new[] { "AA", "AE", "AR", "CA" })
            {
                data.Add(version, kind);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void ACK_matches_the_golden_file(string version, string kind)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "corpus", "v2", version, "ADT_A01.hl7");
        var er7 = File.ReadAllText(path);
        if (kind == "CA" && version != "2.1")
        {
            // Commit ACKs need enhanced mode: add MSH-15 (AL) and MSH-16 (NE) after MSH-12. v2.1 has no
            // enhanced mode, so its golden file shows the original-mode AA instead.
            var end = er7.IndexOf('\r', StringComparison.Ordinal);
            er7 = string.Concat(er7.AsSpan(0, end), "|||AL|NE", er7.AsSpan(end));
        }

        using var request = Hl7V2Parser.Default.Parse(er7).Value!;

        var options = kind switch
        {
            "AA" => new AckOptions { ControlId = "ACK0001" },
            "AE" => new AckOptions
            {
                ControlId = "ACK0002",
                ErrorText = "Unknown ward",
                ErrorCode = Hl7ErrorCodes.TableValueNotFound,
                ErrorLocation = Hl7Path.Parse("PV1-3.1"),
            },
            "AR" => new AckOptions { ControlId = "ACK0003", ErrorText = "Not accepted" },
            _ => new AckOptions { ControlId = "ACK0004", Kind = AckKind.Commit },
        };
        var outcome = kind switch
        {
            "AE" => Hl7Outcome.Error,
            "AR" => Hl7Outcome.Reject,
            _ => Hl7Outcome.Accept,
        };

        using var ack = Factory.Create(request, outcome, options);
        Hl7Assert.MatchesGoldenFile(ack, Path.Combine(SourceDirectory(), "golden", $"ack-v{version}-{kind}.txt"), Exact);
    }

    // Deterministic builds map source paths to /_/, so find the repository from the test binaries instead.
    private static string SourceDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Mender.Hl7.sln")))
            {
                return Path.Combine(dir.FullName, "tests", "Mender.Hl7.V2.Ack.Tests");
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}
