using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Mender.Hl7.CodeGen.Ir;
using Mender.Hl7.V2;

namespace Mender.Hl7.CodeGen.Importers;

/// <summary>
/// Imports the terminology.hl7.org (THO) v2 tables (design section 12): the table list <c>v2-tables.xml</c> and
/// one FHIR CodeSystem per table in <c>codeSystems/</c>, as kept in HL7's UTG repository under
/// <c>input/sourceOfTruth/v2</c>. THO is CC0 (public domain). Only codes, display names, table names and types are
/// imported; definitions and comments are not.
/// </summary>
/// <remarks>
/// THO records the version each table was introduced in and, for some values, the version they were deprecated in.
/// It does not record when a value was added, so a table carries all its current values in every version it exists
/// in. A value whose status is deprecated, retired or backwards-compatible, with no deprecation version, is treated
/// as deprecated from 2.9, the release THO's v2 content follows. The reconciler (WP-2.5) corrects both from the
/// HL7 v2 database.
/// </remarks>
public static class ThoImporter
{
    /// <summary>The source id THO items cite.</summary>
    public const string SourceId = "tho";

    /// <summary>The name of the table list file.</summary>
    public const string TableListFile = "v2-tables.xml";

    /// <summary>The folder of per-table code system files.</summary>
    public const string CodeSystemFolder = "codeSystems";

    private const string Fhir = "http://hl7.org/fhir";
    private const string CodeSystemPrefix = "http://terminology.hl7.org/CodeSystem/v2-";
    private static readonly XNamespace Ns = Fhir;
    private static readonly Hl7Version DeprecatedByDefaultFrom = Hl7Version.V29;

    /// <summary>
    /// Reads a THO folder. Fails only when the table list is missing or unreadable; problems with single tables are
    /// warnings on the result.
    /// </summary>
    /// <param name="directory">The folder that holds <c>v2-tables.xml</c> and <c>codeSystems/</c>.</param>
    /// <param name="release">The release to record on the IR source, e.g. the UTG commit; null for none.</param>
    public static Result<ThoCatalog> Load(string directory, string? release = null)
    {
        ArgumentNullException.ThrowIfNull(directory);
        var listPath = Path.Combine(directory, TableListFile);
        if (!File.Exists(listPath))
        {
            return Result<ThoCatalog>.Failure(Hl7Diagnostic.Error(ThoDiagnosticCodes.MissingTableList, "The folder has no v2-tables.xml table list.", TableListFile));
        }

        var files = new List<string> { listPath };
        var codeSystemDir = Path.Combine(directory, CodeSystemFolder);
        if (Directory.Exists(codeSystemDir))
        {
            files.AddRange(Directory.EnumerateFiles(codeSystemDir, "*.xml").Order(StringComparer.Ordinal));
        }

        var diagnostics = new List<Hl7Diagnostic>();
        var list = ReadCodeSystem(listPath, TableListFile, diagnostics);
        if (list is null)
        {
            return Result<ThoCatalog>.Failure(diagnostics);
        }

        var tables = new SortedDictionary<string, ThoTable>(StringComparer.Ordinal);
        var skipped = new HashSet<string>(StringComparer.Ordinal);
        foreach (var concept in Concepts(list))
        {
            var table = ReadTable(concept, diagnostics);
            if (table is not null)
            {
                tables[table.Number] = table;
            }
            else
            {
                skipped.Add(Value(concept, "code") ?? string.Empty);
            }
        }

        var seenCodeSystems = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files.Skip(1))
        {
            var name = CodeSystemFolder + "/" + Path.GetFileName(file);
            var root = ReadCodeSystem(file, name, diagnostics);
            if (root is null)
            {
                continue;
            }

            var url = Value(root, "url") ?? string.Empty;
            var number = url.StartsWith(CodeSystemPrefix, StringComparison.Ordinal) ? url[CodeSystemPrefix.Length..] : string.Empty;
            if (skipped.Contains(number))
            {
                continue;
            }

            if (!tables.TryGetValue(number, out var table))
            {
                diagnostics.Add(Hl7Diagnostic.Warning(ThoDiagnosticCodes.UnlistedCodeSystem, "The code system is for a table the table list does not have.", name));
                continue;
            }

            seenCodeSystems.Add(number);
            ReadValues(root, table, name, diagnostics);
        }

