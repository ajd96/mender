using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mender.Hl7.CodeGen.Ir;
using Mender.Hl7.V2;

namespace Mender.Hl7.CodeGen.Importers;

/// <summary>
/// Imports segments and data types from the v2+ StructureDefinitions (design section 12): the
/// <c>input/sourceOfTruth</c> folder of HL7's v2ig repository. v2+ is an informative draft centred on v2.9, so the
/// result is a cross-check source for the reconciler (WP-2.5), not a complete version.
/// </summary>
/// <remarks>
/// Only codes, names, optionality, repetition, lengths, tables and data element ids are imported; definitions and
/// comments are not (HL7 licence, design section 12). Message structures and events are not imported: v2+ splits
/// structures into variants (<c>ADT_A01-A</c>) and does not yet link events to messages (decision of 2026-12-13).
/// v2+ files are HL7-licensed, so they stay local (<c>spec-sources/v2plus/</c> is git-ignored).
/// </remarks>
public static partial class V2PlusImporter
{
    /// <summary>The source id v2+ items cite.</summary>
    public const string SourceId = "v2plus";

    /// <summary>The folder of segment definitions, relative to the source folder.</summary>
    public const string SegmentFolder = "segment/segments";

    /// <summary>The folder of composite data type definitions, relative to the source folder.</summary>
    public const string CompositeFolder = "data-type/complex/complex-data-types";

    /// <summary>The folder of primitive data type definitions, relative to the source folder.</summary>
    public const string PrimitiveFolder = "data-type/primitive/primitives";

    /// <summary>The definition of the <c>Varies</c> data type, relative to the source folder.</summary>
    public const string VariesFile = "data-type/Varies.json";

    private const string TablePrefix = "http://terminology.hl7.org/ValueSet/v2-";

    [GeneratedRegex("^[A-Z][A-Z0-9]{2}$")]
    private static partial Regex SegmentId();

    [GeneratedRegex("^([A-Z][A-Z0-9_]{1,7}|Varies)$")]
    private static partial Regex DataTypeCode();

    [GeneratedRegex(@"^(?<id>[A-Za-z0-9_]+)\.(?<seq>[1-9][0-9]*)(-[A-Za-z0-9_]+)?$")]
    private static partial Regex ElementPath();

    [GeneratedRegex("^[0-9]{4,5}$")]
    private static partial Regex TableNumber();

    /// <summary>Imports a v2+ source folder as the segments and data types of one HL7 version.</summary>
    /// <param name="directory">The v2+ <c>sourceOfTruth</c> folder.</param>
    /// <param name="version">The version to label the IR with; v2+ is centred on 2.9.</param>
    /// <param name="release">The release to record on the IR source, e.g. the v2ig commit; null for none.</param>
    public static Result<IrVersion> Import(string directory, Hl7Version version, string? release = null)
    {
        ArgumentNullException.ThrowIfNull(directory);
        if (!version.IsSupported)
        {
            throw new ArgumentException("The HL7 version is not supported.", nameof(version));
        }

        if (!Directory.Exists(Path.Combine(directory, SegmentFolder)))
        {
            return Result<IrVersion>.Failure(Hl7Diagnostic.Error(V2PlusDiagnosticCodes.NotASourceFolder, "The folder is not a v2+ source folder: it has no segment/segments folder.", SegmentFolder));
        }

        var run = new Run(directory);
        var segments = run.Files(SegmentFolder).Select(run.Segment).OfType<IrSegment>().ToList();
        var types = run.Files(PrimitiveFolder).Select(f => run.DataType(f, IrDataTypeKind.Primitive))
            .Concat(run.Files(CompositeFolder).Select(f => run.DataType(f, IrDataTypeKind.Composite)))
            .OfType<IrDataType>()
            .ToList();
        var varies = Path.Combine(directory, VariesFile);
        if (File.Exists(varies) && run.DataType(varies, IrDataTypeKind.Primitive) is { } v)
        {
            types.Add(v);
        }

        var source = new IrSource { Id = SourceId, Release = release, Checksum = run.Checksum() };
        var ir = SpecIrJson.Normalise(new IrVersion { Version = version.Value, Sources = [source], Segments = segments, DataTypes = types });
        return Result<IrVersion>.Success(ir, run.Diagnostics);
    }

    private sealed class Run(string directory)
    {
        private readonly List<string> _read = [];

        public List<Hl7Diagnostic> Diagnostics { get; } = [];

        public IEnumerable<string> Files(string folder)
        {
            var path = Path.Combine(directory, folder);
            return Directory.Exists(path) ? Directory.EnumerateFiles(path, "*.json").Order(StringComparer.Ordinal) : [];
        }

