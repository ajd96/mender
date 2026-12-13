using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mender.Hl7.CodeGen.Ir;

/// <summary>Reads and writes Spec IR files. Writing is deterministic: same IR, same bytes.</summary>
public static class SpecIrJson
{
    /// <summary>
    /// Reads one version file. Unknown properties, wrong types and an unsupported <c>schemaVersion</c> are
    /// diagnostics, not exceptions. The result is not validated; call <see cref="SpecIrValidator.Validate"/>.
    /// </summary>
    public static Result<IrVersion> Read(ReadOnlySpan<byte> utf8Json)
    {
        IrVersion? version;
        try
        {
            version = JsonSerializer.Deserialize(utf8Json, SpecIrJsonContext.Default.IrVersion);
        }
        catch (JsonException ex)
        {
            return Result<IrVersion>.Failure(Hl7Diagnostic.Error(
                IrDiagnosticCodes.InvalidJson,
                "The file is not valid Spec IR JSON.",
                ex.Path ?? (ex.LineNumber is { } line ? "line " + (line + 1) : null)));
        }

        if (version is null)
        {
            return Result<IrVersion>.Failure(Hl7Diagnostic.Error(IrDiagnosticCodes.InvalidJson, "The file is not valid Spec IR JSON."));
        }

        if (version.SchemaVersion != IrVersion.CurrentSchemaVersion)
        {
            return Result<IrVersion>.Failure(Hl7Diagnostic.Error(
                IrDiagnosticCodes.UnsupportedSchemaVersion,
                "This version of hl7gen reads Spec IR schema version 1 only.",
                "schemaVersion"));
        }

        return Result<IrVersion>.Success(version);
    }

    /// <summary>Reads one version file from disk.</summary>
    public static Result<IrVersion> ReadFile(string path) => Read(File.ReadAllBytes(path));

    /// <summary>
    /// Writes a version as indented UTF-8 JSON with <c>\n</c> line ends, after putting every list in its canonical
    /// order (see <see cref="Normalise"/>), so regenerating unchanged input gives an identical file.
    /// </summary>
    public static string Write(IrVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        var json = JsonSerializer.Serialize(Normalise(version), SpecIrJsonContext.Default.IrVersion);
        return json.ReplaceLineEndings("\n") + "\n";
    }

    /// <summary>The bytes <see cref="Write"/> produces.</summary>
    public static byte[] WriteBytes(IrVersion version) => Encoding.UTF8.GetBytes(Write(version));

    /// <summary>
    /// A copy with lists in canonical order: sources, data types, segments, structures, events and tables by
    /// id; fields by sequence; components by position; table values by code; source ids on items sorted.
    /// Structure elements keep their order, because it is meaningful.
    /// </summary>
    public static IrVersion Normalise(IrVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return version with
        {
            Sources = [.. version.Sources.OrderBy(s => s.Id, StringComparer.Ordinal)],
            DataTypes = [.. version.DataTypes.OrderBy(t => t.Code, StringComparer.Ordinal).Select(t => t with
            {
                Sources = Sorted(t.Sources),
                Components = [.. t.Components.OrderBy(c => c.Position).Select(c => c with { Sources = Sorted(c.Sources) })],
            })],
            Segments = [.. version.Segments.OrderBy(s => s.Id, StringComparer.Ordinal).Select(s => s with
            {
                Sources = Sorted(s.Sources),
                Fields = [.. s.Fields.OrderBy(f => f.Seq).Select(f => f with { Sources = Sorted(f.Sources) })],
            })],
            MessageStructures = [.. version.MessageStructures.OrderBy(m => m.Id, StringComparer.Ordinal).Select(m => m with { Sources = Sorted(m.Sources) })],
            Events = [.. version.Events.OrderBy(e => e.Code, StringComparer.Ordinal).Select(e => e with
            {
                Sources = Sorted(e.Sources),
                Messages = [.. e.Messages.OrderBy(m => m.MessageType, StringComparer.Ordinal).ThenBy(m => m.Structure, StringComparer.Ordinal)],
            })],
            Tables = [.. version.Tables.OrderBy(t => t.Number, StringComparer.Ordinal).Select(t => t with
            {
                Sources = Sorted(t.Sources),
                Values = [.. t.Values.OrderBy(v => v.Code, StringComparer.Ordinal)],
            })],
        };
    }

    private static List<string> Sorted(List<string> ids) => [.. ids.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
}

/// <summary>Source-generated JSON metadata for the Spec IR (no reflection).</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    ReadCommentHandling = JsonCommentHandling.Disallow,
    AllowTrailingCommas = false)]
[JsonSerializable(typeof(IrVersion))]
internal sealed partial class SpecIrJsonContext : JsonSerializerContext;
