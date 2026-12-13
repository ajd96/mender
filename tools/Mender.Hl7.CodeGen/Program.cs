using Mender.Hl7.CodeGen.Ir;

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

        error.WriteLine("Usage: hl7gen validate-ir <file.json | directory>...");
        return 2;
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
