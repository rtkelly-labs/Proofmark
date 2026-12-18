using System.Text;
using Proofmark.Claims.Headers;
using Proofmark.Tool.Claims;
using Proofmark.Tool.Measuring;
using Proofmark.Tool.Optimising;
using Proofmark.Tool.Shell;

namespace Proofmark.Tool.Commands;

/// <summary>
/// <c>proofmark optimise &lt;paths&gt;</c>: the qualifiers a claim line need not write, dropped where its compiled test
/// then binds the same members and types; printed, or written with <c>--write</c>.
/// </summary>
internal static class OptimiseCommand
{
    public const string Help = """
        proofmark optimise <paths> [options]

        Shortens claims without changing what they bind:
          R1  drops a namespace the claims import:   throws NodaTime.Text.InvalidPatternException  ->  throws InvalidPatternException
          R2  calls the documented member bare:      Period.Between(a, b)  ->  Between(a, b)   (under Period.Between's header)
          R3  writes a header with fewer types:      Duration.Divide(Duration, long)  ->  Duration.Divide(_, long)
        Needs a build: each project is built in a scratch folder, its .claims files as they are and as rewritten (the files
        and the project's build output are untouched; restore runs as dotnet build's would, so -p properties that change it
        update obj's restore files), and a rewrite is kept only where the claims' compiled tests bind the
        same members, types and constants. R3 tries each header's spellings, least specific first, one build a round, and
        keeps the first under which its claims bind the same; without a build it lists one only where --docs narrow it to
        one overload. It prints each rewrite; --write applies those kept.

        Paths: .claims files, or directories (every .claims file under them).

        Options:
          --write                    Rewrite the files with the rewrites that bind the same.
          --no-build                 List the rewrites unproven: no build, so no --write.
          --docs <file.xml>          A package's XML documentation (repeatable), as for measure.
          --import <namespace>       A namespace the claims import (repeatable), as for measure.
          -c, --configuration <c>    The build configuration.
          -f, --framework <tfm>      Build one target framework (default: the project's first).
          -p:Name=Value              An MSBuild property for the build.

        Exit code: 0, 1 when a project does not build, 2 for a usage error.
        """;