        public IrSegment? Segment(string file)
        {
            if (Load(file, SegmentId()) is not { } loaded)
            {
                return null;
            }

            using var doc = loaded.Document;
            var fields = new List<IrField>();
            foreach (var (seq, e, at) in Elements(doc.RootElement, loaded.Id, loaded.Name))
            {
                var usage = Usage(e, at);
                var max = MaxRepetitions(e, at, out var withdrawn);
                var dataElement = DataElementId(e);
                fields.Add(new IrField
                {
                    Seq = seq,
                    Name = Short(e) ?? $"{loaded.Id}-{seq}",
                    DataType = DataTypeOf(e, withdrawn ? IrUsage.W : usage, at),
                    Usage = withdrawn ? IrUsage.W : usage,
                    MaxRepetitions = max,
                    Length = Length(e),
                    ConformanceLength = ConformanceLength(e),
                    Table = Table(e),
                    DataElementId = dataElement,
                    Sources = [SourceId],
                    LineageKey = dataElement ?? $"{loaded.Id}-{seq}",
                });
            }

            return new IrSegment { Id = loaded.Id, Name = Short(doc.RootElement.GetProperty("differential").GetProperty("element")[0]) ?? loaded.Id, Fields = fields, Sources = [SourceId], LineageKey = loaded.Id };
        }

        public IrDataType? DataType(string file, IrDataTypeKind kind)
        {
            if (Load(file, DataTypeCode()) is not { } loaded)
            {
                return null;
            }

            using var doc = loaded.Document;
            var components = new List<IrComponent>();
            if (kind == IrDataTypeKind.Composite)
            {
                foreach (var (position, e, at) in Elements(doc.RootElement, loaded.Id, loaded.Name))
                {
                    var usage = Usage(e, at);
                    MaxRepetitions(e, at, out var withdrawn, report: false);
                    usage = withdrawn ? IrUsage.W : usage;
                    components.Add(new IrComponent
                    {
                        Position = position,
                        Name = Short(e) ?? $"{loaded.Id}.{position}",
                        DataType = DataTypeOf(e, usage, at),
                        Usage = usage,
                        Length = Length(e),
                        ConformanceLength = ConformanceLength(e),
                        Table = Table(e),
                        Sources = [SourceId],
                        LineageKey = $"{loaded.Id}.{position}",
                    });
                }
            }

            var first = doc.RootElement.TryGetProperty("differential", out var d) && d.TryGetProperty("element", out var els) && els.GetArrayLength() > 0 ? els[0] : default;
            var name = first.ValueKind == JsonValueKind.Object ? Short(first) : null;
            return new IrDataType { Code = loaded.Id, Name = name ?? loaded.Id, Kind = kind, Components = components, Sources = [SourceId], LineageKey = loaded.Id };
        }

