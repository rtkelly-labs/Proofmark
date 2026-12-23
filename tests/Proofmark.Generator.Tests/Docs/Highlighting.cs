using Proofmark.Generator.Tests.Dogfood;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Themes.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;
using Xunit;

namespace Proofmark.Generator.Tests.Docs;

/// <summary>
/// Every <c>claims</c> and <c>gherkin</c> block of the docs is highlighted by the TextMate grammars in editors/textmate:
/// each of its words has a scope beyond the grammar's own, so a sample the grammar can't read fails here, at its line.
/// </summary>
public sealed class Highlighting
{
    private static readonly Dictionary<string, string> Grammars = new(StringComparer.Ordinal)
    {
        ["source.claims"] = "claims.tmLanguage.json",
        ["source.gherkin.proofmark"] = "gherkin-proofmark.tmLanguage.json",
    };

    private static readonly Registry Registry = new(new Options());

    [Theory]
    [MemberData(nameof(DocExamples.Pages), MemberType = typeof(DocExamples))]
    public async Task Every_claims_and_gherkin_block_is_scoped_by_its_grammar(string page)
    {
        var read = DocPage.Read(page, await File.ReadAllTextAsync(Path.Combine(OwnDocs.Root, page), TestContext.Current.CancellationToken));

        var unscoped = read.Blocks.Where(static b => b.Kind.Language is "claims" or "gherkin")
            .SelectMany(b => Unscoped(page, b))
            .ToList();

        Assert.True(unscoped.Count == 0, string.Join("\n", unscoped));
    }

    /// <summary>A word no rule scopes is reported; one a rule scopes, and blank space, is not.</summary>
    [Fact]
    public void A_word_the_grammar_does_not_scope_is_reported_at_its_line()
    {
        var block = new DocBlock(4, new BlockKind("gherkin", Verb.Passes, [], null), ["Feature: Pay", "  Scenario: once", "    When 2, 3 -- Add()", "    Then 5"], null);

        Assert.Empty(Unscoped("page.md", block));
        Assert.Equal(["page.md:6: '~' has no scope but source.claims"], Unscoped("page.md", new DocBlock(4, new BlockKind("claims", Verb.Passes, [], null), ["M:Lib.Calc.Add(System.Int32,System.Int32)", "    2 ~ 3 -- Add() --> 5"], null)));
    }

    /// <summary>The words of <paramref name="block"/>, by page line, that only the grammar's root scope covers.</summary>
    private static List<string> Unscoped(string page, DocBlock block)
    {
        var scope = block.Kind.Language == "claims" ? "source.claims" : "source.gherkin.proofmark";
        var grammar = Registry.LoadGrammar(scope);
        IStateStack? state = null;
        var problems = new List<string>();
        for (var i = 0; i < block.Lines.Count; i++)
        {
            var line = block.Lines[i];
            var result = grammar.TokenizeLine(line, state, TimeSpan.FromSeconds(5));
            state = result.RuleStack;
            var bare = result.Tokens
                .Where(t => t.Scopes.Count == 1 && !string.IsNullOrWhiteSpace(Text(line, t)))
                .Select(t => Text(line, t).Trim())
                .ToList();
            if (bare.Count > 0)
            {
                problems.Add($"{page}:{block.PageLine(i)}: '{string.Join(" ", bare)}' has no scope but {scope}");
            }
        }

        return problems;
    }

    private static string Text(string line, IToken token) => line[token.StartIndex..Math.Min(token.EndIndex, line.Length)];

    /// <summary>The two grammars, read from editors/textmate, with no theme: only scopes are checked.</summary>
    private sealed class Options : IRegistryOptions
    {
        public IRawGrammar? GetGrammar(string scopeName)
        {
            if (!Grammars.TryGetValue(scopeName, out var file))
            {
                return null;
            }

            using var reader = new StreamReader(Path.Combine(OwnDocs.Root, "editors", "textmate", file));
            return GrammarReader.ReadGrammarSync(reader);
        }

        public ICollection<string>? GetInjections(string scopeName) => null;

        public IRawTheme GetDefaultTheme()
        {
            using var reader = new StreamReader(new MemoryStream("""{"name":"none","settings":[]}"""u8.ToArray()));
            return ThemeReader.ReadThemeSync(reader);
        }

        public IRawTheme? GetTheme(string scopeName) => null;
    }
}
