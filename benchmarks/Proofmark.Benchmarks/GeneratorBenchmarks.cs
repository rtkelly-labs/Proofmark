using System.Collections.Immutable;
using BenchmarkDotNet.Attributes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Generator.Tests.Parity;

namespace Proofmark.Benchmarks;

/// <summary>
/// The claim generator over Resultful compiled as the project itself, so its doc claims are its own members', with
/// binding on (the project references xUnit v3 and Proofmark.Testing, and registers Resultful's factories): a cold
/// run, then each kind of edit from a driver that has seen the unedited project, as the compiler runs it (tests
/// generated, binding on) and as the editor runs it (implementation output off, so nothing binds). Each edit builds a
/// fresh compilation, as both do, so no semantic work is served from an earlier run's caches. Setup checks every
/// operation once against the pin (<see cref="Pinned"/>).
/// </summary>
public class GeneratorBenchmarks
{
    private const string Own = "rewritten, own";
    private const string Edited = "/Resultful/Option.cs";

    private ImmutableArray<SyntaxTree> _trees;
    private CSharpCompilation _project = null!;
    private GeneratorDriver _compiler = null!;
    private GeneratorDriver _editor = null!;
    private SyntaxTree _file = null!;
    private SyntaxTree _bodyEdit = null!;
    private SyntaxTree _claimEdit = null!;
    private SyntaxTree _newFile = null!;

    /// <summary>Parses the project and its edited files, runs each driver once, and checks every operation's work.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _trees = ResultfulWorkload.Trees(Pinned.Sources, CancellationToken.None);
        _project = Project(_trees);
        _compiler = Pinned.Work(Own, ResultfulWorkload.Driver([]).RunGenerators(_project), "the first run");
        _editor = Pinned.Nothing(ResultfulWorkload.Driver([], new GeneratorDriverOptions(IncrementalGeneratorOutputKind.Implementation)).RunGenerators(_project), "the first run");
        _file = _trees.Single(tree => tree.FilePath == Edited);
        _bodyEdit = Pinned.Edit(_file, "return value;", "return (value);");
        _claimEdit = Pinned.Edit(_file, "-- Tee(log) --&gt;", "--  Tee(log) --&gt;");
        _newFile = CSharpSyntaxTree.ParseText("namespace Resultful;\n\ninternal static class Unrelated\n{\n    public const int Value = 1;\n}\n", ResultfulWorkload.Parse, path: "/Resultful/Unrelated.cs");

        _ = Pinned.Work(Own, Cold(), nameof(Cold));
        _ = Pinned.Work(Own, ResultfulWorkload.Driver([]).RunGeneratorsAndUpdateCompilation(Project(_trees), out var output, out _), "a build");
        _ = Pinned.Emits(output, "a build");
        _ = Pinned.Work(Own, CompilerEditBody(), nameof(CompilerEditBody));
        _ = Pinned.Work(Own, CompilerEditClaim(), nameof(CompilerEditClaim));
        _ = Pinned.Work(Own, CompilerAddFile(), nameof(CompilerAddFile));
        _ = Pinned.Nothing(EditorEditBody(), nameof(EditorEditBody));
        _ = Pinned.Nothing(EditorEditClaim(), nameof(EditorEditClaim));
    }

    /// <summary>A first run, as in a command-line build: a new driver over a new compilation; binding and the tests' compile check included.</summary>
    [Benchmark(Baseline = true)]
    public GeneratorDriver Cold() => ResultfulWorkload.Driver([]).RunGenerators(Project(_trees));

    /// <summary>The compiler after an edit inside a method body of a file with claims: binding reruns.</summary>
    [Benchmark]
    public GeneratorDriver CompilerEditBody() => _compiler.RunGenerators(_project.ReplaceSyntaxTree(_file, _bodyEdit));

    /// <summary>The compiler after an edit inside a claim.</summary>
    [Benchmark]
    public GeneratorDriver CompilerEditClaim() => _compiler.RunGenerators(_project.ReplaceSyntaxTree(_file, _claimEdit));

    /// <summary>The compiler after a file without claims is added.</summary>
    [Benchmark]
    public GeneratorDriver CompilerAddFile() => _compiler.RunGenerators(_project.AddSyntaxTrees(_newFile));

    /// <summary>The editor after an edit inside a method body: with implementation output off, no step runs.</summary>
    [Benchmark]
    public GeneratorDriver EditorEditBody() => _editor.RunGenerators(_project.ReplaceSyntaxTree(_file, _bodyEdit));

    /// <summary>The editor after an edit inside a claim.</summary>
    [Benchmark]
    public GeneratorDriver EditorEditClaim() => _editor.RunGenerators(_project.ReplaceSyntaxTree(_file, _claimEdit));

    internal static CSharpCompilation Project(ImmutableArray<SyntaxTree> trees) =>
        ResultfulWorkload.OwnProject(trees, Pinned.Platform, ResultfulWorkload.RegistrationTree());
}
