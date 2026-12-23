using System.Text.RegularExpressions;
using Proofmark.Claims.Headers;
using Proofmark.Tool.Claims;

namespace Proofmark.Tool.Measuring;

/// <summary>What the measures take as known: imported namespaces, namespace roots, well-known types, and helpers.</summary>
/// <param name="Imports">The namespaces the claims import, so qualifying a type with one is noise.</param>
/// <param name="NamespaceRoots">The first names a namespace-qualified chain starts with.</param>
/// <param name="Namespaces">Namespaces a qualified chain may walk through, beside the documented types' own.</param>
/// <param name="WellKnownTypes">Types the claims name that no documentation lists (the BCL's).</param>
/// <param name="TypeHelpers">Registered helpers whose only job is to carry a type argument the notation can't write.</param>
internal sealed record MeasureSettings(
    IReadOnlySet<string> Imports,
    IReadOnlySet<string> NamespaceRoots,
    IReadOnlySet<string> Namespaces,
    IReadOnlySet<string> WellKnownTypes,
    IReadOnlySet<string> TypeHelpers)
{
    /// <summary>The BCL types the complexity report knew by name. (The report's own settings, its namespace roots System,
    /// NodaTime, MoreLinq and Resultful and its list of namespace names, give the same numbers on its packages as these,
    /// read from their documentation and registrations.)</summary>
    public static IReadOnlySet<string> BclTypes { get; } = Set("CultureInfo", "StringBuilder", "DateTime", "TimeSpan", "DateTimeKind", "DateTimeOffset", "JulianCalendar", "StringComparer", "KeyValuePair", "Calendar", "Exception");

    /// <summary>The BCL namespaces a qualified chain walks through.</summary>
    public static IReadOnlySet<string> BclNamespaces { get; } = Set("System.Globalization", "System.Collections", "System.Collections.Generic", "System.Text");

    /// <summary>Settings for any package: its documented namespaces' roots and its imports, and the BCL's.</summary>
    public static MeasureSettings For(Documentation documentation, IEnumerable<string> imports, IEnumerable<string> helpers)
    {
        var imported = Set([.. imports]);
        return new(
            imported,
            Set(["System", .. documentation.Types.Values.Concat(imported).Select(static name => name.Split('.')[0])]),
            Set([.. BclNamespaces, .. imported]),
            BclTypes,
            Set([.. helpers]));
    }

    private static HashSet<string> Set(params string[] names) => new(names, StringComparer.Ordinal);
}

/// <summary>One claim line's measures (research/complexity/metrics.py, one row of claims_metrics.tsv): its score to one
/// decimal and its share of its header's noise to three, rounded as the report rounds them.</summary>
internal sealed record ClaimMeasure(
    int Line,
    string Header,
    string Text,
    int Tokens,
    int Chars,
    int Depth,
    int Lambdas,
    int LambdaDepth,
    int TypeMentions,
    int Qualified,
    int RedundantQualifiers,
    int SelfQualified,
    int TypeHelpers,
    int TypeArguments,
    int DefinitionsUsed,
    IReadOnlyList<string> FreeNames,
    int Overloads,
    int OverloadsSameCount,
    int TypeParameters,
    int OpenLiterals,
    int Inference,
    string Outcome,
    int ReceiverRepeats,
    int LineNoise,
    double HeaderNoiseShare,
    double Score)
{
    /// <summary>The qualifiers optimise would drop from the line: what <see cref="RedundantQualifiers"/> and
    /// <see cref="SelfQualified"/> count, where there is a name left to call.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<Rewrite> Rewrites { get; init; } = [];
}

/// <summary>
/// A qualifier to drop from a claim line: <see cref="Removed"/>, at <see cref="Start"/> in the line's claim (after its
/// indentation). <see cref="Imported"/> drops a namespace the claims import (or one that holds a well-known type), and
/// <see cref="Bare"/> calls the documented member without its type.
/// <code>
/// throws NodaTime.Text.InvalidPatternException   ──R1──▶   throws InvalidPatternException
/// Period.Between(a, b)  (under Period.Between)   ──R2──▶   Between(a, b)
/// </code>
/// </summary>
internal sealed record Rewrite(string Rule, int Start, string Removed)
{
    /// <summary>R1: drop an imported namespace from a qualified name.</summary>
    public const string Imported = "R1";

