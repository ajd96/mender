using System.Text;
using static Mender.Hl7.V2.Transform.Tests.TestSupport;

namespace Mender.Hl7.V2.Transform.Tests;

public sealed class LoaderAndFuzzTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mender-xfrm-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Files_load_from_a_trusted_directory()
    {
        var trusted = Directory.CreateDirectory(Path.Combine(_root, "trusted")).FullName;
        var file = Path.Combine(trusted, "t.json");
        File.WriteAllText(file, Definition("""{"set":{"path":"MSH-5","value":"EPR"}}"""));
        var compiler = new TransformCompiler(new TransformCompilerOptions { TrustedDirectories = [trusted] });

        var result = compiler.LoadFile(file);

        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
    }

    [Fact]
    public void Files_outside_trusted_directories_are_refused()
    {
        var trusted = Directory.CreateDirectory(Path.Combine(_root, "trusted")).FullName;
        var outside = Path.Combine(_root, "t.json");
        File.WriteAllText(outside, Definition(string.Empty));
        var compiler = new TransformCompiler(new TransformCompilerOptions { TrustedDirectories = [trusted] });

        Assert.Equal([TransformDiagnosticCodes.UntrustedLocation], Codes(compiler.LoadFile(outside)));
        Assert.Equal([TransformDiagnosticCodes.UntrustedLocation], Codes(compiler.LoadFile(Path.Combine(trusted, "..", "t.json"))));
        Assert.Equal([TransformDiagnosticCodes.UntrustedLocation], Codes(new TransformCompiler().LoadFile(outside)));
    }

    [Fact]
    public void A_sibling_directory_with_the_same_prefix_is_not_trusted()
    {
        var trusted = Directory.CreateDirectory(Path.Combine(_root, "trusted")).FullName;
        var sibling = Directory.CreateDirectory(Path.Combine(_root, "trusted-not")).FullName;
        var file = Path.Combine(sibling, "t.json");
        File.WriteAllText(file, Definition(string.Empty));
        var compiler = new TransformCompiler(new TransformCompilerOptions { TrustedDirectories = [trusted] });
        Assert.Equal([TransformDiagnosticCodes.UntrustedLocation], Codes(compiler.LoadFile(file)));
    }

    [Fact]
    public void A_link_in_a_trusted_directory_to_a_file_outside_is_refused()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // Creating links needs extra rights on Windows.
        }

        var trusted = Directory.CreateDirectory(Path.Combine(_root, "trusted")).FullName;
        var outside = Path.Combine(_root, "real.json");
        File.WriteAllText(outside, Definition(string.Empty));
        var link = Path.Combine(trusted, "link.json");
        File.CreateSymbolicLink(link, outside);
        var compiler = new TransformCompiler(new TransformCompilerOptions { TrustedDirectories = [trusted] });
        Assert.Equal([TransformDiagnosticCodes.UntrustedLocation], Codes(compiler.LoadFile(link)));
    }

    [Fact]
    public void Large_files_are_refused_before_reading()
    {
        var trusted = Directory.CreateDirectory(Path.Combine(_root, "trusted")).FullName;
        var file = Path.Combine(trusted, "big.json");
        File.WriteAllText(file, new string(' ', 2000) + Definition(string.Empty));
        var compiler = new TransformCompiler(new TransformCompilerOptions { TrustedDirectories = [trusted], MaxDefinitionBytes = 1000 });
        Assert.Equal([TransformDiagnosticCodes.DefinitionTooLarge], Codes(compiler.LoadFile(file)));
    }

    /// <summary>
    /// A cheap in-process fuzz pass: random mutations of valid definitions never throw from Compile, and
    /// anything that compiles runs on every synthetic message without throwing. The SharpFuzz harness
    /// (<c>fuzz/</c>, target <c>transform</c>) runs the same check for an hour each night.
    /// </summary>
    [Fact]
    public void Mutated_definitions_never_throw()
    {
        var seeds = new[]
        {
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "lab-in-normalise.json")),
            Definition("""{"forEach":{"path":"PID-3[*]","steps":[{"set":{"path":"PID-3.6","value":"X","when":"PID-3.5 in ['NH','MR'] or not exists PID-3.1"}}]}}"""),
            Definition("""{"add":{"segment":"ZAB","after":"OBX[*]","fields":{"1":"A"}}},{"moveSegment":{"segment":"ZAB","after":"MSH"}},{"move":{"from":"PID-3[2]","to":"PID-4[+]"}}"""),
        };
        const string alphabet = "{}[]\",:'()*+-.0123456789 abcdeinorstwxzMSHPIDOBXZAB=!";
        var random = new Random(4242);
        var compiler = new TransformCompiler();
        var compiled = 0;
        for (var i = 0; i < 3000; i++)
        {
            var text = new StringBuilder(seeds[i % seeds.Length]);
            var mutations = 1 + random.Next(4);
            for (var m = 0; m < mutations && text.Length > 0; m++)
            {
                var at = random.Next(text.Length);
                switch (random.Next(3))
                {
                    case 0:
                        text.Remove(at, 1);
                        break;
                    case 1:
                        text.Insert(at, alphabet[random.Next(alphabet.Length)]);
                        break;
                    default:
                        text[at] = alphabet[random.Next(alphabet.Length)];
                        break;
                }
            }

            var result = compiler.Compile(text.ToString());
            if (!result.IsSuccess)
            {
                Assert.NotEmpty(result.Diagnostics);
                continue;
            }

            compiled++;
            foreach (var er7 in Mender.Hl7.Testing.SyntheticMessages.All)
            {
                using var message = Parse(er7);
                var before = message.ToEr7String();
                var applied = result.Value.Apply(message, TestContext.Current.CancellationToken);
                if (!applied.Succeeded)
                {
                    Assert.Equal(before, message.ToEr7String());
                }
            }
        }

        Assert.True(compiled > 0);
    }
}
