using BenchmarkDotNet.Attributes;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;

namespace Proofmark.Benchmarks;

/// <summary>
/// The core pipeline over every conformance expression, one stage per benchmark: lex, parse, check against the empty
/// shape, and evaluate. Each operation is the whole corpus, so the numbers are per corpus, not per expression.
/// </summary>
public class ExpressionBenchmarks
{
    private static readonly IReadOnlyDictionary<string, Value> NoBindings = new Dictionary<string, Value>(StringComparer.Ordinal);

    private Source[] _sources = [];
    private ParseResult[] _parsed = [];
    private Expr[] _checkedExpressions = [];

    /// <summary>Lexes and parses the corpus once, keeping what each later stage needs.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _sources = [.. Corpus.Expressions.Select(text => new Source(text))];
        _parsed = [.. _sources.Select(Parser.Parse).Where(parsed => parsed.Succeeded)];
        _checkedExpressions = [.. _parsed.Where(parsed => Checker.Check(parsed, Shape.Empty).Succeeded).Select(parsed => parsed.Expression!)];
    }

    /// <summary>Tokenizes every expression.</summary>
    [Benchmark(Baseline = true)]
    public int Lex()
    {
        var tokens = 0;
        foreach (var source in _sources)
        {
            tokens += Lexer.Tokenize(source).Tokens.Count;
        }

        return tokens;
    }

    /// <summary>Parses every expression, lexing included.</summary>
    [Benchmark]
    public int Parse()
    {
        var parsed = 0;
        foreach (var source in _sources)
        {
            parsed += Parser.Parse(source).Succeeded ? 1 : 0;
        }

        return parsed;
    }

    /// <summary>Checks every expression that parses.</summary>
    [Benchmark]
    public int Check()
    {
        var passed = 0;
        foreach (var parsed in _parsed)
        {
            passed += Checker.Check(parsed, Shape.Empty).Succeeded ? 1 : 0;
        }

        return passed;
    }

    /// <summary>Evaluates every expression that checks.</summary>
    [Benchmark]
    public int Evaluate()
    {
        var errors = 0;
        foreach (var expression in _checkedExpressions)
        {
            errors += Evaluator.Evaluate(expression, NoBindings) is ErrorValue ? 1 : 0;
        }

        return errors;
    }
}