    /// <summary>R2: call the documented member bare, not through its type.</summary>
    public const string Bare = "R2";

    /// <summary>The rewrite that drops the tokens from <paramref name="first"/> up to, not including,
    /// <paramref name="kept"/>.</summary>
    public static Rewrite Dropping(string rule, string body, IReadOnlyList<Token> tokens, int first, int kept) =>
        new(rule, tokens[first].Start, body[tokens[first].Start..tokens[kept].Start]);
}

/// <summary>A documentation-ID header's measures (one row of headers.tsv): the types it writes, and the fewest a header
/// naming the member with holes would need.</summary>
internal sealed record HeaderMeasure(
    int Line,
    string Header,
    int Claims,
    int Written,
    int Needed,
    int Noise,
    int TypeNoise,
    int NamespaceNoise,
    bool Unruled,
    int GenericDepth,
    int Overloads,
    int SameCount,
    string Form);

/// <summary>A file's measures: its claims and headers, and their noise.</summary>
internal sealed record FileMeasure(string File, IReadOnlyList<ClaimMeasure> Claims, IReadOnlyList<HeaderMeasure> Headers)
{
    public int Tokens => Claims.Sum(static claim => claim.Tokens);

    /// <summary>The mean of the claims' scores (each to one decimal), to one decimal.</summary>
    public double MeanScore => Rounding.Round(Claims.Sum(static claim => claim.Score) / Math.Max(Claims.Count, 1), 1);

    public int LineNoise => Claims.Sum(static claim => claim.LineNoise);

    public int HeaderNoise => Headers.Sum(static header => header.Noise);

    /// <summary>Line and header noise per claim, to two decimals.</summary>
    public double NoisePerClaim => Rounding.Round((double)(LineNoise + HeaderNoise) / Math.Max(Claims.Count, 1), 2);
}

/// <summary>
/// The complexity report's measures of a claims file, per claim line and per header: how much a reader must hold and
/// how many types it writes that the binder could find alone. Every measure is syntactic, or bound only against the
/// package's documentation IDs; nothing is built.
/// </summary>
internal static partial class Measures
{
    /// <summary>Names the claims never take from the package: CEL's functions and literals.</summary>
    private static readonly HashSet<string> CelNames = new(
        ["size", "string", "int", "uint", "double", "bool", "bytes", "has", "matches", "startsWith", "endsWith", "contains", "true", "false", "null", "throws", "runs", "type", "dyn", "duration", "timestamp", "in"],
        StringComparer.Ordinal);

    /// <summary>The measures of one file's <paramref name="blocks"/>.</summary>
    public static FileMeasure Of(string file, IReadOnlyList<MeasuredBlock> blocks, Documentation documentation, MeasureSettings settings)
    {
        var typeNames = new HashSet<string>(documentation.Types.Keys.Concat(settings.WellKnownTypes), StringComparer.Ordinal);
        var namespaces = new HashSet<string>(documentation.Types.Values.Concat(settings.Namespaces), StringComparer.Ordinal);

        // How often each receiver (a call's input) is written across the file.
        var receivers = blocks.SelectMany(static block => block.Claims)
            .Select(static claim => ClaimTokens.Parts(ClaimTokens.Lex(claim.Body)))
            .Where(static parts => parts.Call is not null)
            .GroupBy(static parts => Joined(parts.Input), StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.Count(), StringComparer.Ordinal);

        var claims = new List<ClaimMeasure>();
        var headers = new List<HeaderMeasure>();
        foreach (var block in blocks)
        {
            var header = HeaderOf(block, documentation, settings);
            if (header is not null)
            {
                headers.Add(header.Measure);
            }

            claims = [.. claims, .. block.Claims.Select(claim => Claim(block, claim, header, typeNames, namespaces, receivers, settings))];
        }

        return new FileMeasure(file, claims, headers);
    }

