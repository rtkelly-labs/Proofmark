using System.Collections.Immutable;
using BenchmarkDotNet.Attributes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Generator.Tests.Parity;

namespace Proofmark.Benchmarks;

/// <summary>
/// A test project over Resultful, as a user sets one up: Resultful's source at the parity commit, forwarded by
/// <c>&lt;ProofmarkDocProject&gt;</c>, with its tags registered. The build is measured with the generator off, the
/// generator alone, and the generator then the emit, in the same job, so they compare; then each kind of edit from a
/// driver that has seen the project: a fresh compiler edit (a new compilation, binding on), the same edited compilation
/// again (a best-case control: its semantic caches are warm), a claim changed in a forwarded file, a registration
/// changed, and the editor's edit (implementation output off). Setup checks every operation once against the pin.
/// </summary>
public class CorpusBuildBenchmarks
{
    private const string Forwarded = "rewritten, forwarded";

    // A fresh compiler edit over the whole corpus, binding on, every thread counted: 248 MB on CI with 200 tests bound
    // (ceiling agreed at 300 MB), then 317.5 MB locally once the stand-in binder bound 470; the ceiling is that, about a
    // fifth over. A ceiling, not a target: setup asserts it, so a change that costs more fails the benchmark run. Raise
    // it in the same commit and say why.
    private const long CompilerEditCeiling = 380_000_000;

    private ImmutableArray<AdditionalText> _sources;
    private MetadataReference _resultful = null!;
    private GeneratorDriver _compiler = null!;
    private GeneratorDriver _editor = null!;
    private CSharpCompilation _project = null!;
    private CSharpCompilation _edited = null!;
    private SyntaxTree _registration = null!;
    private SyntaxTree _bodyEdit = null!;
    private SyntaxTree _registrationEdit = null!;
    private AdditionalText _option = null!;
    private AdditionalText _optionEdit = null!;

    /// <summary>Compiles Resultful, runs each driver once over the unedited test project, and checks every operation's work.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _resultful = ResultfulWorkload.Library(Pinned.Sources, Pinned.Platform, CancellationToken.None);
        _sources = ResultfulWorkload.Forwarded(Pinned.Sources);
        _registration = ResultfulWorkload.RegistrationTree();
        _project = Project(_registration);
        _bodyEdit = Pinned.Edit(_registration, "=> default;", "=> default ;");
        _edited = _project.ReplaceSyntaxTree(_registration, _bodyEdit);
        _registrationEdit = Pinned.Edit(_registration, "public static Resultful.Unit Unit", "public static int Seven => 7;\n\n        public static Resultful.Unit Unit");
        _option = _sources.Single(text => text.Path == "/Resultful/Option.cs");
        _optionEdit = new ResultfulWorkload.Text(_option.Path, Pinned.Edit(CSharpSyntaxTree.ParseText(_option.GetText()!), "-- Tee(log) --&gt;", "--  Tee(log) --&gt;").ToString());
        _compiler = Pinned.Work(Forwarded, ResultfulWorkload.Driver(_sources).RunGenerators(_project), "the first run");
        _editor = Pinned.Nothing(ResultfulWorkload.Driver(_sources, new GeneratorDriverOptions(IncrementalGeneratorOutputKind.Implementation)).RunGenerators(_project), "the first run");

        _ = Pinned.Emits(Project(_registration), nameof(BuildOff));
        _ = Pinned.Work(Forwarded, GenerateOn(), nameof(GenerateOn));
        _ = Pinned.Work(Forwarded, ResultfulWorkload.Driver(_sources).RunGeneratorsAndUpdateCompilation(Project(_registration), out var output, out _), nameof(BuildOn));
        _ = Pinned.Emits(output, nameof(BuildOn));
        _ = Pinned.Work(Forwarded, FreshCompilerEdit(), nameof(FreshCompilerEdit));
        _ = Pinned.Work(Forwarded, WarmCompilerEdit(), nameof(WarmCompilerEdit));
        _ = Pinned.Work(Forwarded, ForwardedClaimEdit(), nameof(ForwardedClaimEdit));
        _ = Pinned.Work(Forwarded, RegistrationEdit(), nameof(RegistrationEdit));
        _ = Pinned.Nothing(EditorEdit(), nameof(EditorEdit));

        var allocated = Pinned.LeastAllocated(() => FreshCompilerEdit());
        BenchmarkDotNet.Loggers.ConsoleLogger.Default.WriteLine(BenchmarkDotNet.Loggers.LogKind.Info, $"// a fresh compiler edit allocated {allocated:N0} bytes; its ceiling is {CompilerEditCeiling:N0}");
        if (allocated > CompilerEditCeiling)
        {
            throw new InvalidOperationException($"a fresh compiler edit allocated {allocated:N0} bytes; its ceiling is {CompilerEditCeiling:N0}");
        }
    }

    /// <summary>The test project built without the generator.</summary>
    [Benchmark(Baseline = true)]
    public bool BuildOff() => Pinned.Emits(Project(_registration), nameof(BuildOff));

    /// <summary>The generator alone over a new test project: Resultful's doc claims read, bound and compile-checked.</summary>
    [Benchmark]
    public GeneratorDriver GenerateOn() => ResultfulWorkload.Driver(_sources).RunGenerators(Project(_registration));

    /// <summary>The test project built with the generator: the generator, then the emit with the tests in it.</summary>
    [Benchmark]
    public bool BuildOn()
    {
        _ = ResultfulWorkload.Driver(_sources).RunGeneratorsAndUpdateCompilation(Project(_registration), out var output, out _);
        return Pinned.Emits(output, nameof(BuildOn));
    }

    /// <summary>The compiler after an edit in the test project: a new compilation each time, so binding starts cold.</summary>
    [Benchmark]
    public GeneratorDriver FreshCompilerEdit() => _compiler.RunGenerators(_project.ReplaceSyntaxTree(_registration, _bodyEdit));

    /// <summary>The same edited compilation every time: binding reruns on warm semantic caches. A best-case control.</summary>
    [Benchmark]
    public GeneratorDriver WarmCompilerEdit() => _compiler.RunGenerators(_edited);

    /// <summary>The compiler after a claim's spacing changes in one forwarded file: that file is read again, and binding reruns.</summary>
    [Benchmark]
    public GeneratorDriver ForwardedClaimEdit() => _compiler.ReplaceAdditionalText(_option, _optionEdit).RunGenerators(_project);

    /// <summary>The compiler after a registered class gains a member: what claims can name changes, so binding reruns.</summary>
    [Benchmark]
    public GeneratorDriver RegistrationEdit() => _compiler.RunGenerators(_project.ReplaceSyntaxTree(_registration, _registrationEdit));

    /// <summary>The editor after an edit in the test project: implementation output off, so nothing binds.</summary>
    [Benchmark]
    public GeneratorDriver EditorEdit() => _editor.RunGenerators(_project.ReplaceSyntaxTree(_registration, _bodyEdit));

    private CSharpCompilation Project(SyntaxTree registration) => ResultfulWorkload.TestProject(Pinned.Platform, _resultful, registration);
}