    private static readonly OptionSpec Options = new(
        ["--write", "--no-build"],
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["--docs"] = "--docs",
            ["--import"] = "--import",
            ["-c"] = "--configuration",
            ["--configuration"] = "--configuration",
            ["-f"] = "--framework",
            ["--framework"] = "--framework",
        },
        Properties: true);

    private static readonly string[] Claims = [".claims"];

    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    public static async Task<int> Run(IReadOnlyList<string> args, ToolContext context, CancellationToken cancellationToken)
    {
        var arguments = Arguments.Parse(args, Options, out var error);
        var (write, noBuild) = (arguments.Has("--write"), arguments.Has("--no-build"));
        error ??= write && noBuild ? "--write needs the build that proves each rewrite: drop --no-build" : null;
        error ??= arguments.Paths.Count == 0 ? "name at least one path" : null;
        error ??= arguments.Values("--docs").Where(docs => !File.Exists(context.Full(docs))).Select(static docs => $"{docs} is no file").FirstOrDefault();
        var inputs = error is null ? Inputs.Resolve(context, arguments.Paths, Claims, Claims, out error) : [];
        if (error is not null)
        {
            return Output.Usage(context, error, Help);
        }

        var documentation = Documentation.Of([.. Documentation.Read(arguments.Values("--docs").Select(context.Full))]);
        var files = new List<Candidates>();
        foreach (var input in inputs)
        {
            var bytes = await File.ReadAllBytesAsync(input.Path, cancellationToken).ConfigureAwait(false);
            var bom = bytes.AsSpan().StartsWith(Bom);
            var text = Encoding.UTF8.GetString(bom ? bytes[Bom.Length..] : bytes);
            var (blocks, imports) = ClaimsCorpus.Read(text);
            var registered = input.Project is { } project ? await MeasureCommand.Registered(project, cancellationToken).ConfigureAwait(false) : [];
            var settings = MeasureSettings.For(documentation, [.. arguments.Values("--import"), .. imports, .. registered], []);
            var measured = Measures.Of(input.Path, blocks, documentation, settings);
            var headers = blocks
                .Where(static block => block.Claims.Count > 0 && ClaimsHeader.Names(block.Header))
                .Select(block => (Block: block, Parsed: ClaimsHeader.Parse(block.Header, out _)))
                .Where(static found => found.Parsed is not null)
                .Select(found => new HeaderCandidate(found.Block.Line, found.Block.Header, Rungs(found.Parsed!, noBuild, documentation), [.. found.Block.Claims.Select(static claim => claim.Line)]))
                .Where(static header => header.Rungs.Count > 0)
                .ToList();
            files.Add(new Candidates(input, bom, text, [.. measured.Claims.Where(static claim => claim.Rewrites.Count > 0).Select(static claim => (claim.Line, claim.Rewrites))], headers));
        }

        // Each line's verdict: null when it binds the same, else why it is refused; and each header's kept spelling.
        var verdicts = new Dictionary<(string File, int Line), string?>();
        var spelled = new Dictionary<(string File, int Line), string>();
        var failed = new List<ToolDiagnostic>();
        foreach (var group in files.Where(static file => file.Lines.Count > 0 || file.Headers.Count > 0).GroupBy(static file => file.Input.Project, StringComparer.Ordinal))
        {
            var lines = group.SelectMany(static file => file.Lines.Select(line => (file.Input.Path, line.Line))).ToList();
            if (noBuild || group.Key is null)
            {
                var reason = noBuild ? "not proven (--no-build)" : "not proven: no project builds this file";
                lines.ForEach(line => verdicts[line] = reason);
                foreach (var file in group)
                {
                    file.Headers.ToList().ForEach(header => (verdicts[(file.Input.Path, header.Line)], spelled[(file.Input.Path, header.Line)]) = (reason, header.Rungs[0]));
                }

                continue;
            }

            var proof = await Prove(context, arguments, group.Key, [.. group], cancellationToken).ConfigureAwait(false);
            failed = [.. failed, .. proof.Failed];
            lines.ForEach(line => verdicts[line] = proof.Failed.Count > 0 ? "not proven: the project does not build" : proof.Refused.GetValueOrDefault(line));
            if (proof.Failed.Count == 0 && group.Any(static file => file.Headers.Count > 0))
            {
                var held = group.ToDictionary(static file => file.Input.Path, file => Apply(file.Text, [.. file.Lines.Where(line => !proof.Refused.ContainsKey((file.Input.Path, line.Line)))]), StringComparer.Ordinal);
                foreach (var (spot, spelling) in await Respell(context, arguments, group.Key, [.. group], held, proof.Before, cancellationToken).ConfigureAwait(false))
                {
                    (verdicts[spot], spelled[spot]) = (null, spelling);
                }
            }
        }

        var report = new List<string>(failed.Select(diagnostic => CheckCommand.Line(diagnostic, context)));
        foreach (var file in files)
        {
            var listed = file.Lines.Select(line => (line.Line, Text: string.Join(", ", line.Rewrites.Select(static rewrite => $"{rewrite.Rule} drops '{rewrite.Removed}'"))))
                .Concat(file.Headers.Where(header => spelled.ContainsKey((file.Input.Path, header.Line))).Select(header => (header.Line, Text: $"R3 writes '{spelled[(file.Input.Path, header.Line)]}' for '{header.Written}'")))
                .OrderBy(static found => found.Line);
            report = [.. report, .. listed.Select(found =>
                $"{context.Show(file.Input.Path)}:{found.Line}: {found.Text}" + (verdicts[(file.Input.Path, found.Line)] is { } refused ? $": {refused}" : ""))];
            var kept = file.Lines.Where(line => verdicts[(file.Input.Path, line.Line)] is null).ToList();
            var respelled = file.Headers.Where(header => spelled.ContainsKey((file.Input.Path, header.Line)) && verdicts[(file.Input.Path, header.Line)] is null)
                .Select(header => (header.Line, spelled[(file.Input.Path, header.Line)])).ToList();
            if (write && kept.Count + respelled.Count > 0)
            {
                await File.WriteAllBytesAsync(file.Input.Path, [.. file.Bom ? Bom : [], .. Encoding.UTF8.GetBytes(Respelled(Apply(file.Text, kept), respelled))], cancellationToken).ConfigureAwait(false);
            }
        }

        var same = verdicts.Count(static verdict => verdict.Value is null);
        var rest = verdicts.Count - same;
        report.Add($"{Count(same, "line")} {(same == 1 ? "binds" : "bind")} the same when rewritten{(write ? ", written" : same > 0 ? " (--write applies them)" : "")}; {rest} not rewritten");
        await Output.Write(context, string.Join("\n", report), cancellationToken).ConfigureAwait(false);
        return failed.Count > 0 ? 1 : 0;
    }

    /// <summary>A header's R3 spellings to try: with a build, its whole ladder; without one, the first the docs narrow to
    /// one overload, so a listed spelling is one the build would likely keep.</summary>
    private static IReadOnlyList<string> Rungs(ClaimsHeader header, bool noBuild, Documentation documentation) =>
        noBuild
            ? [.. HeaderLadder.Of(header).Where(rung => Measures.Resolve(ClaimsHeader.Parse(rung, out _)!, documentation).Narrowed.Count == 1).Take(1)]
            : HeaderLadder.Of(header);

    /// <summary>
    /// R3: with the kept R1 and R2 rewrites held, each header is built with its next spelling until every claim of its
    /// block binds as it did, and no other line moved; one build a round, every header at once, until a round refuses
    /// none. A header whose spellings all bind differently keeps what it writes.
    /// </summary>
    private static async Task<Dictionary<(string File, int Line), string>> Respell(
        ToolContext context, Arguments arguments, string project, List<Candidates> files, Dictionary<string, string> held, FactsResult before, CancellationToken cancellationToken)
    {
        var was = files.ToDictionary(static file => file.Input.Path, static file => file.Text.Split('\n'), StringComparer.Ordinal);
        var headers = files.SelectMany(static file => file.Headers.Select(header => (File: file.Input.Path, Header: header))).ToList();

        // Each header still trying, at its rung; a block no test binds proves nothing.
        var at = headers.Where(found => found.Header.Claims.Any(line => before.Facts.ContainsKey((found.File, line)))).ToDictionary(static found => found, static _ => 0);
        while (at.Count > 0)
        {
            var texts = held.ToDictionary(
                static pair => pair.Key,
                pair => Respelled(pair.Value, [.. at.Where(trying => trying.Key.File == pair.Key).Select(static trying => (trying.Key.Header.Line, trying.Key.Header.Rungs[trying.Value]))]),
                StringComparer.Ordinal);
            var after = await context.Facts.Bind(new FactsRequest(project, arguments.Value("--configuration"), arguments.Value("--framework"), arguments.Properties, texts), cancellationToken).ConfigureAwait(false);
            var now = texts.ToDictionary(static pair => pair.Key, static pair => pair.Value.Split('\n'), StringComparer.Ordinal);
            bool Same((string File, int Line) spot) =>
                before.Facts.ContainsKey(spot) == after.Facts.ContainsKey(spot) && Binds(before, was, spot).SequenceEqual(Binds(after, now, spot), StringComparer.Ordinal);

            var blocks = at.Keys.SelectMany(static found => found.Header.Claims.Select(line => (found.File, line))).ToHashSet();
            var moved = before.Facts.Keys.Concat(after.Facts.Keys).Where(spot => !blocks.Contains(spot) && !Same(spot)).Select(static spot => spot.File).ToHashSet(StringComparer.Ordinal);
            var refused = at.Keys.Where(found =>
                    moved.Contains(found.File)
                    || after.Diagnostics.Any(diagnostic => diagnostic.IsError && diagnostic.File == found.File && (diagnostic.Line == found.Header.Line || found.Header.Claims.Contains(diagnostic.Line)))
                    || !found.Header.Claims.All(line => Same((found.File, line))))
                .ToList();
            refused = refused.Count == 0 && !after.Succeeded ? [.. at.Keys] : refused;
            if (refused.Count == 0)
            {
                break;
            }

            foreach (var found in refused)
            {
                at[found]++;
                if (at[found] == found.Header.Rungs.Count)
                {
                    at.Remove(found);
                }
            }
        }

        return at.ToDictionary(static trying => (trying.Key.File, trying.Key.Header.Line), static trying => trying.Key.Header.Rungs[trying.Value]);
    }

    /// <summary><paramref name="text"/> with each header line written as its new spelling, its line ending kept.</summary>
    private static string Respelled(string text, IReadOnlyList<(int Line, string Spelling)> headers)
    {
        var all = text.Split('\n');
        foreach (var (line, spelling) in headers)
        {
            all[line - 1] = spelling + (all[line - 1].EndsWith('\r') ? "\r" : "");
        }

        return string.Join('\n', all);
    }

    /// <summary>
    /// Builds the project's files as they are, then rewritten, and refuses each line that binds differently, became no
    /// test, or gave an error; until a build of exactly the kept rewrites binds each of their lines the same and every
    /// other line as before.
    /// </summary>
    private static async Task<(List<ToolDiagnostic> Failed, Dictionary<(string, int), string> Refused, FactsResult Before)> Prove(
        ToolContext context, Arguments arguments, string project, List<Candidates> files, CancellationToken cancellationToken)
    {
        FactsRequest Request(Dictionary<string, string> texts) =>
            new(project, arguments.Value("--configuration"), arguments.Value("--framework"), arguments.Properties, texts);

        var before = await context.Facts.Bind(Request([]), cancellationToken).ConfigureAwait(false);
        if (!before.Succeeded)
        {
            return ([.. before.Diagnostics.Where(static diagnostic => diagnostic.IsError)], [], before);
        }

        var was = files.ToDictionary(static file => file.Input.Path, static file => file.Text.Split('\n'), StringComparer.Ordinal);
        var refused = new Dictionary<(string, int), string>();
        var kept = files.SelectMany(static file => file.Lines.Select(line => (File: file, Line: line))).ToList();
        while (kept.Count > 0)
        {
            var texts = files.ToDictionary(static file => file.Input.Path, file => Apply(file.Text, [.. kept.Where(found => found.File == file).Select(static found => found.Line)]), StringComparer.Ordinal);
            var after = await context.Facts.Bind(Request(texts), cancellationToken).ConfigureAwait(false);
            var now = texts.ToDictionary(static pair => pair.Key, static pair => pair.Value.Split('\n'), StringComparer.Ordinal);
            bool Same((string File, int Line) spot) => Binds(before, was, spot).SequenceEqual(Binds(after, now, spot), StringComparer.Ordinal)
                && before.Facts.ContainsKey(spot) && after.Facts.ContainsKey(spot);
            var rewritten = kept.Select(static found => (found.File.Input.Path, found.Line.Line)).ToHashSet();
            var spots = before.Facts.Keys.Concat(after.Facts.Keys).Distinct().ToList();
            var disturbed = spots.Where(spot => !rewritten.Contains(spot) && !Same(spot)).Select(static spot => spot.File).ToHashSet(StringComparer.Ordinal);
            var newly = kept
                .Select(found => (Spot: (found.File.Input.Path, found.Line.Line), Reason: Refusal(before, after, found.File.Input.Path, found.Line.Line, disturbed, Same)))
                .Where(static found => found.Reason is not null)
                .ToList();
            newly = newly.Count == 0 && !after.Succeeded ? [.. rewritten.Select(static spot => (spot, (string?)"the rewritten files do not build"))] : newly;
            if (newly.Count == 0)
            {
                break;
            }

            newly.ForEach(found => refused[found.Spot] = found.Reason!);
            kept = [.. kept.Where(found => !refused.ContainsKey((found.File.Input.Path, found.Line.Line)))];
        }

        return ([], refused, before);
    }

    private static string? Refusal(FactsResult before, FactsResult after, string file, int line, HashSet<string> disturbed, Func<(string, int), bool> same) =>
        after.Diagnostics.FirstOrDefault(diagnostic => diagnostic.IsError && diagnostic.File == file && diagnostic.Line == line) is { } error
            ? $"refused, {error.Code}: {error.Message}"
            : !before.Facts.ContainsKey((file, line)) ? "not proven: no test binds this line"
            : !same((file, line)) ? "refused: binds differently"
            : disturbed.Contains(file) ? "refused: the file's rewrites change what another line binds"
            : null;

    /// <summary>
    /// What a line binds, less the strings that are its own text or part of it: a generated test carries its claim's text
    /// (to name the test and its failures), which a rewrite changes by design. A string the claim writes is the same text
    /// on both sides; a const string the rewrite rebound still shows, unless both values happen to be in the line.
    /// </summary>
    private static IEnumerable<string> Binds(FactsResult result, Dictionary<string, string[]> lines, (string File, int Line) spot)
    {
        var text = lines.TryGetValue(spot.File, out var all) && spot.Line <= all.Length ? all[spot.Line - 1].Trim() : null;
        return (result.Facts.GetValueOrDefault(spot) ?? []).Where(fact =>
            text is null || !fact.StartsWith("ldstr \"", StringComparison.Ordinal) || fact[7..^1] is not { Length: > 0 } value
            || !(text.Contains(value, StringComparison.Ordinal) || value.Contains(text, StringComparison.Ordinal)));
    }

    /// <summary><paramref name="text"/> with each line's rewrites made: each drops its text at its offset after the line's
    /// indentation, last first.</summary>
    private static string Apply(string text, IReadOnlyList<(int Line, IReadOnlyList<Rewrite> Rewrites)> lines)
    {
        var all = text.Split('\n');
        foreach (var (number, rewrites) in lines)
        {
            var line = all[number - 1];
            var indent = line.Length - line.TrimStart().Length;
            all[number - 1] = rewrites.OrderByDescending(static rewrite => rewrite.Start)
                .Aggregate(line, (current, rewrite) => current.Remove(indent + rewrite.Start, rewrite.Removed.Length));
        }

        return string.Join('\n', all);
    }

    private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";

    /// <summary>A file's text and the lines optimise would rewrite.</summary>
    private sealed record Candidates(Input Input, bool Bom, string Text, IReadOnlyList<(int Line, IReadOnlyList<Rewrite> Rewrites)> Lines, IReadOnlyList<HeaderCandidate> Headers);

    /// <summary>A header R3 may write with less: its line, what it writes, its spellings to try, and its block's claim lines.</summary>
    private sealed record HeaderCandidate(int Line, string Written, IReadOnlyList<string> Rungs, IReadOnlyList<int> Claims);
}
