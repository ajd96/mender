using System.Xml.Linq;

namespace Mender.Hl7.Abstractions.Tests;

/// <summary>
/// Enforces ADR-021: core packages never depend on the optional typed-models track
/// (<c>Mender.Hl7.V2.Model.*</c>, <c>Mender.Hl7.V2.Validation</c>, <c>Mender.Hl7.V2.Xml</c>),
/// directly or through another project.
/// </summary>
public class ArchitectureTests
{
    [Fact]
    public void Core_projects_never_reference_optional_typed_model_packages()
    {
        var graph = ProjectGraph.Load(RepoRoot());

        Assert.NotEmpty(graph.CoreProjects);
        Assert.Contains("Mender.Hl7.V2", graph.CoreProjects);

        var violations = graph.FindViolations();
        Assert.True(violations.Count == 0,
            "Core projects must not depend on optional packages (ADR-021):" + Environment.NewLine +
            string.Join(Environment.NewLine, violations));
    }

    [Theory]
    [InlineData("Mender.Hl7.V2.Model.Common", true)]
    [InlineData("Mender.Hl7.V2.Model.V251", true)]
    [InlineData("Mender.Hl7.V2.Validation", true)]
    [InlineData("Mender.Hl7.V2.Xml", true)]
    [InlineData("Mender.Hl7.V2", false)]
    [InlineData("Mender.Hl7.V2.Ack", false)]
    [InlineData("Mender.Hl7.V2.Transform", false)]
    [InlineData("Mender.Hl7.V2.Xmlish", false)]
    public void Optional_package_names_are_classified(string name, bool optional)
        => Assert.Equal(optional, ProjectGraph.IsOptional(name));

    [Fact]
    public void Indirect_reference_through_another_core_project_is_caught()
    {
        // Transform -> Ack -> Model.Common: Ack is the direct offender, Transform the indirect one.
        var graph = new ProjectGraph(new Dictionary<string, IReadOnlyList<string>>
        {
            ["Mender.Hl7.V2"] = [],
            ["Mender.Hl7.V2.Ack"] = ["Mender.Hl7.V2", "Mender.Hl7.V2.Model.Common"],
            ["Mender.Hl7.V2.Transform"] = ["Mender.Hl7.V2.Ack"],
            ["Mender.Hl7.V2.Model.Common"] = ["Mender.Hl7.V2"],
        });

        var violations = graph.FindViolations();

        Assert.Equal(2, violations.Count);
        Assert.Contains(violations, v => v.StartsWith("Mender.Hl7.V2.Ack ->", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.StartsWith("Mender.Hl7.V2.Transform ->", StringComparison.Ordinal));
        Assert.DoesNotContain(violations, v => v.StartsWith("Mender.Hl7.V2 ->", StringComparison.Ordinal));
    }

    [Fact]
    public void Clean_graph_has_no_violations()
    {
        var graph = new ProjectGraph(new Dictionary<string, IReadOnlyList<string>>
        {
            ["Mender.Hl7.V2"] = [],
            ["Mender.Hl7.V2.Transform"] = ["Mender.Hl7.V2"],
            ["Mender.Hl7.V2.Model.Common"] = ["Mender.Hl7.V2"],
            ["Mender.Hl7.V2.Validation"] = ["Mender.Hl7.V2.Model.Common"],
        });

        Assert.Empty(graph.FindViolations());
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Mender.Hl7.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Could not find Mender.Hl7.sln above the test output folder.");
    }
}

/// <summary>Project and package references of the runtime projects under <c>src/</c>.</summary>
internal sealed class ProjectGraph
{
    private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> _references;

    public ProjectGraph(IReadOnlyDictionary<string, IReadOnlyList<string>> references)
        => _references = references;

    /// <summary>Every project in the graph that is not on the optional track.</summary>
    public IReadOnlyList<string> CoreProjects
        => _references.Keys.Where(p => !IsOptional(p)).OrderBy(p => p, StringComparer.Ordinal).ToList();

    public static bool IsOptional(string name)
        => name.StartsWith("Mender.Hl7.V2.Model.", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Mender.Hl7.V2.Validation", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Mender.Hl7.V2.Xml", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads every <c>src/*/*.csproj</c>. Project references are keyed by file name; package references by id.</summary>
    public static ProjectGraph Load(string repoRoot)
    {
        var references = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var csproj in Directory.EnumerateFiles(Path.Combine(repoRoot, "src"), "*.csproj", SearchOption.AllDirectories))
        {
            var doc = XDocument.Load(csproj);
            var refs = doc.Descendants()
                .Where(e => e.Name.LocalName is "ProjectReference" or "PackageReference")
                .Select(e => (string?)e.Attribute("Include"))
                .Where(include => !string.IsNullOrWhiteSpace(include))
                .Select(include => include!.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetFileNameWithoutExtension(include.Replace('\\', '/'))
                    : include)
                .ToList();
            references[Path.GetFileNameWithoutExtension(csproj)] = refs;
        }

        return new ProjectGraph(references);
    }

    /// <summary>One line per core project that reaches an optional package, with the path taken.</summary>
    public List<string> FindViolations()
    {
        var violations = new List<string>();
        foreach (var project in CoreProjects)
        {
            var path = FindPathToOptional(project, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            if (path is not null)
            {
                violations.Add(project + " -> " + string.Join(" -> ", path));
            }
        }

        return violations;
    }

    private List<string>? FindPathToOptional(string project, HashSet<string> visited)
    {
        if (!visited.Add(project) || !_references.TryGetValue(project, out var refs))
        {
            return null;
        }

        foreach (var reference in refs)
        {
            if (IsOptional(reference))
            {
                return [reference];
            }

            var rest = FindPathToOptional(reference, visited);
            if (rest is not null)
            {
                rest.Insert(0, reference);
                return rest;
            }
        }

        return null;
    }
}
