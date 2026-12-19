using Proofmark.Expressions;

namespace Proofmark.Cel.Tests.Oracle;

/// <summary>Reachable syntax error states, 1-token off-path mutations, and random token/character fuzzing.</summary>
internal static class ErrorWalker
{
    public sealed record CodeExample(string Code, string StrictExample, string SpecExample, bool StrictReachable, string? StrictObserved, bool SpecReachable, string? SpecObserved);

    private static readonly (string Code, string Strict, string Spec)[] Examples =
    [
        ("PM0101", "a & b", "a & b"),
        ("PM0102", "'tea", "'tea"),
        ("PM0103", "1 +", "1 +"),
        ("PM0104", "(1 + 2", "(1 + 2"),
        ("PM0105", "a b", "a b"),
        ("PM0106", "9223372036854775808", "9223372036854775808"),
        ("PM0107", "'\\q'", "'\\q'"),
        ("PM0108", "if", "if"),
        ("PM0109", MakeDeepParens(251), MakeDeepParens(251)),
        ("PM0110", "a = 1", "a = 1"),
        ("PM0111", "for x in xs", "for x in xs"),
        ("PM0112", "a.true", "a.true"),
        ("PM0113", "Msg{a: 1}", "Msg{a: 1}"),
        ("PM0114", ". + 1", ". + 1"),
        ("PM0115", "1e999", "1e999"),
        ("PM0116", "a.?b()", "a.?b()"),
        ("PM0401", "xs.all(x)", "xs.all(x)"),
        ("PM0402", "has(a)", "has(a)"),
        ("PM0403", "f(a: 1, 2)", "f(a: 1, 2)"),
        ("PM0404", "f(a: 1, a: 2)", "f(a: 1, a: 2)"),
        ("PM0407", "x => x", "x => x"),
        ("PM0408", "f((a, a) => a)", "f((a, a) => a)"),
        ("PM0409", "f(a: 1)", "f(a: 1)"),
        ("PM0410", "f(x => x)", "f(x => x)"),
        ("PM0411", "m.all(k, k, true)", "m.all(k, k, true)"),
    ];

    private static string MakeDeepParens(int depth) => new string('(', depth) + "1" + new string(')', depth);

    public static List<CodeExample> Reachability(CelOracle oracle)
    {
        var result = new List<CodeExample>();
        foreach (var (code, strict, spec) in Examples)
        {
            var strictParsed = oracle.Check(new Source(strict));
            var strictObserved = strictParsed.Diagnostics is [var strictParsedFirst, ..] ? strictParsedFirst.Code : null;
            var specParsed = oracle.Check(new Source(spec), Mode.Spec);
            var specObserved = specParsed.Diagnostics is [var specParsedFirst, ..] ? specParsedFirst.Code : null;
            result.Add(new CodeExample(code, strict, spec, strictObserved == code, strictObserved, specObserved == code, specObserved));
        }

        return result;
    }

    public sealed class Results(Func<string, ParseOutcome> verify)
    {
        public int Parsed { get; private set; }
        public int Rejected { get; private set; }

        public void Check(string text)
        {
            var result = verify(text);
            if (result.Succeeded)
            {
                Parsed++;
                return;
            }

            Rejected++;
            if (result.Diagnostics is not [{ Code: { Length: 6 } code }, ..] ||
                !(code.StartsWith("PM01", StringComparison.Ordinal) || code.StartsWith("PM04", StringComparison.Ordinal)))
            {
                throw new InvalidOperationException($"Unexpected refusal for [{text}] {string.Join(" ", result.Diagnostics)}");
            }
        }
    }

    private static readonly string[] Pool =
    [
        "x", "1", "1u", "1.5", "\"s\"", "b\"s\"", "true", "false", "null", "in",
        "+", "-", "*", "/", "%", "!", "==", "!=", "<", "<=", ">", ">=", "&&", "||",
        "?", ":", ".", ",", "(", ")", "[", "]", "{", "}", "=", "=>", "#", "`a-b`",
        "if", "for", "has", "!=", ".", "map", "all", "exists_one", "optMap", "transformList",
        "9223372036854775808", "1e999", "\"\\q\"", "\"unclosed"
    ];

    public static Results WalkOffPath(IReadOnlyList<(string Word, List<string> Tokens)> baseWords, int maxBases, Func<string, ParseOutcome> verify)
    {
        var results = new Results(verify);
        foreach (var (_, tokens) in baseWords.Take(maxBases))
        {
            for (var i = 0; i < tokens.Count; i++)
            {
                foreach (var replacement in Pool)
                {
                    if (replacement == tokens[i])
                    {
                        continue;
                    }

                    var mutated = tokens.ToArray();
                    mutated[i] = replacement;
                    results.Check(string.Join(" ", mutated));
                }

                var deleted = tokens.Where((_, at) => at != i).ToArray();
                results.Check(string.Join(" ", deleted));
            }

            for (var i = 0; i <= tokens.Count; i++)
            {
                foreach (var inserted in Pool.Take(18))
                {
                    List<string> list = [.. tokens.Take(i), inserted, .. tokens.Skip(i)];
                    results.Check(string.Join(" ", list));
                }
            }
        }

        return results;
    }

    public static Results Fuzz(int tokenCases, int charCases, Func<string, ParseOutcome> verify, int seed = 99)
    {
        var random = new SampleSequence(seed);
        var results = new Results(verify);
        for (var n = 0; n < tokenCases; n++)
        {
            var count = random.Next(1, 14);
            var tokens = new List<string>(count);
            for (var i = 0; i < count; i++)
            {
                tokens.Add(Pool[random.Next(Pool.Length)]);
            }

            results.Check(string.Join(" ", tokens));
        }

        const string chars = "abcXYZ0129_+-*/%!=<>&|?:.,()[]{}'\"`\\ \n#@";
        for (var n = 0; n < charCases; n++)
        {
            var count = random.Next(1, 36);
            var buffer = new char[count];
            for (var i = 0; i < count; i++)
            {
                buffer[i] = chars[random.Next(chars.Length)];
            }

            results.Check(new string(buffer));
        }

        return results;
    }
}
