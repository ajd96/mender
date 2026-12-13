using Mender.Hl7;
using Mender.Hl7.CodeGen.Importers;
using Mender.Hl7.CodeGen.Ir;
using Mender.Hl7.V2;

// hl7gen: the Spec IR and code generator (design section 12). WP-2.1 provides validate-ir; the importers
// and emitters (WP-2.2 to 2.6) add their commands here.
return Cli.Run(args, Console.Out, Console.Error);

/// <summary>The hl7gen command line.</summary>
internal static class Cli
{
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length >= 2 && args[0] == "validate-ir")
        {
            return ValidateIr(args[1..], output);
        }

        if (args.Length == 3 && args[0] == "import-tho")
        {
            return ImportTho(args[1], args[2], output);
        }

        if (args.Length is 3 or 5 && args[0] == "import-v2plus" && (args.Length == 3 || args[3] == "--version"))
        {
            return ImportV2Plus(args[1], args[2], args.Length == 5 ? args[4] : "2.9", output);
        }

        error.WriteLine("Usage: hl7gen validate-ir <file.json | directory>...");
        error.WriteLine("       hl7gen import-tho <tho-directory> <output-directory>");
        error.WriteLine("       hl7gen import-v2plus <v2plus-directory> <output-file.json> [--version 2.9]");
        return 2;
    }

    // Writes the segments and data types of v2+ as one IR file. Unresolved references (types or tables from other
    // sources) are reported but do not stop the file being written: the reconciler (WP-2.5) merges sources.
    private static int ImportV2Plus(string directory, string outputFile, string versionText, TextWriter output)
    {
        var version = new Hl7Version(versionText);
        if (!version.IsSupported)
        {
            output.WriteLine($"{versionText}: not a supported HL7 version.");
            return 2;
        }

        var imported = V2PlusImporter.Import(directory, version, ReadRelease(directory));
        Print(directory, imported.Diagnostics, output);
        if (!imported.TryGetValue(out var ir))
        {
            return 1;
        }

        var problems = SpecIrValidator.Validate(ir).Where(d => d.Code is not (IrDiagnosticCodes.UnknownDataType or IrDiagnosticCodes.UnknownTable)).ToList();
        Print(outputFile, problems, output);
        if (!SpecIrValidator.IsValid(problems))
        {
            return 1;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputFile))!);
        File.WriteAllBytes(outputFile, SpecIrJson.WriteBytes(ir));
        output.WriteLine($"{outputFile}: {ir.Segments.Count} segments, {ir.DataTypes.Count} data types.");
        return 0;
    }

    private static string? ReadRelease(string directory)
    {
        var file = Path.Combine(directory, "release.txt");
        var release = File.Exists(file) ? File.ReadLines(file).FirstOrDefault()?.Trim() : null;
        return string.IsNullOrEmpty(release) ? null : release;
    }

    private static void Print(string file, IEnumerable<Hl7Diagnostic> diagnostics, TextWriter output)
    {
        foreach (var d in diagnostics)
        {
            output.WriteLine($"{file}: {d.Severity.ToString().ToLowerInvariant()} {d.Code} at {d.Location}: {d.Message}");
        }
    }

    // Writes one tables-only IR file per supported version. The release comes from release.txt in the THO folder.
    private static int ImportTho(string thoDirectory, string outputDirectory, TextWriter output)
    {
        var releaseFile = Path.Combine(thoDirectory, "release.txt");
        var release = File.Exists(releaseFile) ? File.ReadLines(releaseFile).FirstOrDefault()?.Trim() : null;
        var loaded = ThoImporter.Load(thoDirectory, string.IsNullOrEmpty(release) ? null : release);
        foreach (var d in loaded.Diagnostics)
        {
            output.WriteLine($"{thoDirectory}: {d.Severity.ToString().ToLowerInvariant()} {d.Code} at {d.Location}: {d.Message}");
        }

        if (!loaded.TryGetValue(out var catalog))
        {
            return 1;
        }

        Directory.CreateDirectory(outputDirectory);
        var failed = 0;
        foreach (var version in Hl7Version.Supported)
        {
            var ir = ThoImporter.ToIr(catalog, version);
            var file = Path.Combine(outputDirectory, version.Value + ".json");
            var diagnostics = SpecIrValidator.Validate(ir, file);
            foreach (var d in diagnostics)
            {
                output.WriteLine($"{file}: {d.Severity.ToString().ToLowerInvariant()} {d.Code} at {d.Location}: {d.Message}");
            }

            if (!SpecIrValidator.IsValid(diagnostics))
            {
                failed++;
                continue;
            }

            File.WriteAllBytes(file, SpecIrJson.WriteBytes(ir));
            output.WriteLine($"{file}: {ir.Tables.Count} tables, {ir.Tables.Sum(t => t.Values.Count)} values.");
        }

        return failed == 0 ? 0 : 1;
    }

    private static int ValidateIr(string[] paths, TextWriter output)
    {
        var files = paths.SelectMany(p => Directory.Exists(p) ? Directory.EnumerateFiles(p, "*.json").Order(StringComparer.Ordinal) : (IEnumerable<string>)[p]).ToList();
        var failed = 0;
        foreach (var file in files)
        {
            var read = SpecIrJson.ReadFile(file);
            var diagnostics = read.TryGetValue(out var version)
                ? SpecIrValidator.Validate(version, file)
                : read.Diagnostics;
            foreach (var d in diagnostics)
            {
                output.WriteLine($"{file}: {d.Severity.ToString().ToLowerInvariant()} {d.Code} at {d.Location}: {d.Message}");
            }

            if (!SpecIrValidator.IsValid(diagnostics))
            {
                failed++;
            }
        }

        output.WriteLine($"{files.Count} file(s) checked, {failed} invalid.");
        return failed == 0 ? 0 : 1;
    }
}
