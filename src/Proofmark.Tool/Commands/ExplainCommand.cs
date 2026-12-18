using System.Globalization;
using System.Text.RegularExpressions;
using Proofmark.Claims;
using Proofmark.Claims.Headers;
using Proofmark.Expressions;
using Proofmark.Tool.Claims;
using Proofmark.Tool.Explaining;
using Proofmark.Tool.Measuring;
using Proofmark.Tool.Optimising;
using Proofmark.Tool.Shell;

namespace Proofmark.Tool.Commands;

/// <summary>
/// <c>proofmark explain PMxxxx</c>: the code's entry in the error catalogue. <c>proofmark explain &lt;file&gt;:&lt;line&gt;</c>:
/// what a line of a <c>.claims</c> file is; for a claim, its parts, the member its compiled test binds, that member's
/// overloads and the type arguments C# inferred, and the codes at the line.
/// </summary>
internal static partial class ExplainCommand
{
    public const string Help = """
        proofmark explain PMxxxx
        proofmark explain <file.claims>:<line> [options]

        PMxxxx: the code's entry in the error catalogue (docs/12-errors.md): its section, each example with the message
        it gives, and the pages that explain it.
        <file.claims>:<line>: what the line is; for a claim, its parts, the member it binds, that member's overloads
        (from --docs) and the type arguments C# inferred, and every PMxxxx at the line. A line as check prints it
        (file:line:column) works too.
        Needs a build: the project is built in a scratch folder, as optimise builds it, and the line's compiled test says
        what it binds. With --no-build, or for a file under no project, the line is parsed, not bound.

        Options:
          --no-build                 Parse the line only: no build, so nothing is bound.
          --docs <file.xml>          A package's XML documentation (repeatable): the member's overloads.
          -c, --configuration <c>    The build configuration.
          -f, --framework <tfm>      Build one target framework (default: the project's first).
          -p:Name=Value              An MSBuild property for the build.

        Exit code: 0, 1 for a code the catalogue doesn't list or a line the file doesn't have, 2 for a usage error.
        """;