    private static ClaimMeasure Claim(
        MeasuredBlock block, MeasuredLine claim, HeaderInfo? header, HashSet<string> typeNames, HashSet<string> namespaces, Dictionary<string, int> receivers, MeasureSettings settings)
    {
        var tokens = ClaimTokens.Lex(claim.Body);
        var (input, call, outcome) = ClaimTokens.Parts(tokens);
        var depth = Depth(tokens);
        var (lambdas, lambdaDepth) = LambdaStats(tokens);
        var parameters = LambdaParameters(tokens);
        var chains = DottedChains(tokens);

        int typeMentions = 0, qualified = 0, redundant = 0, helpers = 0;
        var rewrites = new List<Rewrite>();
        foreach (var (start, chain, _) in chains)
        {
            if (chain.Count > 1 && settings.NamespaceRoots.Contains(chain[0]))
            {
                var k = 1;
                while (k < chain.Count && !typeNames.Contains(chain[k]) && char.IsUpper(chain[k][0])
                    && namespaces.Contains(string.Join('.', chain.Take(k + 1))))
                {
                    k++;
                }

                qualified++;
                if (settings.Imports.Contains(string.Join('.', chain.Take(k))) || (k < chain.Count && settings.WellKnownTypes.Contains(chain[k])))
                {
                    redundant++;
                    rewrites = k < chain.Count ? [.. rewrites, Rewrite.Dropping(Rewrite.Imported, claim.Body, tokens, start, start + (2 * k))] : rewrites;
                }
            }

            typeMentions += chain.Count(name => typeNames.Contains(name) || name.EndsWith("Exception", StringComparison.Ordinal));
            helpers += settings.TypeHelpers.Contains(chain[0]) ? 1 : 0;
        }

        // A documented method called through its own type (Type.Name(...)) where the header already names Type.Name.
        var selfChains = header is { Id.Kind: 'M' } named
            ? [.. chains.Where(found => found.Chain.Count >= 2 && found.Chain[^2] == ShortName(named.Id.Type) && found.Chain[^1] == named.Id.Name
                && found.End + 1 < tokens.Count && tokens[found.End + 1].Is("("))]
            : new List<(int Start, List<string> Chain, int End)>();
        var selfQualified = selfChains.Count;

        // A chain both rules would shorten is called bare: the member alone, which drops its namespace too.
        rewrites = [
            .. rewrites.Where(rewrite => !selfChains.Any(found => tokens[found.Start].Start == rewrite.Start)),
            .. selfChains.Select(found => Rewrite.Dropping(Rewrite.Bare, claim.Body, tokens, found.Start, found.End)),
        ];

        // Explicit type arguments: Name<Type>.
        var typeArguments = Enumerable.Range(0, Math.Max(tokens.Count - 2, 0))
            .Count(i => tokens[i].Kind == TokenKind.Identifier && typeNames.Contains(tokens[i].Text) && tokens[i + 1].Is("<") && tokens[i + 2].Kind == TokenKind.Identifier);

        var definitionsUsed = tokens.Where(token => token.Kind == TokenKind.Identifier && block.Definitions.Contains(token.Text)).Select(static token => token.Text).Distinct(StringComparer.Ordinal).Count();
        var free = new SortedSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < tokens.Count; i++)
        {
            var (kind, name) = (tokens[i].Kind, tokens[i].Text);
            if (kind == TokenKind.Identifier && !block.Definitions.Contains(name) && !parameters.Contains(name) && !CelNames.Contains(name) && !typeNames.Contains(name)
                && !(i > 0 && tokens[i - 1].Is(".")) && !(i + 1 < tokens.Count && tokens[i + 1].Is(":")) && char.IsLower(name[0]))
            {
                _ = free.Add(name);
            }
        }

