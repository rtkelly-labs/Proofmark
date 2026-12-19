namespace Proofmark.Oracle;

internal sealed record MutationReport(int Mutations, int Accepted, int Rejected);
internal static class ErrorWalker
{
    private static readonly string[] Pool =
    [
        "x", "1", "1u", "1.5", "\"s\"", "b\"s\"", "true", "false", "null", "in",
        "+", "-", "*", "/", "%", "!", "==", "!=", "<", "<=", ">", ">=", "&&", "||",
        "?", ":", ".", ",", "(", ")", "[", "]", "{", "}", "=", "=>", "#", "`a-b`",
        "if", "for", "has", "map", "all", "exists_one", "optMap", "transformList",
        "9223372036854775808", "1e999", "\"\\q\"", "\"unclosed"
    ];
    public static MutationReport Mutate(IEnumerable<string> seeds, int maxSeeds, Func<string, ParseOutcome> verify)
    {
        var mutations = 0;
        var accepted = 0;
        var rejected = 0;
        void Check(string text)
        {
            mutations++;
            if (verify(text).Succeeded)
            {
                accepted++;
            }
            else
            {
                rejected++;
            }
        }
        foreach (var seed in seeds.Take(maxSeeds))
        {
            var tokens = seed.Split(' ');
            for (var i = 0; i < tokens.Length; i++)
            {
                foreach (var replacement in Pool)
                {
                    if (replacement == tokens[i])
                    {
                        continue;
                    }
                    var mutated = tokens.ToArray();
                    mutated[i] = replacement;
                    Check(string.Join(" ", mutated));
                }
                Check(string.Join(" ", tokens.Where((_, at) => at != i)));
            }
            for (var i = 0; i <= tokens.Length; i++)
            {
                foreach (var inserted in Pool.Take(18))
                {
                    Check(string.Join(" ", [.. tokens.Take(i), inserted, .. tokens.Skip(i)]));
                }
            }
        }
        return new MutationReport(mutations, accepted, rejected);
    }
}
