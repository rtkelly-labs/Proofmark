using System.Text;
using Proofmark.Tool.Claims;
using Proofmark.Tool.Shell;

namespace Proofmark.Tool.Commands;

/// <summary>
/// <c>proofmark format &lt;paths&gt; [--check]</c>: each <c>.claims</c> file rewritten in <see cref="ClaimsFormatter"/>'s
/// canonical layout, or with <c>--check</c> only named, exit code 1, when it isn't in it.
/// </summary>
internal static class FormatCommand
{
    public const string Help = """
        proofmark format <paths> [--check]

        Lays out each .claims file canonically, and changes no claim: each claim printed with one space around its
        arrows and four before each note, `(name = value)` definitions first in their block, four-space indents, the
        using lines sorted, one blank line between blocks. A line that doesn't parse keeps its text. No build.

        Paths: .claims files, or directories (every .claims file under them).

        Options:
          --check    Change nothing: name each file that isn't laid out canonically, and exit 1 if any is.

        Exit code: 0 when every file is (or now is) laid out canonically, 1 when --check finds one that isn't, 2 for a
        usage error.
        """;

    private static readonly OptionSpec Options = new(["--check"], new Dictionary<string, string>(StringComparer.Ordinal), Properties: false);

    private static readonly string[] Claims = [".claims"];

    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    public static async Task<int> Run(IReadOnlyList<string> args, ToolContext context, CancellationToken cancellationToken)
    {
        var arguments = Arguments.Parse(args, Options, out var error);
        error ??= arguments.Paths.Count == 0 ? "name at least one path" : null;
        var inputs = error is null ? Inputs.Resolve(context, arguments.Paths, Claims, Claims, out error) : [];
        if (error is not null)
        {
            return Output.Usage(context, error, Help);
        }

        var check = arguments.Has("--check");
        var changed = new List<string>();
        foreach (var input in inputs)
        {
            var bytes = await File.ReadAllBytesAsync(input.Path, cancellationToken).ConfigureAwait(false);
            var bom = bytes.AsSpan().StartsWith(Bom);
            var text = Encoding.UTF8.GetString(bom ? bytes[Bom.Length..] : bytes);
            var formatted = ClaimsFormatter.Format(text);
            if (formatted == text)
            {
                continue;
            }

            changed.Add(context.Show(input.Path));
            if (!check)
            {
                await File.WriteAllBytesAsync(input.Path, [.. bom ? Bom : [], .. Encoding.UTF8.GetBytes(formatted)], cancellationToken).ConfigureAwait(false);
            }
        }

        var files = inputs.Count == 1 ? "file" : "files";
        var summary = check
            ? $"{changed.Count} of {inputs.Count} {files} not laid out canonically"
            : $"{changed.Count} of {inputs.Count} {files} formatted";
        await Output.Write(context, string.Join("\n", [.. changed, summary]), cancellationToken).ConfigureAwait(false);
        return check && changed.Count > 0 ? 1 : 0;
    }
}
