using System.Text;
using System.Text.Json;
using Mender.Hl7.CodeGen.Ir;
using Mender.Hl7.Testing;

namespace Mender.Hl7.CodeGen.Tests;

/// <summary>WP-2.1 acceptance: schema tests for the Spec IR format, reader, writer and validator.</summary>
public sealed class SpecIrTests
{
    // CallerFilePath is path-mapped to "/_/" in CI (deterministic builds), so find the project folder from the output folder.
    private static string Golden()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Mender.Hl7.CodeGen.Tests.csproj")))
            {
                return Path.Combine(dir.FullName, "golden", "2.5.1.json");
            }
        }

        throw new InvalidOperationException("The test project folder was not found.");
    }

    private static IReadOnlyList<string> Codes(IrVersion version) =>
        SpecIrValidator.Validate(version).Select(d => d.Code).ToList();

    private static IrVersion Read(string json)
    {
        var result = SpecIrJson.Read(Encoding.UTF8.GetBytes(json));
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        return result.Value;
    }

    [Fact]
    public void The_sample_is_valid()
    {
        var diagnostics = SpecIrValidator.Validate(Samples.V251(), "spec-ir/2.5.1.json");
        Assert.Empty(diagnostics);
        Assert.True(SpecIrValidator.IsValid(diagnostics));
    }

    [Fact]
    public void Writing_is_canonical_and_matches_the_golden_file() =>
        Hl7Assert.MatchesGoldenFile(SpecIrJson.Write(Samples.V251()), Golden());

    [Fact]
    public void Read_then_write_gives_identical_bytes()
    {
        var first = SpecIrJson.WriteBytes(Samples.V251());
        var again = SpecIrJson.WriteBytes(SpecIrJson.Read(first).Value!);

        Assert.Equal(first, again);
        Assert.DoesNotContain((byte)'\r', first);
    }

    [Fact]
    public void Normalise_orders_items_but_keeps_structure_order()
    {
        var normal = SpecIrJson.Normalise(Samples.V251());

        Assert.Equal(["v2db", "v2xml"], normal.Sources.Select(s => s.Id));
        Assert.Equal(["CX", "DTM", "HD", "ID", "IS", "SI", "ST"], normal.DataTypes.Select(t => t.Code));
        Assert.Equal([1, 2, 3, 4], normal.DataTypes.Single(t => t.Code == "CX").Components.Select(c => c.Position));
        Assert.Equal(["EVN", "MSH", "NK1", "PID"], normal.Segments.Select(s => s.Id));
        Assert.Equal(Enumerable.Range(1, 8), normal.Segments.Single(s => s.Id == "PID").Fields.Select(f => f.Seq));
        Assert.Equal(["v2db", "v2xml"], normal.Segments.Single(s => s.Id == "PID").Fields[0].Sources);
        Assert.Equal(["MSH", "EVN", "PID", "NK1", "PROCEDURE"], normal.MessageStructures.Single(m => m.Id == "ADT_A01").Elements.Select(e => e.Name));
        Assert.Equal(["F", "M", "U"], normal.Tables[0].Values.Select(v => v.Code));
    }

    [Theory]
    [InlineData("""{"schemaVersion":1,"version":"2.5.1","sources":[],"surprise":1}""", "surprise")]
    [InlineData("""{"schemaVersion":1,"version":"2.5.1","sources":[{"id":"x","colour":"red"}]}""", "colour")]
    [InlineData("""{"schemaVersion":1,"version":"2.5.1","segments":[{"fields":[{"seq":"three"}]}]}""", "seq")]
    [InlineData("""{"schemaVersion":1,"version":"2.5.1","dataTypes":[{"kind":"Weird"}]}""", "kind")]
    [InlineData("""{"schemaVersion":1,"version":"2.5.1",}""", null)]
    [InlineData("""not json""", null)]
    public void Malformed_files_are_diagnostics(string json, string? where)
    {
        var result = SpecIrJson.Read(Encoding.UTF8.GetBytes(json));

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(IrDiagnosticCodes.InvalidJson, diagnostic.Code);
        if (where is not null)
        {
            Assert.Contains(where, diagnostic.Location ?? string.Empty, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("""{"schemaVersion":2,"version":"2.5.1"}""", IrDiagnosticCodes.UnsupportedSchemaVersion)]
    [InlineData("null", IrDiagnosticCodes.InvalidJson)]
    public void Other_schema_versions_are_refused(string json, string code) =>
        Assert.Equal(code, Assert.Single(SpecIrJson.Read(Encoding.UTF8.GetBytes(json)).Diagnostics).Code);

    [Fact]
    public void ReadFile_reads_the_golden_file() =>
        Assert.Equal("2.5.1", SpecIrJson.ReadFile(Golden()).Value!.Version);

    [Fact]
    public void The_schema_declares_exactly_the_properties_the_writer_uses()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schema", "spec-ir.schema.json")));
        var declared = new HashSet<string>(StringComparer.Ordinal);
        CollectDeclared(schema.RootElement, declared);

        using var written = JsonDocument.Parse(SpecIrJson.Write(Samples.V251()));
        var used = new HashSet<string>(StringComparer.Ordinal);
        CollectUsed(written.RootElement, used);

        Assert.Empty(used.Except(declared));
        Assert.Empty(declared.Except(used));
    }

    [Fact]
    public void Every_schema_object_refuses_unknown_properties()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schema", "spec-ir.schema.json")));
        var objects = 0;
        Walk(schema.RootElement);
        Assert.True(objects >= 12);

        void Walk(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                if (element.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "object")
                {
                    objects++;
                    Assert.True(element.TryGetProperty("additionalProperties", out var extra) && extra.ValueKind == JsonValueKind.False);
                }

                foreach (var property in element.EnumerateObject())
                {
                    Walk(property.Value);
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                {
                    Walk(item);
                }
            }
        }
    }

    [Fact]
    public void The_schema_lists_every_supported_version()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schema", "spec-ir.schema.json")));
        var versions = schema.RootElement.GetProperty("properties").GetProperty("version").GetProperty("enum").EnumerateArray().Select(v => v.GetString());
        Assert.Equal(Mender.Hl7.V2.Hl7Version.Supported.Select(v => v.Value), versions);
    }

    private static void CollectDeclared(JsonElement element, HashSet<string> names)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.Name == "properties")
            {
                foreach (var declared in property.Value.EnumerateObject())
                {
                    names.Add(declared.Name);
                }
            }

            CollectDeclared(property.Value, names);
        }
    }

    private static void CollectUsed(JsonElement element, HashSet<string> names)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                names.Add(property.Name);
                CollectUsed(property.Value, names);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                CollectUsed(item, names);
            }
        }
    }

    public static TheoryData<string, string> Breakages() => new()
    {
        { "version", IrDiagnosticCodes.UnsupportedVersion },
        { "no-sources", IrDiagnosticCodes.NoSources },
        { "duplicate-source", IrDiagnosticCodes.Duplicate },
        { "empty-source-id", IrDiagnosticCodes.MissingValue },
        { "duplicate-segment", IrDiagnosticCodes.Duplicate },
        { "bad-segment-id", IrDiagnosticCodes.InvalidIdentifier },
        { "missing-type-code", IrDiagnosticCodes.MissingValue },
        { "field-gap", IrDiagnosticCodes.InvalidSequence },
        { "field-repeat", IrDiagnosticCodes.Duplicate },
        { "unknown-type", IrDiagnosticCodes.UnknownDataType },
        { "empty-type", IrDiagnosticCodes.MissingValue },
        { "unknown-segment", IrDiagnosticCodes.UnknownSegment },
        { "unknown-structure", IrDiagnosticCodes.UnknownStructure },
        { "unknown-ack-structure", IrDiagnosticCodes.UnknownStructure },
        { "unknown-source", IrDiagnosticCodes.UnknownSource },
        { "no-item-sources", IrDiagnosticCodes.MissingValue },
        { "no-lineage", IrDiagnosticCodes.MissingValue },
        { "no-name", IrDiagnosticCodes.MissingValue },
        { "zero-repetitions", IrDiagnosticCodes.InvalidRepetitions },
        { "negative-length", IrDiagnosticCodes.InvalidLength },
        { "bad-conformance-length", IrDiagnosticCodes.InvalidLength },
        { "primitive-with-components", IrDiagnosticCodes.InvalidDataTypeShape },
        { "composite-without-components", IrDiagnosticCodes.InvalidDataTypeShape },
        { "empty-group", IrDiagnosticCodes.InvalidStructureElement },
        { "segment-with-children", IrDiagnosticCodes.InvalidStructureElement },
        { "bad-group-name", IrDiagnosticCodes.InvalidIdentifier },
        { "empty-structure", IrDiagnosticCodes.InvalidStructureElement },
        { "event-without-messages", IrDiagnosticCodes.MissingValue },
        { "bad-message-type", IrDiagnosticCodes.InvalidIdentifier },
        { "duplicate-message-type", IrDiagnosticCodes.Duplicate },
        { "bad-table-number", IrDiagnosticCodes.InvalidIdentifier },
        { "duplicate-table-value", IrDiagnosticCodes.Duplicate },
        { "empty-table-value", IrDiagnosticCodes.MissingValue },
    };

    [Theory]
    [MemberData(nameof(Breakages))]
    public void Each_rule_reports_its_code(string breakage, string code)
    {
        var broken = Break(Samples.V251(), breakage);
        var diagnostics = SpecIrValidator.Validate(broken);

        Assert.Contains(diagnostics, d => d.Code == code && d.Severity == Mender.Hl7.Hl7DiagnosticSeverity.Error);
        Assert.False(SpecIrValidator.IsValid(diagnostics));
    }

    [Fact]
    public void Unknown_tables_and_recursive_types_are_warnings()
    {
        var v = Samples.V251();
        v.Tables.RemoveAll(t => t.Number == "0300");
        var hd = v.DataTypes.Single(t => t.Code == "HD");
        hd.Components.Add(new IrComponent { Position = 4, Name = "Self", DataType = "CX", Sources = ["v2db"], LineageKey = "c4" });

        var diagnostics = SpecIrValidator.Validate(v);

        Assert.True(SpecIrValidator.IsValid(diagnostics));
        Assert.Contains(diagnostics, d => d.Code == IrDiagnosticCodes.UnknownTable && d.Location == "dataTypes[HD].components[1].table");
        Assert.Contains(diagnostics, d => d.Code == IrDiagnosticCodes.RecursiveDataType);
    }

    [Fact]
    public void A_table_reference_must_be_a_number()
    {
        var v = Samples.V251();
        var pid = v.Segments.Single(s => s.Id == "PID");
        pid.Fields[3] = pid.Fields[3] with { Table = "HL70001" };

        Assert.Contains(IrDiagnosticCodes.InvalidIdentifier, Codes(v));
    }

    [Fact]
    public void Locations_name_the_item()
    {
        var v = Break(Samples.V251(), "unknown-type");
        var diagnostic = SpecIrValidator.Validate(v).Single(d => d.Code == IrDiagnosticCodes.UnknownDataType);
        Assert.Equal("segments[PID].fields[1].dataType", diagnostic.Location);
    }

    [Fact]
    public void The_file_must_be_named_after_its_version()
    {
        Assert.Contains(SpecIrValidator.Validate(Samples.V251(), "spec-ir/2.5.json"), d => d.Code == IrDiagnosticCodes.FileNameMismatch);
    }

    [Fact]
    public void The_command_line_validates_files_and_directories()
    {
        var dir = Directory.CreateTempSubdirectory("spec-ir-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "2.5.1.json"), SpecIrJson.Write(Samples.V251()));
            var output = new StringWriter();
            Assert.Equal(0, Cli.Run(["validate-ir", dir], output, TextWriter.Null));
            Assert.Contains("1 file(s) checked, 0 invalid.", output.ToString(), StringComparison.Ordinal);

            File.WriteAllText(Path.Combine(dir, "2.4.json"), SpecIrJson.Write(Samples.V251()));
            File.WriteAllText(Path.Combine(dir, "2.3.json"), "{");
            output = new StringWriter();
            Assert.Equal(1, Cli.Run(["validate-ir", dir, Path.Combine(dir, "2.5.1.json")], output, TextWriter.Null));
            Assert.Contains(IrDiagnosticCodes.FileNameMismatch, output.ToString(), StringComparison.Ordinal);
            Assert.Contains(IrDiagnosticCodes.InvalidJson, output.ToString(), StringComparison.Ordinal);
            Assert.Contains("4 file(s) checked, 2 invalid.", output.ToString(), StringComparison.Ordinal);

            var usage = new StringWriter();
            Assert.Equal(2, Cli.Run([], TextWriter.Null, usage));
            Assert.Contains("validate-ir", usage.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static IrVersion Break(IrVersion v, string breakage)
    {
        var pid = v.Segments.Single(s => s.Id == "PID");
        var cx = v.DataTypes.Single(t => t.Code == "CX");
        var adt = v.MessageStructures.Single(m => m.Id == "ADT_A01");
        var a01 = v.Events.Single();
        var sex = v.Tables.Single(t => t.Number == "0001");
        switch (breakage)
        {
            case "version": return v with { Version = "3.0" };
            case "no-sources": return v with { Sources = [] };
            case "duplicate-source": v.Sources.Add(new IrSource { Id = "v2db" }); break;
            case "empty-source-id": v.Sources.Add(new IrSource { Id = " " }); break;
            case "duplicate-segment": v.Segments.Add(pid); break;
            case "bad-segment-id": v.Segments.Add(pid with { Id = "pid" }); break;
            case "missing-type-code": v.DataTypes.Add(new IrDataType { Name = "X", Sources = ["v2db"], LineageKey = "x" }); break;
            case "field-gap": pid.Fields.RemoveAll(f => f.Seq == 4); break;
            case "field-repeat": pid.Fields.Add(pid.Fields[0]); break;
            case "unknown-type": pid.Fields[0] = pid.Fields[0] with { DataType = "XYZ" }; break;
            case "empty-type": pid.Fields[0] = pid.Fields[0] with { DataType = string.Empty }; break;
            case "unknown-segment": adt.Elements.Add(new IrStructureElement { Kind = IrElementKind.Segment, Name = "ZZZ" }); break;
            case "unknown-structure": a01.Messages[0] = a01.Messages[0] with { Structure = "ADT_A99" }; break;
            case "unknown-ack-structure": a01.Messages[0] = a01.Messages[0] with { AckStructure = "ACK_X" }; break;
            case "unknown-source": pid.Sources.Add("mystery"); break;
            case "no-item-sources": sex.Sources.Clear(); break;
            case "no-lineage": v.Tables[1] = v.Tables[1] with { LineageKey = string.Empty }; break;
            case "no-name": cx.Components[0] = cx.Components[0] with { Name = string.Empty }; break;
            case "zero-repetitions": pid.Fields[0] = pid.Fields[0] with { MaxRepetitions = 0 }; break;
            case "negative-length": pid.Fields[0] = pid.Fields[0] with { Length = -1 }; break;
            case "bad-conformance-length": cx.Components[0] = cx.Components[0] with { ConformanceLength = "20!" }; break;
            case "primitive-with-components": v.DataTypes[0] = v.DataTypes[0] with { Components = cx.Components }; break;
            case "composite-without-components": v.DataTypes.Add(cx with { Code = "XCN", Components = [] }); break;
            case "empty-group": adt.Elements.Add(new IrStructureElement { Kind = IrElementKind.Group, Name = "EMPTY" }); break;
            case "segment-with-children": adt.Elements[0] = adt.Elements[0] with { Children = [adt.Elements[1]] }; break;
            case "bad-group-name": adt.Elements.Add(new IrStructureElement { Kind = IrElementKind.Group, Name = "bad name", Children = [adt.Elements[0]] }); break;
            case "empty-structure": v.MessageStructures.Add(new IrMessageStructure { Id = "ADT_A02", Sources = ["v2db"], LineageKey = "x" }); break;
            case "event-without-messages": a01.Messages.Clear(); break;
            case "bad-message-type": a01.Messages.Add(new IrEventMessage { MessageType = "ADT_A01", Structure = "ADT_A01" }); break;
            case "duplicate-message-type": a01.Messages.Add(a01.Messages[0]); break;
            case "bad-table-number": v.Tables.Add(sex with { Number = "1" }); break;
            case "duplicate-table-value": sex.Values.Add(sex.Values[0]); break;
            case "empty-table-value": sex.Values.Add(new IrTableValue()); break;
            default: throw new ArgumentOutOfRangeException(nameof(breakage));
        }

        return v;
    }
}