        foreach (var table in tables.Values)
        {
            // THO has no values for most user-defined and external tables, so only an HL7 table is worth a warning.
            if (table.Type == IrTableType.Hl7 && table.HasCodeSystem && !seenCodeSystems.Contains(table.Number))
            {
                diagnostics.Add(Hl7Diagnostic.Warning(ThoDiagnosticCodes.MissingCodeSystem, "The table list names a code system the folder does not have.", $"tables[{table.Number}]"));
            }
        }

        var source = new IrSource { Id = SourceId, Release = release, Checksum = Checksum(directory, files) };
        return Result<ThoCatalog>.Success(new ThoCatalog(source, [.. tables.Values]), diagnostics);
    }

    /// <summary>Builds the tables-only IR for one HL7 version from a loaded catalog.</summary>
    /// <param name="catalog">The THO tables.</param>
    /// <param name="version">A supported HL7 version.</param>
    public static IrVersion ToIr(ThoCatalog catalog, Hl7Version version)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (!version.IsSupported)
        {
            throw new ArgumentException("The HL7 version is not supported.", nameof(version));
        }

        var tables = new List<IrTable>();
        foreach (var table in catalog.Tables)
        {
            if (table.Introduced is { } introduced && version < introduced)
            {
                continue;
            }

            tables.Add(new IrTable
            {
                Number = table.Number,
                Name = table.Name,
                Type = table.Type,
                Sources = [SourceId],
                LineageKey = table.Number,
                Values = [.. table.Values.Select(v => new IrTableValue { Code = v.Code, Display = v.Display, Deprecated = v.DeprecatedFrom is { } from && version >= from })],
            });
        }

        return SpecIrJson.Normalise(new IrVersion { Version = version.Value, Sources = [catalog.Source], Tables = tables });
    }

    private static XElement? ReadCodeSystem(string path, string name, List<Hl7Diagnostic> diagnostics)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 64 * 1024 * 1024 };
        try
        {
            using var reader = XmlReader.Create(path, settings);
            var root = XDocument.Load(reader).Root;
            if (root is not null && root.Name == Ns + "CodeSystem")
            {
                return root;
            }
        }
        catch (XmlException)
        {
        }

        diagnostics.Add(Hl7Diagnostic.Error(ThoDiagnosticCodes.InvalidFile, "The file is not a well-formed FHIR CodeSystem.", name));
        return null;
    }

    private static ThoTable? ReadTable(XElement concept, List<Hl7Diagnostic> diagnostics)
    {
        var number = Value(concept, "code") ?? string.Empty;
        var at = $"tables[{number}]";
        var typeText = Property(concept, "v2-table-type");
        IrTableType type;
        switch (typeText)
        {
            case "HL7" or "HL7-EXT":
                type = IrTableType.Hl7;
                break;
            case "User":
                type = IrTableType.User;
                break;
            case "Externally defined" or "Imported":
                type = IrTableType.External;
                break;
            case "no longer used":
                return null;
            default:
                diagnostics.Add(Hl7Diagnostic.Warning(ThoDiagnosticCodes.UnknownTableType, "The table type is not one the importer knows.", at));
                return null;
        }

        return new ThoTable
        {
            Number = number,
            Name = (Value(concept, "display") ?? number).Trim(),
            Type = type,
            Introduced = ParseVersion(Property(concept, "v2-version-tbl-introduced"), at, diagnostics),
            HasCodeSystem = Property(concept, "v2-cs-uri") is not null,
        };
    }

    private static void ReadValues(XElement root, ThoTable table, string name, List<Hl7Diagnostic> diagnostics)
    {
        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var concept in Concepts(root))
        {
            var code = Value(concept, "code");
            if (string.IsNullOrEmpty(code))
            {
                continue;
            }

            if (!codes.Add(code))
            {
                diagnostics.Add(Hl7Diagnostic.Warning(ThoDiagnosticCodes.DuplicateCode, "The code system has the same code twice.", name));
                continue;
            }

            var deprecatedFrom = ParseVersion(Property(concept, "v2-table-deprecated"), name, diagnostics);
            if (deprecatedFrom is null && Property(concept, "status") is "deprecated" or "retired" or "B")
            {
                deprecatedFrom = DeprecatedByDefaultFrom;
            }

            var display = Value(concept, "display")?.Trim();
            table.Values.Add(new ThoValue(code, string.IsNullOrEmpty(display) ? null : display, deprecatedFrom));
        }
    }

    private static Hl7Version? ParseVersion(string? text, string at, List<Hl7Diagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var version = new Hl7Version(text.Trim());
        if (version.IsSupported)
        {
            return version;
        }

        diagnostics.Add(Hl7Diagnostic.Warning(ThoDiagnosticCodes.UnknownVersion, "The HL7 version is not one Mender supports.", at));
        return null;
    }

    // Concepts can nest (hierarchical code systems); every level is a value.
    private static IEnumerable<XElement> Concepts(XElement root) => root.Descendants(Ns + "concept");

    private static string? Value(XElement element, string child) => element.Element(Ns + child)?.Attribute("value")?.Value;

    private static string? Property(XElement concept, string code)
    {
        foreach (var property in concept.Elements(Ns + "property"))
        {
            if (Value(property, "code") == code)
            {
                return property.Elements().FirstOrDefault(e => e.Name.LocalName.StartsWith("value", StringComparison.Ordinal))?.Attribute("value")?.Value;
            }
        }

        return null;
    }

    // SHA-256 over the "sha256  relative/path" lines of every file, in ordinal path order, so the IR records exactly
    // which files it came from (the same lines as spec-sources/checksums.txt).
    private static string Checksum(string directory, List<string> files)
    {
        var manifest = new StringBuilder();
        foreach (var line in ChecksumLines(directory, files).Order(StringComparer.Ordinal))
        {
            manifest.Append(line).Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(manifest.ToString())));
    }

    /// <summary>The <c>sha256  path</c> lines for files under a folder, with paths relative to it and <c>/</c> separators.</summary>
    /// <param name="directory">The folder the paths are relative to.</param>
    /// <param name="files">The files.</param>
    public static IEnumerable<string> ChecksumLines(string directory, IEnumerable<string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        foreach (var file in files)
        {
            var relative = Path.GetRelativePath(directory, file).Replace('\\', '/');
            yield return $"{Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)))}  {relative}";
        }
    }
}

