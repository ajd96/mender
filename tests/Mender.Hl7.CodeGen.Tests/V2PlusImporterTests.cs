using System.Text.Json;
using System.Text.Json.Nodes;
using Mender.Hl7.CodeGen.Importers;
using Mender.Hl7.CodeGen.Ir;
using Mender.Hl7.V2;

namespace Mender.Hl7.CodeGen.Tests;

/// <summary>WP-2.4: importing v2+ segments and data types into the Spec IR (synthetic fixtures; the real files are HL7-licensed and kept local).</summary>
public sealed class V2PlusImporterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mender-v2plus-").FullName;

    public V2PlusImporterTests() => Directory.CreateDirectory(Path.Combine(_dir, V2PlusImporter.SegmentFolder));

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static JsonObject Ext(string name, JsonNode value) => new() { ["url"] = "http://hl7.org/v2/StructureDefinition/" + name, ["valueCode"] = value };

    private static JsonObject Element(
        string path,
        string? name,
        string? type,
        string? usage = "O",
        JsonNode? max = null,
        int? length = null,
        (JsonNode Length, bool? NoTruncate)? conformance = null,
        string? table = null,
        JsonNode? element = null)
    {
        var e = new JsonObject { ["id"] = path, ["path"] = path, ["min"] = 0 };
        if (name is not null)
        {
            e["short"] = name;
        }

        if (max is not null)
        {
            e["max"] = max;
        }

        if (type is not null)
        {
            e["type"] = new JsonArray(new JsonObject { ["code"] = type });
        }

        if (element is not null)
        {
            e["code"] = new JsonArray(new JsonObject { ["system"] = "http://hl7.org/v2/CodeSystem/DataElements", ["code"] = element });
        }

        if (table is not null)
        {
            e["binding"] = new JsonObject { ["strength"] = "required", ["valueSet"] = table };
        }

        var exts = new JsonArray();
        if (usage is not null)
        {
            exts.Add(Ext("optionality", usage));
        }

        if (length is not null)
        {
            exts.Add(new JsonObject { ["url"] = "http://hl7.org/v2/StructureDefinition/length", ["extension"] = new JsonArray(new JsonObject { ["url"] = "min", ["valueInteger"] = 1 }, new JsonObject { ["url"] = "max", ["valueInteger"] = length }) });
        }

        if (conformance is { } c)
        {
            var subs = new JsonArray(new JsonObject { ["url"] = "length", ["valueInteger"] = c.Length });
            if (c.NoTruncate is { } nt)
            {
                subs.Add(new JsonObject { ["url"] = "noTruncate", ["valueBoolean"] = nt });
            }

            exts.Add(new JsonObject { ["url"] = "http://hl7.org/v2/StructureDefinition/conformance-length", ["extension"] = subs });
        }

        e["extension"] = exts;
        return e;
    }

    private void Write(string folder, string file, string id, string title, params JsonObject[] elements)
    {
        var all = new JsonArray(new JsonObject { ["id"] = id, ["path"] = id, ["short"] = title, ["min"] = 0, ["max"] = "*" });
        foreach (var e in elements)
        {
            all.Add(e);
        }

        var doc = new JsonObject { ["resourceType"] = "StructureDefinition", ["id"] = id, ["differential"] = new JsonObject { ["element"] = all } };
        Directory.CreateDirectory(Path.Combine(_dir, folder));
        File.WriteAllText(Path.Combine(_dir, folder, file), doc.ToJsonString());
    }

    private void WriteBasics()
    {
        Write(V2PlusImporter.PrimitiveFolder, "ST.json", "ST", "String");
        Write(V2PlusImporter.PrimitiveFolder, "SI.json", "SI", "Sequence ID");
        Write(
            V2PlusImporter.CompositeFolder,
            "cx.json",
            "CX",
            "extended composite ID",
            Element("CX.1", "ID Number", "http://hl7.org/v2/StructureDefinition/ST", "R", "1", conformance: (15, true)),
            Element("CX.2", "Check Digit", "http://hl7.org/v2/StructureDefinition/ST", "O", "1", conformance: ("4", false), table: "http://terminology.hl7.org/ValueSet/v2-0061"),
            Element("CX.3", "Gone", null, "W", null));
        Write(
            V2PlusImporter.SegmentFolder,
            "PID.json",
            "PID",
            "Patient Identification",
            Element("PID.1-setId", "Set ID - PID", "SI", "O", "1", length: 4, element: 104),
            Element("PID.2-patientId", "Patient ID", null, "W", "0", element: 105),
            Element("PID.3-patientIdentifierList", "Patient Identifier List", "CX", "R", "*", element: "106"),
            Element("PID.4-administrativeSex", "Administrative Sex", "CWE", "C(R/X)", 1, table: "http://terminology.hl7.org/ValueSet/v2-0001"));
        File.WriteAllText(Path.Combine(_dir, V2PlusImporter.VariesFile.Replace('/', Path.DirectorySeparatorChar)), """{"resourceType":"StructureDefinition","id":"Varies","differential":{"element":[{"id":"Varies","path":"Varies","short":"Variable data type"}]}}""");
    }

    private IrVersion Import(out IReadOnlyList<Hl7Diagnostic> diagnostics, Hl7Version? version = null)
    {
        var result = V2PlusImporter.Import(_dir, version ?? Hl7Version.V29, "test");
        diagnostics = result.Diagnostics;
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        return result.Value!;
    }

    [Fact]
    public void Imports_segments_and_data_types()
    {
        WriteBasics();
        var ir = Import(out var diagnostics);
        Assert.Empty(diagnostics);
        Assert.Equal("2.9", ir.Version);
        Assert.Equal(("v2plus", "test"), (ir.Sources[0].Id, ir.Sources[0].Release));
        Assert.Matches("^[0-9a-f]{64}$", ir.Sources[0].Checksum);
        Assert.Equal(["CX", "SI", "ST", "Varies"], ir.DataTypes.Select(t => t.Code));
        Assert.Equal(IrDataTypeKind.Primitive, ir.DataTypes.Single(t => t.Code == "Varies").Kind);
        Assert.Equal("String", ir.DataTypes.Single(t => t.Code == "ST").Name);

        var cx = ir.DataTypes[0];
        Assert.Equal((IrDataTypeKind.Composite, "extended composite ID"), (cx.Kind, cx.Name));
        Assert.Equal(
            [("ID Number", "ST", IrUsage.R, "15=", (string?)null, "CX.1"), ("Check Digit", "ST", IrUsage.O, "4#", "0061", "CX.2"), ("Gone", null, IrUsage.W, null, null, "CX.3")],
            cx.Components.Select(c => (c.Name, c.DataType, c.Usage, c.ConformanceLength, c.Table, c.LineageKey)));

        var pid = Assert.Single(ir.Segments);
        Assert.Equal(("PID", "Patient Identification", "PID"), (pid.Id, pid.Name, pid.LineageKey));
        Assert.Equal([1, 2, 3, 4], pid.Fields.Select(f => f.Seq));
        var f1 = pid.Fields[0];
        Assert.Equal(("SI", IrUsage.O, 1, 4, "104", "104"), (f1.DataType, f1.Usage, f1.MaxRepetitions, f1.Length, f1.DataElementId, f1.LineageKey));
        Assert.Equal((null, IrUsage.W, 1), (pid.Fields[1].DataType, pid.Fields[1].Usage, pid.Fields[1].MaxRepetitions));
        Assert.Equal((IrUsage.R, IrField.Unbounded, "106"), (pid.Fields[2].Usage, pid.Fields[2].MaxRepetitions, pid.Fields[2].DataElementId));
        Assert.Equal((IrUsage.C, "0001", "CWE"), (pid.Fields[3].Usage, pid.Fields[3].Table, pid.Fields[3].DataType));
    }

    [Fact]
    public void The_result_validates_apart_from_references_to_other_sources()
    {
        WriteBasics();
        var codes = SpecIrValidator.Validate(Import(out _)).Select(d => (d.Code, d.Location)).ToList();
        Assert.Contains((IrDiagnosticCodes.UnknownDataType, "segments[PID].fields[4].dataType"), codes);
        Assert.All(codes, c => Assert.True(c.Code is IrDiagnosticCodes.UnknownDataType or IrDiagnosticCodes.UnknownTable, c.ToString()));
    }

    [Fact]
    public void Withdrawn_fields_need_no_data_type_but_others_do()
    {
        Write(
            V2PlusImporter.SegmentFolder,
            "ZZZ.json",
            "ZZZ",
            "Test",
            Element("ZZZ.1", "No type", null, "O", "1"),
            Element("ZZZ.2", "Withdrawn by max", null, "O", "0"),
            Element("ZZZ.3", null, "ST", "-", "1"),
            Element("ZZZ.4", "No max", "ST", "O", max: null),
            Element("ZZZ.5", "Bad max", "ST", null, "lots"));
        var ir = Import(out var diagnostics);
        Assert.Equal(
            [
                (V2PlusDiagnosticCodes.MissingDataType, "segment/segments/ZZZ.json#ZZZ.1"),
                (V2PlusDiagnosticCodes.UnknownUsage, "segment/segments/ZZZ.json#ZZZ.3"),
                (V2PlusDiagnosticCodes.InvalidCardinality, "segment/segments/ZZZ.json#ZZZ.4"),
                (V2PlusDiagnosticCodes.UnknownUsage, "segment/segments/ZZZ.json#ZZZ.5"),
                (V2PlusDiagnosticCodes.InvalidCardinality, "segment/segments/ZZZ.json#ZZZ.5"),
            ],
            diagnostics.Select(d => (d.Code, d.Location!)));
        var fields = ir.Segments[0].Fields;
        Assert.Equal(IrUsage.W, fields[1].Usage);
        Assert.Equal(("ZZZ-3", IrUsage.O, "ZZZ-3"), (fields[2].Name, fields[2].Usage, fields[2].LineageKey));
        var errors = SpecIrValidator.Validate(ir).Where(d => d.Severity == Hl7DiagnosticSeverity.Error).ToList();
        var missing = Assert.Single(errors, d => d.Code == IrDiagnosticCodes.MissingValue);
        Assert.Equal("segments[ZZZ].fields[1].dataType", missing.Location);
    }

    [Fact]
    public void Skips_bad_files_and_bad_elements()
    {
        File.WriteAllText(Path.Combine(_dir, V2PlusImporter.SegmentFolder, "broken.json"), "{ not json");
        File.WriteAllText(Path.Combine(_dir, V2PlusImporter.SegmentFolder, "array.json"), "[]");
        File.WriteAllText(Path.Combine(_dir, V2PlusImporter.SegmentFolder, "other.json"), """{"resourceType":"CodeSystem","id":"ABC"}""");
        File.WriteAllText(Path.Combine(_dir, V2PlusImporter.SegmentFolder, "empty.json"), """{"resourceType":"StructureDefinition","id":"ABC","differential":{"element":[]}}""");
        Write(V2PlusImporter.SegmentFolder, "Hxx.json", "Hxx", "Template");
        Write(V2PlusImporter.SegmentFolder, "ZZY.json", "ZZY", "Test", Element("ZZY.segment", "x", "ST"), Element("OTHER.1", "x", "ST", max: "1"), Element("ZZY.1", "ok", "ST", max: "1"), Element("ZZY.1-again", "dup", "ST", max: "1"));
        var ir = Import(out var diagnostics);
        Assert.Equal(5, diagnostics.Count(d => d.Code == V2PlusDiagnosticCodes.InvalidFile));
        Assert.Equal(3, diagnostics.Count(d => d.Code == V2PlusDiagnosticCodes.InvalidElement));
        Assert.Equal(["ok"], Assert.Single(ir.Segments).Fields.Select(f => f.Name));
    }

    [Fact]
    public void Ignores_bindings_that_are_not_v2_tables_and_lengths_that_are_not_positive()
    {
        Write(
            V2PlusImporter.SegmentFolder,
            "ZZX.json",
            "ZZX",
            "Test",
            Element("ZZX.1", "a", "ST", max: "1", table: "http://example.org/ValueSet/x", length: 0, conformance: (0, true)),
            Element("ZZX.2", "b", "ST", max: "1", table: "http://terminology.hl7.org/ValueSet/v2-abc", conformance: ("x", null)),
            Element("ZZX.3", "c", "ST", max: "1", conformance: (7, null)));
        var fields = Import(out _).Segments[0].Fields;
        Assert.All(fields.Take(2), f => Assert.Equal((null, null, null), (f.Table, f.Length, f.ConformanceLength)));
        Assert.Equal("7=", fields[2].ConformanceLength);
    }

    [Fact]
    public void Fails_on_a_folder_that_is_not_a_v2plus_source()
    {
        var result = V2PlusImporter.Import(Path.Combine(_dir, "nowhere"), Hl7Version.V29);
        Assert.False(result.IsSuccess);
        Assert.Equal(V2PlusDiagnosticCodes.NotASourceFolder, Assert.Single(result.Diagnostics).Code);
        Assert.Throws<ArgumentException>(() => V2PlusImporter.Import(_dir, new Hl7Version("3.0")));
    }

    [Fact]
    public void The_checksum_covers_the_files_read()
    {
        WriteBasics();
        var first = Import(out _).Sources[0].Checksum;
        Write(V2PlusImporter.PrimitiveFolder, "ST.json", "ST", "Changed");
        Assert.NotEqual(first, Import(out _).Sources[0].Checksum);
    }

    [Fact]
    public void The_cli_writes_the_file_and_reports_references_only_as_warnings()
    {
        WriteBasics();
        File.WriteAllText(Path.Combine(_dir, "release.txt"), "v2ig abc\n");
        var output = Path.Combine(_dir, "out", "2.9.1.json");
        var log = new StringWriter();
        Assert.Equal(0, Cli.Run(["import-v2plus", _dir, output, "--version", "2.9.1"], log, TextWriter.Null));
        var ir = SpecIrJson.ReadFile(output).Value!;
        Assert.Equal(("2.9.1", "v2ig abc"), (ir.Version, ir.Sources[0].Release));
        Assert.Contains("1 segments, 4 data types.", log.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(IrDiagnosticCodes.UnknownDataType, log.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_cli_fails_on_bad_input()
    {
        var log = new StringWriter();
        Assert.Equal(2, Cli.Run(["import-v2plus", _dir, "x.json", "--version", "3.0"], log, TextWriter.Null));
        Assert.Equal(2, Cli.Run(["import-v2plus", _dir, "x.json", "--other", "2.9"], TextWriter.Null, TextWriter.Null));
        Assert.Equal(1, Cli.Run(["import-v2plus", Path.Combine(_dir, "nowhere"), "x.json"], log, TextWriter.Null));

        Write(V2PlusImporter.SegmentFolder, "ZZW.json", "ZZW", "Test", Element("ZZW.1", "No type", null, "O", "1"));
        log = new StringWriter();
        Assert.Equal(1, Cli.Run(["import-v2plus", _dir, Path.Combine(_dir, "bad.json")], log, TextWriter.Null));
        Assert.Contains(IrDiagnosticCodes.MissingValue, log.ToString(), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_dir, "bad.json")));
    }

    [Fact]
    public void Varies_is_a_valid_data_type_code_in_the_ir()
    {
        var json = SpecIrJson.Write(new IrVersion
        {
            Version = "2.9",
            Sources = [new IrSource { Id = "s" }],
            DataTypes = [new IrDataType { Code = "Varies", Name = "Variable", Sources = ["s"], LineageKey = "Varies" }],
        });
        var ir = SpecIrJson.Read(System.Text.Encoding.UTF8.GetBytes(json)).Value!;
        Assert.Empty(SpecIrValidator.Validate(ir));
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("Varies", doc.RootElement.GetProperty("dataTypes")[0].GetProperty("code").GetString());
    }
}