        public string Checksum()
        {
            var manifest = new StringBuilder();
            foreach (var line in ThoImporter.ChecksumLines(directory, _read).Order(StringComparer.Ordinal))
            {
                manifest.Append(line).Append('\n');
            }

            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(manifest.ToString())));
        }

        private (JsonDocument Document, string Id, string Name)? Load(string file, Regex idPattern)
        {
            var name = Path.GetRelativePath(directory, file).Replace('\\', '/');
            JsonDocument? doc = null;
            try
            {
                doc = JsonDocument.Parse(File.ReadAllBytes(file), new JsonDocumentOptions { MaxDepth = 64 });
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object
                    && Str(root, "resourceType") == "StructureDefinition"
                    && Str(root, "id") is { } id
                    && idPattern.IsMatch(id)
                    && root.TryGetProperty("differential", out var differential)
                    && differential.TryGetProperty("element", out var elements)
                    && elements.ValueKind == JsonValueKind.Array
                    && elements.GetArrayLength() > 0)
                {
                    _read.Add(file);
                    return (doc, id, name);
                }
            }
            catch (JsonException)
            {
            }

            doc?.Dispose();
            Diagnostics.Add(Hl7Diagnostic.Warning(V2PlusDiagnosticCodes.InvalidFile, "The file is not a v2+ StructureDefinition with a valid id.", name));
            return null;
        }

        private List<(int Seq, JsonElement Element, string At)> Elements(JsonElement root, string id, string file)
        {
            var result = new List<(int, JsonElement, string)>();
            var seen = new HashSet<int>();
            foreach (var e in root.GetProperty("differential").GetProperty("element").EnumerateArray().Skip(1))
            {
                var path = e.ValueKind == JsonValueKind.Object ? Str(e, "path") : null;
                var match = path is null ? Match.Empty : ElementPath().Match(path);
                if (!match.Success || match.Groups["id"].Value != id
                    || !int.TryParse(match.Groups["seq"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var seq) || !seen.Add(seq))
                {
                    Diagnostics.Add(Hl7Diagnostic.Warning(V2PlusDiagnosticCodes.InvalidElement, "The element path is not ID.n or ID.n-name, or repeats a position.", file));
                    continue;
                }

                result.Add((seq, e, $"{file}#{id}.{seq}"));
            }

            return result;
        }

        private IrUsage Usage(JsonElement e, string at)
        {
            var code = Extension(e, "optionality") is { } optionality ? Str(optionality, "valueCode") : null;
            switch (code)
            {
                case "R": return IrUsage.R;
                case "RE": return IrUsage.RE;
                case "O": return IrUsage.O;
                case "C": return IrUsage.C;
                case "CE": return IrUsage.CE;
                case "X": return IrUsage.X;
                case "B": return IrUsage.B;
                case "W": return IrUsage.W;
            }

            // Conditional with explicit outcomes, e.g. C(R/X), is still conditional.
            if (code is not null && code.StartsWith("C(", StringComparison.Ordinal))
            {
                return IrUsage.C;
            }

            Diagnostics.Add(Hl7Diagnostic.Warning(V2PlusDiagnosticCodes.UnknownUsage, "The optionality code is not one the IR has.", at));
            return IrUsage.O;
        }

        // max "0" marks a withdrawn element; "*" is unbounded. Components never repeat, so a missing max is only
        // reported for fields.
        private int MaxRepetitions(JsonElement e, string at, out bool withdrawn, bool report = true)
        {
            withdrawn = false;
            var max = e.TryGetProperty("max", out var m) ? m : default;
            var text = max.ValueKind switch
            {
                JsonValueKind.String => max.GetString(),
                JsonValueKind.Number => max.GetRawText(),
                _ => null,
            };
            if (text == "*")
            {
                return IrField.Unbounded;
            }

            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
            {
                withdrawn = n == 0;
                return Math.Max(n, 1);
            }

            if (report)
            {
                Diagnostics.Add(Hl7Diagnostic.Warning(V2PlusDiagnosticCodes.InvalidCardinality, "The field has no valid max cardinality.", at));
            }

            return 1;
        }

        private string? DataTypeOf(JsonElement e, IrUsage usage, string at)
        {
            if (e.TryGetProperty("type", out var types) && types.ValueKind == JsonValueKind.Array && types.GetArrayLength() > 0 && Str(types[0], "code") is { Length: > 0 } code)
            {
                var slash = code.LastIndexOf('/');
                return slash >= 0 ? code[(slash + 1)..] : code;
            }

            if (usage != IrUsage.W)
            {
                Diagnostics.Add(Hl7Diagnostic.Warning(V2PlusDiagnosticCodes.MissingDataType, "The element is not withdrawn but has no data type.", at));
            }

            return null;
        }

        private static string? DataElementId(JsonElement e)
        {
            if (e.TryGetProperty("code", out var codes) && codes.ValueKind == JsonValueKind.Array && codes.GetArrayLength() > 0
                && codes[0].ValueKind == JsonValueKind.Object && codes[0].TryGetProperty("code", out var c))
            {
                var text = c.ValueKind == JsonValueKind.Number ? c.GetRawText() : c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                return string.IsNullOrEmpty(text) ? null : text;
            }

            return null;
        }

        private static int? Length(JsonElement e) =>
            Extension(e, "length") is { } ext && SubInt(ext, "max") is { } max and > 0 ? max : null;

        // HL7: "n=" must not be truncated, "n#" may be truncated.
        private static string? ConformanceLength(JsonElement e)
        {
            if (Extension(e, "conformance-length") is not { } ext || SubInt(ext, "length") is not { } length || length <= 0)
            {
                return null;
            }

            var noTruncate = Sub(ext, "noTruncate") is { } nt && nt.TryGetProperty("valueBoolean", out var b) && b.ValueKind == JsonValueKind.False ? false : true;
            return length.ToString(CultureInfo.InvariantCulture) + (noTruncate ? "=" : "#");
        }

        private static string? Table(JsonElement e)
        {
            if (e.TryGetProperty("binding", out var binding) && binding.ValueKind == JsonValueKind.Object && Str(binding, "valueSet") is { } vs
                && vs.StartsWith(TablePrefix, StringComparison.Ordinal))
            {
                var number = vs[TablePrefix.Length..];
                return TableNumber().IsMatch(number) ? number : null;
            }

            return null;
        }

        private static string? Short(JsonElement e) => Str(e, "short")?.Trim() is { Length: > 0 } s ? s : null;

        private static JsonElement? Extension(JsonElement e, string name)
        {
            if (e.TryGetProperty("extension", out var exts) && exts.ValueKind == JsonValueKind.Array)
            {
                foreach (var ext in exts.EnumerateArray())
                {
                    if (Str(ext, "url") is { } url && url.EndsWith("/" + name, StringComparison.Ordinal))
                    {
                        return ext;
                    }
                }
            }

            return null;
        }

        private static JsonElement? Sub(JsonElement ext, string url)
        {
            if (ext.TryGetProperty("extension", out var subs) && subs.ValueKind == JsonValueKind.Array)
            {
                foreach (var sub in subs.EnumerateArray())
                {
                    if (Str(sub, "url") == url)
                    {
                        return sub;
                    }
                }
            }

            return null;
        }

        // Some v2+ files write integers as strings.
        private static int? SubInt(JsonElement ext, string url)
        {
            if (Sub(ext, url) is not { } sub || !sub.TryGetProperty("valueInteger", out var v))
            {
                return null;
            }

            return v.ValueKind switch
            {
                JsonValueKind.Number when v.TryGetInt32(out var n) => n,
                JsonValueKind.String when int.TryParse(v.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) => n,
                _ => null,
            };
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
