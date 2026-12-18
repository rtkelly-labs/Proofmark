using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Proofmark.Fuzz;

/// <summary>
/// The seed corpus of every target, read from the repository: the vendored conformance data (cel-spec textprotos,
/// Cucumber's Gherkin files) and the string literals of the suites, so a new scenario seeds the fuzzer too.
/// </summary>
internal static partial class Seeds
{
    public static int Write(string repo, string output)
    {
        var tests = Path.Combine(repo, "tests");
        var literals = Directory.EnumerateFiles(tests, "*.cs", SearchOption.AllDirectories)
            .Where(static f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .SelectMany(static f => Literal().Matches(File.ReadAllText(f)).Select(static m => Unescape(m.Groups[1].Value)))
            .Where(static s => s.Length > 0)
            .ToList();
        var conformance = Directory.EnumerateFiles(Path.Combine(tests, "Proofmark.Cel.Tests", "Conformance", "testdata"), "*.textproto")
            .SelectMany(static f => Expr().Matches(File.ReadAllText(f)).Select(static m => Unescape(m.Groups[1].Value)));
        var features = Directory.EnumerateFiles(tests, "*.feature", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(tests, "*.yaml", SearchOption.AllDirectories))
            .Where(static f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(File.ReadAllText)
            .ToList();

        var counts = new[]
        {
            Save(output, "expressions", conformance.Concat(literals.Where(static s => !s.Contains('\n', StringComparison.Ordinal)))),
            // A claim has an arrow in either spelling; the ASCII one also seeds 1--2, which must stay CEL.
            Save(output, "claims", literals.Where(static s => s.Contains('─', StringComparison.Ordinal) || s.Contains("--", StringComparison.Ordinal))),
            Save(output, "gherkin", features.Concat(literals.Where(static s => s.Contains("Feature", StringComparison.Ordinal)))),
            Save(output, "sourcemaps", features),
            // A claim block on a library member, definitions and all.
            Save(output, "generator", literals.Where(static s => s.Contains('─', StringComparison.Ordinal) || s.Contains("--", StringComparison.Ordinal))),
        };
        Console.Out.WriteLine(string.Join(", ", counts));
        return counts.Any(static c => c.EndsWith(" 0", StringComparison.Ordinal)) ? 1 : 0;
    }

    private static string Save(string output, string target, IEnumerable<string> inputs)
    {
        var folder = Directory.CreateDirectory(Path.Combine(output, target)).FullName;
        var count = 0;
        foreach (var bytes in inputs.Select(Encoding.UTF8.GetBytes).Where(static b => b.Length <= 4096))
        {
            var name = Convert.ToHexStringLower(SHA256.HashData(bytes))[..16];
            var file = Path.Combine(folder, name);
            if (!File.Exists(file))
            {
                File.WriteAllBytes(file, bytes);
                count++;
            }
        }

        return $"{target} {count}";
    }

    /// <summary>Undoes C# and text-format escapes well enough for a seed: a wrong guess is still a useful input.</summary>
    private static string Unescape(string text)
    {
        var builder = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\\' || i + 1 == text.Length)
            {
                _ = builder.Append(text[i]);
                continue;
            }

            var next = text[++i];
            _ = next switch
            {
                'n' => builder.Append('\n'),
                'r' => builder.Append('\r'),
                't' => builder.Append('\t'),
                '0' => builder.Append('\0'),
                'u' when i + 4 < text.Length && int.TryParse(text.AsSpan(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code)
                    => builder.Append((char)code).Append(Skip(ref i, 4)),
                _ => builder.Append(next),
            };
        }

        return builder.ToString();
    }

    private static string Skip(ref int index, int count)
    {
        index += count;
        return string.Empty;
    }

    [GeneratedRegex(@"(?<![@$""])""((?:[^""\\\n]|\\.)*)""", RegexOptions.CultureInvariant)]
    private static partial Regex Literal();

    [GeneratedRegex(@"\bexpr:\s*""((?:[^""\\\n]|\\.)*)""", RegexOptions.CultureInvariant)]
    private static partial Regex Expr();
}
