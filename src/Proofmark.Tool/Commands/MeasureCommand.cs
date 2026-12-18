using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Proofmark.Tool.Measuring;
using Proofmark.Tool.Shell;

namespace Proofmark.Tool.Commands;

/// <summary>
/// <c>proofmark measure &lt;paths&gt;</c>: the complexity report's measures of each claim line and each file, as a table
/// or JSON.
/// </summary>
internal static partial class MeasureCommand
{
    public const string Help = """
        proofmark measure <paths> [options]

        Measures each .claims file and its claim lines: tokens, nesting, lambdas, the types and definitions a line names,
        its free names, what type inference must find (inference), the types it writes that the binder could find alone
        (noise), and a score that weighs them. No build: it reads the files, and the packages' XML documentation for
        their type names and overloads.

        Paths: .claims files, or directories (every .claims file under them).

        Options:
          --docs <file.xml>        A package's XML documentation (repeatable).
          --import <namespace>     A namespace the claims import (repeatable), beside each file's using lines and its
                                   project's [assembly: ProofmarkNamespace("...")] lines.
          --type-helper <name>     A registered helper whose only job is to carry a type argument (repeatable).
          --lines                  A row per claim line, not per file.
          --format text|json       Output format (default text).

        Exit code: 0, or 2 for a usage error.
        """;

    private static readonly OptionSpec Options = new(
        ["--lines"],
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["--docs"] = "--docs",
            ["--import"] = "--import",
            ["--type-helper"] = "--type-helper",
            ["--format"] = "--format",
        },
        Properties: false);

    private static readonly string[] Claims = [".claims"];

    public static async Task<int> Run(IReadOnlyList<string> args, ToolContext context, CancellationToken cancellationToken)
    {
        var arguments = Arguments.Parse(args, Options, out var error);
        var format = arguments.Value("--format") ?? "text";
        error ??= format is "text" or "json" ? null : $"--format is text or json, not '{format}'";
        error ??= arguments.Paths.Count == 0 ? "name at least one path" : null;
        error ??= arguments.Values("--docs").Where(docs => !File.Exists(context.Full(docs))).Select(static docs => $"{docs} is no file").FirstOrDefault();
        var inputs = error is null ? Inputs.Resolve(context, arguments.Paths, Claims, Claims, out error) : [];
        if (error is not null)
        {
            return Output.Usage(context, error, Help);
        }

        var documentation = Documentation.Of([.. Documentation.Read(arguments.Values("--docs").Select(context.Full))]);
        var files = new List<FileMeasure>();
        foreach (var input in inputs)
        {
            var (blocks, imports) = ClaimsCorpus.Read(await File.ReadAllTextAsync(input.Path, cancellationToken).ConfigureAwait(false));
            var registered = input.Project is { } project ? await Registered(project, cancellationToken).ConfigureAwait(false) : [];
            var settings = MeasureSettings.For(documentation, [.. arguments.Values("--import"), .. imports, .. registered], arguments.Values("--type-helper"));
            files.Add(Measures.Of(context.Show(input.Path), blocks, documentation, settings));
        }

        var output = format == "json"
            ? JsonSerializer.Serialize(new MeasureReport([.. files.Select(MeasuredFile.Of)]), ToolJson.Readable.MeasureReport)
            : arguments.Has("--lines") ? LineTable(files) : FileTable(files);
        output += documentation.Types.Count == 0 && format == "text" ? " (no --docs: no overloads or package types known)" : "";
        await Output.Write(context, output, cancellationToken).ConfigureAwait(false);
        return 0;
    }

    /// <summary>The namespaces a project imports for its claims: each <c>[assembly: ProofmarkNamespace("...")]</c> line of
    /// its C# files.</summary>
    internal static async Task<IReadOnlyList<string>> Registered(string project, CancellationToken cancellationToken)
    {
        var names = new List<string>();
        foreach (var file in Inputs.Walk(Path.GetDirectoryName(project)!).Where(static file => file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
        {
            var text = await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
            names = [.. names, .. ProofmarkNamespace().Matches(text).Select(static match => match.Groups[1].Value)];
        }

        return names;
    }

    private static string FileTable(List<FileMeasure> files) => Table(
        ["file", "claims", "tokens", "mean score", "line noise", "header noise", "noise/claim"],
        [.. files.Select(static file => new[]
        {
            file.File, Number(file.Claims.Count), Number(file.Tokens), Decimal(file.MeanScore), Number(file.LineNoise), Number(file.HeaderNoise), Decimal(file.NoisePerClaim, "0.00"),
        })],
        $"{Count(files.Count, "file")}, {Count(files.Sum(static file => file.Claims.Count), "claim")}, line noise {files.Sum(static file => file.LineNoise)}, header noise {files.Sum(static file => file.HeaderNoise)}");

    private static string LineTable(List<FileMeasure> files) => Table(
        ["claim", "score", "tokens", "depth", "lambdas", "types", "defs", "free", "overloads", "tparams", "open", "inference", "noise"],
        [.. files.SelectMany(static file => file.Claims.Select(claim => new[]
        {
            $"{file.File}:{claim.Line}", Decimal(claim.Score), Number(claim.Tokens), Number(claim.Depth), Number(claim.Lambdas), Number(claim.TypeMentions),
            Number(claim.DefinitionsUsed), Number(claim.FreeNames.Count), Number(claim.OverloadsSameCount), Number(claim.TypeParameters), Number(claim.OpenLiterals),
            Number(claim.Inference), Number(claim.LineNoise),
        }))],
        $"{Count(files.Sum(static file => file.Claims.Count), "claim")} in {Count(files.Count, "file")}");

    /// <summary>Rows under a header, the first column left-aligned and the rest right-aligned, then a summary line.</summary>
    internal static string Table(string[] header, List<string[]> rows, string summary)
    {
        var widths = header.Select((name, column) => rows.Select(row => row[column].Length).Append(name.Length).Max()).ToArray();
        string Row(string[] cells) => string.Join("  ", cells.Select((cell, column) => column == 0 ? cell.PadRight(widths[0]) : cell.PadLeft(widths[column]))).TrimEnd();
        return string.Join("\n", [Row(header), .. rows.Select(Row), summary]);
    }

    internal static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Decimal(double value, string format = "0.0") => value.ToString(format, CultureInfo.InvariantCulture);

    [GeneratedRegex("""^\s*\[assembly:\s*ProofmarkNamespace\("([^"]+)"\)\]""", RegexOptions.Multiline)]
    private static partial Regex ProofmarkNamespace();
}
