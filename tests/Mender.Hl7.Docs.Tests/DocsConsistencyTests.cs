using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Mender.Hl7.Transport.File;
using Mender.Hl7.Transport.Mllp;
using Mender.Hl7.V2;
using Mender.Hl7.V2.Anonymisation;
using Mender.Hl7.V2.Transform;

namespace Mender.Hl7.Docs.Tests;

/// <summary>
/// Keeps the Markdown docs in step with the code: every recipe shown in docs/ is the compiled code
/// between the recipe markers in this project, and every diagnostic code is documented.
/// Run with MENDER_ACCEPT_GOLDEN=1 to rewrite the code blocks in docs/ from the recipes.
/// </summary>
public sealed partial class DocsConsistencyTests
{
    private static readonly string Root = FindRoot();

    private static string DocsDir => Path.Combine(Root, "docs");

    [Fact]
    public void Every_recipe_block_in_the_docs_matches_its_compiled_recipe()
    {
        var recipes = Recipes();
        var accept = Environment.GetEnvironmentVariable("MENDER_ACCEPT_GOLDEN") == "1";
        var used = new HashSet<string>(StringComparer.Ordinal);
        var problems = new List<string>();

        foreach (var file in Directory.GetFiles(DocsDir, "*.md"))
        {
            var text = File.ReadAllText(file);
            var rewritten = RecipeBlock().Replace(text, m =>
            {
                var name = m.Groups["name"].Value;
                used.Add(name);
                if (!recipes.TryGetValue(name, out var code))
                {
                    problems.Add($"{Path.GetFileName(file)}: no recipe named '{name}'");
                    return m.Value;
                }

                if (Normalise(m.Groups["code"].Value) != code)
                {
                    problems.Add($"{Path.GetFileName(file)}: recipe '{name}' differs from the test code");
                }

                return $"<!-- recipe: {name} -->\n```csharp\n{code}\n```";
            });

            if (accept && rewritten != text)
            {
                File.WriteAllText(file, rewritten);
            }
        }

        foreach (var name in recipes.Keys.Where(n => !used.Contains(n)))
        {
            problems.Add($"recipe '{name}' is not shown in any doc");
        }

        if (accept)
        {
            problems.RemoveAll(p => p.Contains("differs", StringComparison.Ordinal));
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems) + Environment.NewLine + "Run with MENDER_ACCEPT_GOLDEN=1 to update the docs.");
    }

    [Fact]
    public void Every_diagnostic_code_is_documented()
    {
        var reference = File.ReadAllText(Path.Combine(DocsDir, "diagnostics.md"));
        Type[] codeClasses =
        [
            typeof(Hl7V2DiagnosticCodes),
            typeof(MllpDiagnosticCodes),
            typeof(FileTransportDiagnosticCodes),
            typeof(TransformDiagnosticCodes),
            typeof(AnonymisationDiagnosticCodes),
        ];

        var codes = codeClasses
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();

        Assert.NotEmpty(codes);
        var missing = codes.Where(c => !reference.Contains($"`{c}`", StringComparison.Ordinal)).ToList();
        Assert.True(missing.Count == 0, "Not in docs/diagnostics.md: " + string.Join(", ", missing));
    }

    [Fact]
    public void Relative_links_between_docs_resolve()
    {
        var broken = new List<string>();
        foreach (var file in Directory.GetFiles(DocsDir, "*.md").Append(Path.Combine(Root, "README.md")))
        {
            foreach (Match m in MarkdownLink().Matches(File.ReadAllText(file)))
            {
                var target = m.Groups["target"].Value;
                if (target.Contains("://", StringComparison.Ordinal) || target.StartsWith('#') || target.StartsWith("mailto:", StringComparison.Ordinal))
                {
                    continue;
                }

                var path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, target.Split('#')[0]));
                if (!File.Exists(path) && !Directory.Exists(path))
                {
                    broken.Add($"{Path.GetFileName(file)} -> {target}");
                }
            }
        }

        Assert.True(broken.Count == 0, string.Join(Environment.NewLine, broken));
    }

    private static Dictionary<string, string> Recipes()
    {
        var recipes = new Dictionary<string, string>(StringComparer.Ordinal);
        var dir = Path.Combine(Root, "tests", "Mender.Hl7.Docs.Tests");
        foreach (var file in Directory.GetFiles(dir, "*.cs"))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var start = lines[i].Trim();
                if (!start.StartsWith("// recipe: ", StringComparison.Ordinal))
                {
                    continue;
                }

                var name = start["// recipe: ".Length..].Trim();
                var body = new List<string>();
                for (i++; i < lines.Length && lines[i].Trim() != "// end recipe"; i++)
                {
                    body.Add(lines[i]);
                }

                Assert.True(i < lines.Length, $"recipe '{name}' in {Path.GetFileName(file)} has no end marker");
                Assert.True(recipes.TryAdd(name, Dedent(body)), $"recipe '{name}' is defined twice");
            }
        }

        return recipes;
    }

    private static string Dedent(List<string> lines)
    {
        var indent = lines.Where(l => l.Trim().Length > 0).Min(l => l.Length - l.TrimStart().Length);
        var sb = new StringBuilder();
        foreach (var line in lines)
        {
            sb.Append(line.Length >= indent ? line[indent..].TrimEnd() : line.Trim()).Append('\n');
        }

        return sb.ToString().TrimEnd('\n');
    }

    private static string Normalise(string code) => code.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Mender.Hl7.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Mender.Hl7.sln not found above the test output directory.");
    }

    [GeneratedRegex(@"<!-- recipe: (?<name>[a-z0-9-]+) -->\r?\n```csharp\r?\n(?<code>.*?)```", RegexOptions.Singleline)]
    private static partial Regex RecipeBlock();

    [GeneratedRegex(@"\]\((?<target>[^)\s]+)\)")]
    private static partial Regex MarkdownLink();
}