        var overloads = header?.Overloads ?? 0;
        var sameCount = header?.SameCount ?? 0;
        var typeParameters = header is { } info ? info.Id.Arity + DocumentationId.TypeArity(info.Id.Type) : 0;
        var openLiterals = OpenLiterals(tokens);
        var lineNoise = redundant + selfQualified + helpers + typeArguments;
        var inference = typeParameters + lambdas + Math.Max(lambdaDepth - 1, 0) + openLiterals + Math.Max(sameCount - 1, 0) + free.Count;
        var score =
            (tokens.Count / 10.0)
            + (2 * Math.Max(depth - 2, 0))
            + (3 * lambdas)
            + (3 * Math.Max(lambdaDepth - 1, 0))
            + typeMentions
            + (2 * definitionsUsed)
            + (4 * free.Count)
            + (2 * Math.Log2(Math.Max(sameCount, 1)))
            + (2 * typeParameters)
            + (2 * openLiterals)
            + (3 * lineNoise);
        var outcomeKind = outcome.Count > 0 && outcome[0].Is("throws") ? "throws" : outcome.Any(static token => token.Is("_")) ? "hole" : "value";
        return new ClaimMeasure(
            claim.Line, block.Header, claim.Body, tokens.Count, claim.Body.Length, depth, lambdas, lambdaDepth, typeMentions, qualified, redundant, selfQualified, helpers,
            typeArguments, definitionsUsed, [.. free], overloads, sameCount, typeParameters, openLiterals, inference, outcomeKind,
            call is null ? 0 : receivers[Joined(input)], lineNoise,
            Rounding.Round(header is null ? 0 : (double)header.Measure.Noise / Math.Max(block.Claims.Count, 1), 3),
            Rounding.Round(score, 1))
        {
            Rewrites = [.. rewrites.OrderBy(static rewrite => rewrite.Start)],
        };
    }

    /// <summary>
    /// A header that names its member: the documented overloads it names (its type, written as far as it is qualified,
    /// and the member, a constructor, or an operator), narrowed by the parameters and type arguments it writes. Its
    /// noise is what it writes in brackets and parentheses, holes and types alike: a name alone writes none.
    /// </summary>
    private static HeaderInfo NameHeaderOf(MeasuredBlock block, ClaimsHeader header, Documentation documentation)
    {
        var member = header.Segments[^1];
        var type = string.Join('.', header.Segments.SkipLast(1).Select(static segment => segment.Name));
        var (overloads, narrowed) = Resolve(header, documentation);
        var id = narrowed is [var only] ? only : new DocumentationId(block.Header, 'M', type, member.Name, member.Arguments?.Count ?? 0, [], null);
        IReadOnlyList<ClaimTypeName> written = [.. header.Segments.SelectMany(static segment => segment.Arguments ?? []), .. header.Parameters ?? []];
        var atoms = written.Sum(HeaderTypes.Atoms);
        var measure = new HeaderMeasure(
            block.Line, block.Header, block.Claims.Count, atoms, 0, atoms, atoms, 0, false,
            written.Select(HeaderTypes.Depth).DefaultIfEmpty(0).Max(), overloads.Count, narrowed.Count, "name");
        return new HeaderInfo(id, overloads.Count, narrowed.Count, measure);
    }

    /// <summary>
    /// The documented overloads a name header names (its type, written as far as it is qualified, and the member, a
    /// constructor, or an operator), and those its parameters and type-argument count narrow it to: their count, and each
    /// type it writes by name (<see cref="Accepts"/>).
    /// </summary>
    internal static (List<DocumentationId> Overloads, List<DocumentationId> Narrowed) Resolve(ClaimsHeader header, Documentation documentation)
    {
        var names = header.Segments.Select(static segment => segment.Name).ToList();
        var member = header.Segments[^1];
        (string Type, string Name)[] keys = header.Operator?.Token is { } op
            ? [.. OperatorNames[op].Select(name => (string.Join('.', names), name))]
            : [(string.Join('.', names[..^1]), member.Name), (string.Join('.', names), "#ctor")];
        var overloads = documentation.Groups
            .Where(group => keys.Any(key => group.Key.Name == key.Name && Within(group.Key.Type, key.Type)))
            .SelectMany(static group => group.Value)
            .ToList();
        var narrowed = overloads
            .Where(overload => (header.Parameters is null || (overload.Parameters.Count == header.Parameters.Count && header.Parameters.Zip(overload.Parameters).All(static pair => Accepts(pair.First, pair.Second))))
                && (member.Arguments is null || overload.Arity == member.Arguments.Count))
            .ToList();
        return (overloads, narrowed);
    }

    // The C# keywords a header may write for the types a documentation ID names in full.
    private static readonly Dictionary<string, string> Keywords = new(StringComparer.Ordinal)
    {
        ["bool"] = "System.Boolean",
        ["byte"] = "System.Byte",
        ["sbyte"] = "System.SByte",
        ["char"] = "System.Char",
        ["decimal"] = "System.Decimal",
        ["double"] = "System.Double",
        ["float"] = "System.Single",
        ["int"] = "System.Int32",
        ["uint"] = "System.UInt32",
        ["long"] = "System.Int64",
        ["ulong"] = "System.UInt64",
        ["short"] = "System.Int16",
        ["ushort"] = "System.UInt16",
        ["object"] = "System.Object",
        ["string"] = "System.String",
        ["nint"] = "System.IntPtr",
        ["nuint"] = "System.UIntPtr",
    };

    /// <summary>
    /// Whether a parameter type a header writes may be the one a documentation ID names: a hole is any type, a keyword its
    /// type, a name the type it ends; a generic, array or nullable type on either side is let through, the build
    /// telling those apart.
    /// </summary>
    private static bool Accepts(ClaimTypeName written, string documented)
    {
        var text = written.ToString();
        var name = Keywords.GetValueOrDefault(text, text);
        return text == "_" || text.IndexOfAny(['[', '?']) >= 0 || documented.IndexOfAny(['{', '`', '[']) >= 0
            || documented == name || documented.EndsWith($".{name}", StringComparison.Ordinal);
    }

    /// <summary>Whether a documented type (<c>NodaTime.Text.IPattern`1</c>) is the one a header writes, qualified as far as
    /// it is (<c>IPattern</c>, <c>Text.IPattern</c>).</summary>
    private static bool Within(string documented, string written)
    {
        var plain = TypeArity().Replace(documented, "");
        return plain == written || plain.EndsWith($".{written}", StringComparison.Ordinal);
    }

    private static string Joined(IReadOnlyList<Token> tokens) => string.Join(' ', tokens.Select(static token => token.Text));

    private static string ShortName(string type) => TypeArity().Replace(type.Split('.')[^1], "");

    private static int Depth(IReadOnlyList<Token> tokens)
    {
        var (depth, deepest) = (0, 0);
        foreach (var token in tokens)
        {
            depth += token.Opens ? 1 : token.Closes ? -1 : 0;
            deepest = Math.Max(deepest, depth);
        }

        return deepest;
    }

    /// <summary>The number of <c>=&gt;</c>, and how deep lambdas nest: a lambda's body runs to the first comma, closer or
    /// arrow at its depth.</summary>
    private static (int Count, int Depth) LambdaStats(IReadOnlyList<Token> tokens)
    {
        var depthAt = new int[tokens.Count];
        var depth = 0;
        for (var i = 0; i < tokens.Count; i++)
        {
            depth += tokens[i].Opens ? 1 : tokens[i].Closes ? -1 : 0;
            depthAt[i] = depth;
        }

        var spans = new List<(int Start, int End)>();
        for (var i = 0; i < tokens.Count; i++)
        {
            if (!tokens[i].Is("=>"))
            {
                continue;
            }

            var j = i + 1;
            while (j < tokens.Count && depthAt[j] >= depthAt[i] && !(tokens[j].Is(",") && depthAt[j] == depthAt[i]) && !tokens[j].Is("--") && !tokens[j].Is("-->"))
            {
                j++;
            }

            spans.Add((i, j));
        }

        var deepest = spans.Select(span => spans.Count(other => other.Start <= span.Start && span.Start < other.End)).DefaultIfEmpty(0).Max();
        return (spans.Count, deepest);
    }

    /// <summary>The names lambdas bind: <c>x =&gt;</c>, or every name in <c>(a, b) =&gt;</c>.</summary>
    private static HashSet<string> LambdaParameters(IReadOnlyList<Token> tokens)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 1; i < tokens.Count; i++)
        {
            if (!tokens[i].Is("=>"))
            {
                continue;
            }

            if (tokens[i - 1].Kind == TokenKind.Identifier)
            {
                _ = names.Add(tokens[i - 1].Text);
            }
            else if (tokens[i - 1].Is(")"))
            {
                for (var j = i - 1; j >= 0 && !tokens[j].Is("("); j--)
                {
                    if (tokens[j].Kind == TokenKind.Identifier)
                    {
                        _ = names.Add(tokens[j].Text);
                    }
                }
            }
        }

        return names;
    }

    /// <summary>Each maximal <c>name(.name)*</c> chain, with the indexes of its first and last tokens.</summary>
    private static List<(int Start, List<string> Chain, int End)> DottedChains(IReadOnlyList<Token> tokens)
    {
        var chains = new List<(int, List<string>, int)>();
        var i = 0;
        while (i < tokens.Count)
        {
            if (tokens[i].Kind == TokenKind.Identifier && (i == 0 || !tokens[i - 1].Is(".")))
            {
                var chain = new List<string> { tokens[i].Text };
                var j = i;
                while (j + 2 < tokens.Count && tokens[j + 1].Is(".") && tokens[j + 2].Kind == TokenKind.Identifier)
                {
                    chain.Add(tokens[j + 2].Text);
                    j += 2;
                }

                chains.Add((i, chain, j));
                i = j + 1;
            }
            else
            {
                i++;
            }
        }

        return chains;
    }

    /// <summary>Literals and bare tags that carry no type of their own: <c>[]</c>, <c>{}</c>, <c>null</c>, <c>None</c>, and
    /// <c>Ok</c> or <c>Fail</c> with no argument.</summary>
    private static int OpenLiterals(IReadOnlyList<Token> tokens)
    {
        var count = 0;
        for (var i = 0; i < tokens.Count; i++)
        {
            var (kind, text) = (tokens[i].Kind, tokens[i].Text);
            var next = i + 1 < tokens.Count ? tokens[i + 1].Text : "";
            var member = i > 0 && tokens[i - 1].Is(".");
            if ((text == "[" && next == "]") || (text == "{" && next == "}")
                || (kind == TokenKind.Identifier && !member && (text is "null" or "None" || (text is "Ok" or "Fail" && next != "("))))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>A documentation-ID header (M: or P:) taken apart, with its overloads and measures; null for any other.</summary>
    private sealed record HeaderInfo(DocumentationId Id, int Overloads, int SameCount, HeaderMeasure Measure);

    // The names C# compiles an operator to: + and - are binary or unary, so either.
    internal static readonly Dictionary<string, string[]> OperatorNames = new(StringComparer.Ordinal)
    {
        ["=="] = ["op_Equality"],
        ["!="] = ["op_Inequality"],
        ["<"] = ["op_LessThan"],
        [">"] = ["op_GreaterThan"],
        ["<="] = ["op_LessThanOrEqual"],
        [">="] = ["op_GreaterThanOrEqual"],
        ["+"] = ["op_Addition", "op_UnaryPlus"],
        ["-"] = ["op_Subtraction", "op_UnaryNegation"],
        ["*"] = ["op_Multiply"],
        ["/"] = ["op_Division"],
        ["%"] = ["op_Modulus"],
        ["!"] = ["op_LogicalNot"],
        ["~"] = ["op_OnesComplement"],
        ["++"] = ["op_Increment"],
        ["--"] = ["op_Decrement"],
        ["&"] = ["op_BitwiseAnd"],
        ["|"] = ["op_BitwiseOr"],
        ["^"] = ["op_ExclusiveOr"],
        ["<<"] = ["op_LeftShift"],
        [">>"] = ["op_RightShift"],
        [">>>"] = ["op_UnsignedRightShift"],
        ["true"] = ["op_True"],
        ["false"] = ["op_False"],
        ["implicit"] = ["op_Implicit"],
        ["explicit"] = ["op_Explicit"],
    };

    private static HeaderInfo? HeaderOf(MeasuredBlock block, Documentation documentation, MeasureSettings settings)
    {
        var header = block.Header;
        if (ClaimsHeader.Names(header))
        {
            return ClaimsHeader.Parse(header, out _) is { } named ? NameHeaderOf(block, named, documentation) : null;
        }

        if (!header.StartsWith("M:", StringComparison.Ordinal) && !header.StartsWith("P:", StringComparison.Ordinal))
        {
            return null;
        }

        var id = DocumentationId.Parse(header);
        var parameters = id.Parameters;
        var written = parameters.Sum(DocumentationId.TypeAtoms) + (id.Return is { } returns ? DocumentationId.TypeAtoms(returns) : 0) + (id.Arity > 0 ? 1 : 0);
        var genericDepth = parameters.Select(DocumentationId.GenericDepth).DefaultIfEmpty(0).Max();
        var overloads = documentation.Groups.GetValueOrDefault((id.Kind, id.Type, id.Name)) ?? [];
        var sameCount = overloads.Where(overload => overload.Parameters.Count == parameters.Count).ToList();
        var sameArity = sameCount.Where(overload => overload.Arity == id.Arity).ToList();

        // The least a header naming the member with holes would write: its name, then holes, then a generic arity, then
        // the cheapest set of typed parameters no other overload shares.
        var form = "name";
        var needed = 0;
        if (overloads.Count > 1)
        {
            form = sameCount.Count == 1 ? "holes (_, ...)" : form;
            if (sameCount.Count > 1)
            {
                form = sameArity.Count == 1 ? "generic arity [_](...)" : form;
                if (sameArity.Count > 1)
                {
                    var others = sameArity.Where(overload => overload.Id != header).ToList();
                    var best = Cheapest(parameters, others);
                    needed = best?.Cost ?? written;
                    form = $"typed holes, {best?.Count ?? parameters.Count} of {parameters.Count} params";
                    needed += id.Return is { } typed && best is null ? DocumentationId.TypeAtoms(typed) : 0;
                }
            }
        }

        var dot = id.Type.LastIndexOf('.');
        var namespaceNoise = settings.Imports.Contains(dot >= 0 ? id.Type[..dot] : "") ? 1 : 0;
        var typeNoise = Math.Max(written - needed, 0);
        var measure = new HeaderMeasure(
            block.Line, header, block.Claims.Count, written, needed, typeNoise + namespaceNoise, typeNoise, namespaceNoise,
            id.Name.StartsWith("op_", StringComparison.Ordinal) || id.Name.StartsWith('#'), genericDepth, overloads.Count, sameCount.Count, form);
        return new HeaderInfo(id, overloads.Count, sameCount.Count, measure);
    }

    /// <summary>The cheapest set of parameter positions whose types tell this overload from every other: the fewest
    /// positions first, then the fewest types written, the first such set in order winning a tie.</summary>
    private static (int Cost, int Count)? Cheapest(IReadOnlyList<string> parameters, List<DocumentationId> others)
    {
        for (var size = 1; size <= parameters.Count; size++)
        {
            (int Cost, int Count)? best = null;
            foreach (var positions in Combinations(parameters.Count, size))
            {
                if (others.All(other => positions.Any(i => other.Parameters[i] != parameters[i])))
                {
                    var cost = positions.Sum(i => DocumentationId.TypeAtoms(parameters[i]));
                    best = best is { } found && found.Cost <= cost ? found : (cost, size);
                }
            }

            if (best is not null)
            {
                return best;
            }
        }

        return null;
    }

    /// <summary>Every set of <paramref name="size"/> positions out of <paramref name="count"/>, in lexicographic order.</summary>
    private static IEnumerable<int[]> Combinations(int count, int size)
    {
        var positions = Enumerable.Range(0, size).ToArray();
        while (true)
        {
            yield return [.. positions];
            var i = size - 1;
            while (i >= 0 && positions[i] == count - size + i)
            {
                i--;
            }

            if (i < 0)
            {
                yield break;
            }

            positions[i]++;
            for (var j = i + 1; j < size; j++)
            {
                positions[j] = positions[j - 1] + 1;
            }
        }
    }

    [GeneratedRegex("`\\d+$")]
    private static partial Regex TypeArity();
}