/// <summary>The THO v2 tables, read by <see cref="ThoImporter.Load"/>.</summary>
/// <param name="Source">The IR source entry for the files read.</param>
/// <param name="Tables">The tables, by number.</param>
public sealed record ThoCatalog(IrSource Source, IReadOnlyList<ThoTable> Tables);

/// <summary>One THO v2 table.</summary>
public sealed class ThoTable
{
    /// <summary>The table number, e.g. <c>0001</c>.</summary>
    public required string Number { get; init; }

    /// <summary>The table name.</summary>
    public required string Name { get; init; }

    /// <summary>Who maintains the values.</summary>
    public IrTableType Type { get; init; }

    /// <summary>The version the table was introduced in; null if THO does not say.</summary>
    public Hl7Version? Introduced { get; init; }

    /// <summary>True when the table list names a code system for the table.</summary>
    public bool HasCodeSystem { get; init; }

    /// <summary>The values, in file order.</summary>
    public List<ThoValue> Values { get; } = [];
}

/// <summary>One value of a THO v2 table.</summary>
/// <param name="Code">The code.</param>
/// <param name="Display">The display text; null if none.</param>
/// <param name="DeprecatedFrom">The first version the value is deprecated in; null if it is not deprecated.</param>
public sealed record ThoValue(string Code, string? Display, Hl7Version? DeprecatedFrom);
