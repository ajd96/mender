using Mender.Hl7.CodeGen.Importers;
using Mender.Hl7.CodeGen.Ir;
using Mender.Hl7.V2;

namespace Mender.Hl7.CodeGen.Tests;

/// <summary>WP-2.4: importing the THO v2 tables into the Spec IR.</summary>
public sealed class ThoImporterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mender-tho-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "spec-sources", "checksums.txt")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("The repository root was not found.");
    }

    private static string Table(string number, string display, string type, string? introduced = "2.1", bool codeSystem = true) => $"""
          <concept>
            <code value="{number}"/>
            <display value="{display}"/>
            <property><code value="v2-table-type"/><valueCode value="{type}"/></property>
            {(introduced is null ? "" : $"""<property><code value="v2-version-tbl-introduced"/><valueString value="{introduced}"/></property>""")}
            {(codeSystem ? $"""<property><code value="v2-cs-uri"/><valueCode value="http://terminology.hl7.org/CodeSystem/v2-{number}"/></property>""" : "")}
          </concept>
        """;

    private static string Concept(string code, string? display = null, string? status = null, string? deprecated = null, string nested = "") => $"""
          <concept>
            <code value="{code}"/>
            {(display is null ? "" : $"""<display value="{display}"/>""")}
            {(status is null ? "" : $"""<property><code value="status"/><valueCode value="{status}"/></property>""")}
            {(deprecated is null ? "" : $"""<property><code value="v2-table-deprecated"/><valueCode value="{deprecated}"/></property>""")}
            {nested}
          </concept>
        """;

    private static string CodeSystem(string id, string body) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <CodeSystem xmlns="http://hl7.org/fhir">
          <id value="{id}"/>
          <url value="http://terminology.hl7.org/CodeSystem/{id}"/>
          {body}
        </CodeSystem>
        """;

    private void WriteList(params string[] tables) =>
        File.WriteAllText(Path.Combine(_dir, ThoImporter.TableListFile), CodeSystem("v2-tables", string.Concat(tables)));

    private void WriteCodeSystem(string number, params string[] concepts)
    {
        Directory.CreateDirectory(Path.Combine(_dir, ThoImporter.CodeSystemFolder));
        File.WriteAllText(Path.Combine(_dir, ThoImporter.CodeSystemFolder, $"cs-v2-{number}.xml"), CodeSystem("v2-" + number, string.Concat(concepts)));
    }

    private ThoCatalog Load(out IReadOnlyList<Hl7Diagnostic> diagnostics)
    {
        var result = ThoImporter.Load(_dir, "test");
        diagnostics = result.Diagnostics;
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        return result.Value!;
    }

    [Fact]
    public void Imports_tables_and_values()
    {
        WriteList(Table("0001", "Administrative Sex", "User"), Table("0061", "Check Digit Scheme", "HL7"), Table("0396", "Coding System", "HL7-EXT"));
        WriteCodeSystem("0001", Concept("M", "Male"), Concept("F", "Female"));
        WriteCodeSystem("0061", Concept("M10", " Mod 10 algorithm "));
        WriteCodeSystem("0396", Concept("LN"));
        var catalog = Load(out var diagnostics);
        Assert.Empty(diagnostics);

        var ir = ThoImporter.ToIr(catalog, Hl7Version.V251);
        Assert.Equal("2.5.1", ir.Version);
        Assert.Equal([ThoImporter.SourceId], ir.Sources.Select(s => s.Id));
        Assert.Equal("test", ir.Sources[0].Release);
        Assert.Matches("^[0-9a-f]{64}$", ir.Sources[0].Checksum);
        Assert.Equal(["0001", "0061", "0396"], ir.Tables.Select(t => t.Number));
        var sex = ir.Tables[0];
        Assert.Equal(("Administrative Sex", IrTableType.User, "0001"), (sex.Name, sex.Type, sex.LineageKey));
        Assert.Equal(["F", "M"], sex.Values.Select(v => v.Code));
        Assert.Equal("Mod 10 algorithm", ir.Tables[1].Values[0].Display);
        Assert.Equal(IrTableType.Hl7, ir.Tables[2].Type);
        Assert.Null(ir.Tables[2].Values[0].Display);
        Assert.Empty(SpecIrValidator.Validate(ir, "2.5.1.json"));
    }

    [Theory]
    [InlineData("HL7", IrTableType.Hl7)]
    [InlineData("HL7-EXT", IrTableType.Hl7)]
    [InlineData("User", IrTableType.User)]
    [InlineData("Externally defined", IrTableType.External)]
    [InlineData("Imported", IrTableType.External)]
    public void Maps_table_types(string type, IrTableType expected)
    {
        WriteList(Table("0001", "T", type, codeSystem: false));
        Assert.Equal(expected, Load(out _).Tables.Single().Type);
    }

    [Fact]
    public void Skips_tables_no_longer_used_and_their_code_systems()
    {
        WriteList(Table("0012", "Old", "no longer used"), Table("0001", "Sex", "User"));
        WriteCodeSystem("0012", Concept("X"));
        WriteCodeSystem("0001", Concept("F"));
        var catalog = Load(out var diagnostics);
        Assert.Empty(diagnostics);
        Assert.Equal(["0001"], catalog.Tables.Select(t => t.Number));
    }

    [Fact]
    public void Warns_about_an_unknown_table_type_and_skips_the_table()
    {
        WriteList(Table("0001", "T", "Mystery", codeSystem: false));
        var catalog = Load(out var diagnostics);
        Assert.Empty(catalog.Tables);
        var d = Assert.Single(diagnostics);
        Assert.Equal((ThoDiagnosticCodes.UnknownTableType, Hl7DiagnosticSeverity.Warning, "tables[0001]"), (d.Code, d.Severity, d.Location));
    }

    [Fact]
    public void Includes_a_table_only_from_the_version_it_was_introduced_in()
    {
        WriteList(Table("0001", "Old", "User", "2.1"), Table("0400", "Newer", "HL7", "2.5", codeSystem: false), Table("0999", "Undated", "User", introduced: null, codeSystem: false));
        var catalog = Load(out _);
        Assert.Equal(["0001", "0999"], ThoImporter.ToIr(catalog, Hl7Version.V24).Tables.Select(t => t.Number));
        Assert.Equal(["0001", "0400", "0999"], ThoImporter.ToIr(catalog, Hl7Version.V25).Tables.Select(t => t.Number));
    }

    [Fact]
    public void Marks_values_deprecated_from_their_deprecation_version()
    {
        WriteList(Table("0001", "T", "HL7"));
        WriteCodeSystem(
            "0001",
            Concept("A", status: "active"),
            Concept("B", status: "active", deprecated: "2.6"),
            Concept("C", status: "deprecated"),
            Concept("D", status: "retired"),
            Concept("E", status: "B"),
            Concept("F", status: "N"),
            Concept("G", status: "deprecated", deprecated: "2.2"));
        var catalog = Load(out _);

        string[] Deprecated(Hl7Version v) => [.. ThoImporter.ToIr(catalog, v).Tables[0].Values.Where(x => x.Deprecated).Select(x => x.Code)];
        Assert.Empty(Deprecated(Hl7Version.V21));
        Assert.Equal(["G"], Deprecated(Hl7Version.V25));
        Assert.Equal(["B", "G"], Deprecated(Hl7Version.V28));
        Assert.Equal(["B", "C", "D", "E", "G"], Deprecated(Hl7Version.V29));
        Assert.Equal(["B", "C", "D", "E", "G"], Deprecated(Hl7Version.V291));
    }

    [Fact]
    public void Flattens_nested_concepts_and_keeps_the_first_of_a_duplicate_code()
    {
        WriteList(Table("0001", "T", "HL7"));
        WriteCodeSystem("0001", Concept("A", "Parent", nested: Concept("A1", "Child")), Concept("A", "Again"), Concept(""));
        var catalog = Load(out var diagnostics);
        var values = catalog.Tables[0].Values;
        Assert.Equal(["A", "A1"], values.Select(v => v.Code));
        Assert.Equal("Parent", values[0].Display);
        var d = Assert.Single(diagnostics);
        Assert.Equal((ThoDiagnosticCodes.DuplicateCode, "codeSystems/cs-v2-0001.xml"), (d.Code, d.Location));
    }

    [Fact]
    public void Warns_about_missing_and_unlisted_code_systems()
    {
        WriteList(Table("0061", "Check Digit", "HL7"), Table("0001", "Sex", "User"), Table("0002", "Marital", "User", codeSystem: false));
        WriteCodeSystem("0999", Concept("X"));
        _ = Load(out var diagnostics);
        Assert.Equal(
            [(ThoDiagnosticCodes.UnlistedCodeSystem, "codeSystems/cs-v2-0999.xml"), (ThoDiagnosticCodes.MissingCodeSystem, "tables[0061]")],
            diagnostics.Select(d => (d.Code, d.Location!)));
        Assert.All(diagnostics, d => Assert.Equal(Hl7DiagnosticSeverity.Warning, d.Severity));
    }

    [Fact]
    public void Warns_about_unsupported_versions_and_ignores_them()
    {
        WriteList(Table("0001", "T", "HL7", "3.0"));
        WriteCodeSystem("0001", Concept("A", deprecated: "banana"));
        var catalog = Load(out var diagnostics);
        Assert.Null(catalog.Tables[0].Introduced);
        Assert.Null(catalog.Tables[0].Values[0].DeprecatedFrom);
        Assert.Equal([ThoDiagnosticCodes.UnknownVersion, ThoDiagnosticCodes.UnknownVersion], diagnostics.Select(d => d.Code));
    }

    [Fact]
    public void Fails_without_a_table_list()
    {
        var result = ThoImporter.Load(_dir);
        Assert.False(result.IsSuccess);
        Assert.Equal(ThoDiagnosticCodes.MissingTableList, Assert.Single(result.Diagnostics).Code);
    }

    [Theory]
    [InlineData("<not xml")]
    [InlineData("<ValueSet xmlns=\"http://hl7.org/fhir\"/>")]
    [InlineData("<!DOCTYPE CodeSystem [<!ENTITY x \"y\">]><CodeSystem xmlns=\"http://hl7.org/fhir\"/>")]
    public void Rejects_a_table_list_that_is_not_a_code_system(string content)
    {
        File.WriteAllText(Path.Combine(_dir, ThoImporter.TableListFile), content);
        var result = ThoImporter.Load(_dir);
        Assert.False(result.IsSuccess);
        Assert.Equal(ThoDiagnosticCodes.InvalidFile, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void Skips_a_bad_code_system_file_with_an_error_but_keeps_going()
    {
        WriteList(Table("0001", "T", "User", codeSystem: false));
        Directory.CreateDirectory(Path.Combine(_dir, ThoImporter.CodeSystemFolder));
        File.WriteAllText(Path.Combine(_dir, ThoImporter.CodeSystemFolder, "cs-v2-0002.xml"), "<broken");
        var result = ThoImporter.Load(_dir);
        Assert.True(result.IsSuccess);
        Assert.Equal(ThoDiagnosticCodes.InvalidFile, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void The_checksum_changes_when_a_file_changes()
    {
        WriteList(Table("0001", "T", "User"));
        WriteCodeSystem("0001", Concept("A"));
        var first = Load(out _).Source.Checksum;
        Assert.Equal(first, Load(out _).Source.Checksum);
        WriteCodeSystem("0001", Concept("B"));
        Assert.NotEqual(first, Load(out _).Source.Checksum);
    }

    [Fact]
    public void ToIr_refuses_an_unsupported_version()
    {
        WriteList(Table("0001", "T", "User"));
        Assert.Throws<ArgumentException>(() => ThoImporter.ToIr(Load(out _), new Hl7Version("3.0")));
    }

    [Fact]
    public void The_cli_writes_one_valid_file_per_version()
    {
        WriteList(Table("0001", "Sex", "User"), Table("0400", "Newer", "HL7", "2.5", codeSystem: false));
        WriteCodeSystem("0001", Concept("F", "Female"));
        File.WriteAllText(Path.Combine(_dir, "release.txt"), "UTG abc\n");
        var output = Path.Combine(_dir, "out");
        var log = new StringWriter();
        Assert.Equal(0, Cli.Run(["import-tho", _dir, output], log, TextWriter.Null));
        Assert.Equal(15, Directory.GetFiles(output, "*.json").Length);
        var ir = SpecIrJson.ReadFile(Path.Combine(output, "2.4.json")).Value!;
        Assert.Equal("UTG abc", ir.Sources[0].Release);
        Assert.Equal(["0001"], ir.Tables.Select(t => t.Number));
        Assert.Contains("2.5.json: 2 tables, 1 values.", log.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, Cli.Run(["validate-ir", output], TextWriter.Null, TextWriter.Null));
    }

    [Fact]
    public void The_cli_fails_without_a_table_list_and_prints_usage_for_bad_arguments()
    {
        var log = new StringWriter();
        Assert.Equal(1, Cli.Run(["import-tho", _dir, Path.Combine(_dir, "out")], log, TextWriter.Null));
        Assert.Contains(ThoDiagnosticCodes.MissingTableList, log.ToString(), StringComparison.Ordinal);
        Assert.Equal(2, Cli.Run(["import-tho", _dir], TextWriter.Null, TextWriter.Null));
    }

    // Acceptance for the committed sources: the checksums hold, and every version imports and validates.
    [Fact]
    public void The_committed_sources_match_their_checksums()
    {
        var root = Path.Combine(RepoRoot(), "spec-sources");
        var recorded = File.ReadAllLines(Path.Combine(root, "checksums.txt")).Where(l => l.Length > 0).ToList();
        var tho = Directory.EnumerateFiles(Path.Combine(root, "tho"), "*.xml", SearchOption.AllDirectories);
        var actual = ThoImporter.ChecksumLines(root, tho).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(recorded.Where(l => l.Contains("  tho/", StringComparison.Ordinal)).Order(StringComparer.Ordinal), actual);
    }

    [Fact]
    public void The_committed_tho_tables_import_for_every_version()
    {
        var result = ThoImporter.Load(Path.Combine(RepoRoot(), "spec-sources", "tho"));
        Assert.True(result.IsSuccess);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Hl7DiagnosticSeverity.Error);
        var catalog = result.Value!;
        var previous = 0;
        foreach (var version in Hl7Version.Supported)
        {
            var ir = ThoImporter.ToIr(catalog, version);
            Assert.True(SpecIrValidator.IsValid(SpecIrValidator.Validate(ir)), version.Value);
            Assert.True(ir.Tables.Count >= previous, version.Value);
            previous = ir.Tables.Count;
        }

        var v251 = ThoImporter.ToIr(catalog, Hl7Version.V251);
        var sex = v251.Tables.Single(t => t.Number == "0001");
        Assert.Equal(IrTableType.User, sex.Type);
        Assert.Contains(sex.Values, v => v.Code == "F" && v.Display == "Female");
        Assert.Contains(v251.Tables, t => t.Number == "0076" && t.Values.Any(v => v.Code == "ADT"));
    }
}