    private static readonly OptionSpec Options = new(
        ["--no-build"],
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["--docs"] = "--docs",
            ["-c"] = "--configuration",
            ["--configuration"] = "--configuration",
            ["-f"] = "--framework",
            ["--framework"] = "--framework",
        },
        Properties: true);

    private static readonly string[] Claims = [".claims"];

    public static async Task<int> Run(IReadOnlyList<string> args, ToolContext context, CancellationToken cancellationToken)
    {
        var arguments = Arguments.Parse(args, Options, out var error);
        error ??= arguments.Paths.Count != 1 ? "name one code (PMxxxx) or one file:line" : null;
        error ??= arguments.Values("--docs").Where(docs => !File.Exists(context.Full(docs))).Select(static docs => $"{docs} is no file").FirstOrDefault();
        if (error is not null)
        {
            return Output.Usage(context, error, Help);
        }

        var target = arguments.Paths[0];
        if (Code().IsMatch(target))
        {
            return await Entry(context, target, cancellationToken).ConfigureAwait(false);
        }

        var place = Place(target);
        error = place is null ? $"'{target}' is no code (PMxxxx) and no file:line"
            : !place.Value.Path.EndsWith(".claims", StringComparison.OrdinalIgnoreCase) ? "explain reads a line of a .claims file; check gives a .cs file's or a page's codes"
            : null;
        var inputs = error is null ? Inputs.Resolve(context, [place!.Value.Path], Claims, Claims, out error) : [];
        return error is not null
            ? Output.Usage(context, error, Help)
            : await Line(context, arguments, inputs[0], place!.Value.Line, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The catalogue's entry for <paramref name="code"/>; exit code 1 when it lists none.</summary>
    private static async Task<int> Entry(ToolContext context, string code, CancellationToken cancellationToken)
    {
        var entry = Catalogue.Find(code);
        await Output.Write(
            context,
            entry is null ? $"{code.ToUpperInvariant()} is no code the catalogue (docs/12-errors.md) lists" : string.Join("\n", Describe(entry)),
            cancellationToken).ConfigureAwait(false);
        return entry is null ? 1 : 0;
    }

    /// <summary>An entry as explain prints it.</summary>
    internal static IEnumerable<string> Describe(CatalogueEntry entry)
    {
        yield return $"{entry.Code}: {entry.Section}";
        if (entry.LeadIn.Length > 0)
        {
            yield return $"  {entry.LeadIn}";
        }

        foreach (var (example, message) in entry.Rows)
        {
            yield return $"  example    {example}";
            yield return $"  message    {message}";
        }

        if (entry.Pages.Count > 0)
        {
            yield return $"  see        {string.Join(", ", entry.Pages)}";
        }
    }

    /// <summary>A file and line, as <c>file:line</c> or check's <c>file:line:column</c>, read from the right so a drive
    /// letter's colon stays in the path; null when no line number ends it.</summary>
    private static (string Path, int Line)? Place(string text)
    {
        var parts = text.Split(':');
        var numbers = Math.Min(2, parts.Reverse().TakeWhile(static part => part.Length > 0 && part.All(char.IsAsciiDigit)).Count());
        return numbers > 0 && numbers < parts.Length
            && int.TryParse(parts[^numbers], NumberStyles.None, CultureInfo.InvariantCulture, out var line) && line > 0
            ? (string.Join(':', parts[..^numbers]), line)
            : null;
    }

    private static async Task<int> Line(ToolContext context, Arguments arguments, Input input, int number, CancellationToken cancellationToken)
    {
        var text = (await File.ReadAllTextAsync(input.Path, cancellationToken).ConfigureAwait(false)).TrimStart('\uFEFF');
        var file = ClaimsText.Read(text);
        var shown = $"{context.Show(input.Path)}:{number}";
        if (file.Lines.FirstOrDefault(line => line.Number == number) is not { } line)
        {
            await Output.Write(context, $"{shown}: the file has {file.Lines.Count} line{(file.Lines.Count == 1 ? "" : "s")}", cancellationToken).ConfigureAwait(false);
            return 1;
        }

        var block = file.Blocks.LastOrDefault(block => block.Header.Number <= number);
        var documentation = Documentation.Of([.. Documentation.Read(arguments.Values("--docs").Select(context.Full))]);
        FactsResult? facts = !arguments.Has("--no-build") && input.Project is { } project
            ? await context.Facts.Bind(new FactsRequest(project, arguments.Value("--configuration"), arguments.Value("--framework"), arguments.Properties, new Dictionary<string, string>(StringComparer.Ordinal)), cancellationToken).ConfigureAwait(false)
            : null;
        var diagnostics = (facts?.Diagnostics ?? SyntaxCheck.Check(input.Path, text, 1, bound: false)).Where(diagnostic => diagnostic.File == input.Path && diagnostic.Line == number);

        var parsed = line.Kind == ClaimsLineKind.Body ? ClaimParser.ParseLine(line.Text, new Position(number, line.Column)).Line : null;
        var header = line.Kind == ClaimsLineKind.Header ? line.Text : block?.Header.Text;
        string[] report =
        [
            $"{shown}: {What(line, block, parsed)}",
            .. parsed switch
            {
                Claim claim => Parts(claim),
                ClaimDefinition definition => [$"  value      {definition.Value.Text}"],
                _ => [],
            },
            .. header is not null && (line.Kind == ClaimsLineKind.Header || parsed is Claim) ? Overloads(header, documentation) : [],
            .. parsed is Claim && header is not null ? Binds(facts, input, number, header, arguments.Has("--no-build")) : [],
            .. diagnostics.Select(static diagnostic => $"  {diagnostic.Severity} {diagnostic.Code}: {diagnostic.Message}{(diagnostic.Bound ? "" : " (parsed, not bound)")}"),
        ];
        await Output.Write(context, string.Join("\n", report), cancellationToken).ConfigureAwait(false);
        return 0;
    }

    /// <summary>What a line is, in a phrase.</summary>
    private static string What(ClaimsLine line, ClaimsBlock? block, IClaimLine? parsed) => line.Kind switch
    {
        ClaimsLineKind.Blank => "a blank line",
        ClaimsLineKind.Comment => "a comment",
        ClaimsLineKind.Using => $"imports {line.Text["using".Length..].Trim()}",
        ClaimsLineKind.Header => $"the header of {block!.Body.Count()} line{(block.Body.Count() == 1 ? "" : "s")}, naming {line.Text}",
        _ when block is null => "a line under no member",
        _ => parsed switch
        {
            Claim => $"a claim on {block.Header.Text}",
            ClaimDefinition definition => $"defines {definition.Name.Text}",
            _ => "prose, which a claims file can't hold",
        },
    };

    /// <summary>A claim's parts: its givens, its inputs and call, its outcomes, its notes.</summary>
    private static IEnumerable<string> Parts(Claim claim) =>
    [
        .. claim.Given.Select(static given => $"  given      {given.Text.Text}"),
        .. claim.When.Inputs.Count > 0 ? [$"  inputs     {string.Join(", ", claim.When.Inputs.Select(static input => input.Name is { } name ? $"{name.Text}: {input.Value.Text}" : input.Value.Text))}"] : (string[])[],
        $"  call       {claim.When.Operation.Text}",
        .. claim.Then.Select(static outcome => $"  outcome    {outcome.Text.Text}"),
        .. claim.Notes.Select(static note => $"  note       {note.Text.Text}"),
    ];

    /// <summary>The documented overloads a header names, when --docs gives them: each, marking those its parameters narrow
    /// it to.</summary>
    private static IEnumerable<string> Overloads(string header, Documentation documentation)
    {
        var (overloads, narrowed) = ClaimsHeader.Names(header)
            ? ClaimsHeader.Parse(header, out _) is { } named ? Measures.Resolve(named, documentation) : ([], [])
            : DocumentationId.Parse(header) is var id && documentation.Groups.TryGetValue((id.Kind, id.Type, id.Name), out var group)
                ? ([.. group], [.. group.Where(overload => overload.Id == id.Id)])
                : ([], []);
        return overloads.Select((overload, at) => $"  {(at == 0 ? "overloads" : ""),-10} {overload.Id}{(narrowed.Contains(overload) && overloads.Count > 1 ? "   (the header names it)" : "")}");
    }

    /// <summary>What a claim's compiled test binds: the header's member (on the header's type, else on the type that
    /// declares it), the type arguments C# inferred for it, and every other member and type it names; or why nothing is
    /// known.</summary>
    private static IEnumerable<string> Binds(FactsResult? facts, Input input, int number, string header, bool noBuild)
    {
        if (facts is null)
        {
            return [$"  binds      not known: {(noBuild ? "--no-build" : "no project builds this file")}"];
        }

        if (!facts.Facts.TryGetValue((input.Path, number), out var names))
        {
            return [$"  binds      nothing: {(facts.Succeeded ? "no test runs this line" : "the project does not build")}"];
        }

        var named = names.Where(static name => !name.StartsWith("ldc ", StringComparison.Ordinal) && !name.StartsWith("ldstr ", StringComparison.Ordinal)
            && name != "ldnull" && !name.StartsWith("Proofmark.Testing.", StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).ToList();
        var targets = Targets(header);
        // A member the header's type inherits is called through the type that declares it, so failing the type, the name.
        var bound = named.Where(name => Member(name) is { } member && targets.Contains(member)).ToList();
        bound = bound.Count > 0 ? bound : [.. named.Where(name => Member(name) is { } member && targets.Any(target => target.Member == member.Member))];
        return
        [
            .. bound.Count == 0 ? ["  binds      no call to the header's member"] : bound.Select(static (name, at) => $"  {(at == 0 ? "binds" : ""),-10} {name}"),
            .. bound.Select(Inferred).OfType<string>().Select(static inferred => $"  inferred   {inferred}"),
            .. named.Except(bound, StringComparer.Ordinal).Select((name, at) => $"  {(at == 0 ? "also" : ""),-10} {name}"),
        ];
    }

    /// <summary>The (type, member) pairs a header names, as the IL names them: a constructor <c>.ctor</c>, an operator its
    /// <c>op_</c> names, a property its accessors.</summary>
    private static HashSet<(string Type, string Member)> Targets(string header)
    {
        if (!ClaimsHeader.Names(header))
        {
            var id = DocumentationId.Parse(header);
            var name = id.Name == "#ctor" ? ".ctor" : id.Name;
            return [(Short(id.Type), name), (Short(id.Type), $"get_{name}"), (Short(id.Type), $"set_{name}")];
        }

        if (ClaimsHeader.Parse(header, out _) is not { } parsed)
        {
            return [];
        }

        var segments = parsed.Segments.Select(static segment => segment.Name).ToList();
        return parsed.Operator is { } op
            ? [.. Measures.OperatorNames[op.Token].Select(name => (segments[^1], name))]
            : [(segments[^1], ".ctor"), .. segments.Count > 1 ? (string[])[segments[^1], $"get_{segments[^1]}", $"set_{segments[^1]}"] is var names ? names.Select(name => (segments[^2], name)) : [] : []];
    }

    /// <summary>A fact's type, as a header names it, and member: <c>NodaTime.Period::Between(…)</c> is (Period, Between).</summary>
    private static (string Type, string Member)? Member(string fact)
    {
        var at = fact.IndexOf("::", StringComparison.Ordinal);
        if (at < 0)
        {
            return null;
        }

        var member = fact[(at + 2)..];
        return (Short(fact[..at]), member[..member.IndexOfAny(['(', '`', ':'])]);
    }

    /// <summary>A type's own name: no namespace, no containing type, no arity or type arguments.</summary>
    private static string Short(string type)
    {
        var plain = type.Split('<')[0];
        return plain[(plain.LastIndexOfAny(['.', '+']) + 1)..].Split('`')[0];
    }

    /// <summary>The type arguments of a generic method's call, which C# inferred or the claim wrote, by position as its
    /// signature names them (<c>!!0 = System.Int32</c>): the bracketed list the IL appends to its instantiation; null
    /// for a method that is not generic.</summary>
    private static string? Inferred(string fact)
    {
        var member = fact[(fact.IndexOf("::", StringComparison.Ordinal) + 2)..];
        var tick = member.IndexOf('`', StringComparison.Ordinal);
        if (tick < 0 || tick > member.IndexOf('(', StringComparison.Ordinal))
        {
            return null;
        }

        // An instantiation always ends the fact with its list; walk back to its opening bracket.
        var (depth, at) = (0, fact.Length);
        do
        {
            depth += fact[--at] switch { '>' => 1, '<' => -1, _ => 0 };
        }
        while (depth > 0);

        var (arguments, open) = (new List<string>(), 0);
        var start = at + 1;
        for (var next = start; next < fact.Length - 1; next++)
        {
            open += fact[next] switch { '<' => 1, '>' => -1, _ => 0 };
            if (fact[next] == ',' && open == 0)
            {
                arguments.Add(fact[start..next].Trim());
                start = next + 1;
            }
        }

        arguments.Add(fact[start..^1].Trim());
        return string.Join(", ", arguments.Select(static (argument, index) => $"!!{index} = {argument}"));
    }

    [GeneratedRegex("^PM[0-9]{4}$", RegexOptions.IgnoreCase)]
    private static partial Regex Code();
}
