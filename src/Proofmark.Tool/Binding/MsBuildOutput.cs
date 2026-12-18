using System.Globalization;
using System.Text.RegularExpressions;
using Proofmark.Tool.Claims;

namespace Proofmark.Tool.Binding;

/// <summary>
/// Reads MSBuild's canonical diagnostic lines, <c>file(line,col): error PM0520: message [project::TargetFramework=net10.0]</c>,
/// as the console logger prints them at any verbosity. This format is the contract between the build and
/// <c>proofmark check</c>, as it is for eng/build.cs's scoreboards; its suite runs over real net10.0 and net11.0 SDK output.
/// </summary>
internal static partial class MsBuildOutput
{
    /// <summary>Each diagnostic line of <paramref name="output"/> with the project that reported it, in order; a relative
    /// file is made absolute against that project's directory.</summary>
    public static IReadOnlyList<(ToolDiagnostic Diagnostic, string? Project)> Read(string output)
    {
        var found = new List<(ToolDiagnostic, string?)>();
        foreach (var line in output.Split('\n'))
        {
            var match = Canonical().Match(line.TrimEnd('\r'));
            if (!match.Success)
            {
                continue;
            }

            var project = match.Groups["project"].Success ? match.Groups["project"].Value.Split("::")[0] : null;
            var origin = match.Groups["origin"].Value.Trim();
            var file = Path.IsPathRooted(origin) || project is null ? origin : Path.GetFullPath(origin, Path.GetDirectoryName(project)!);
            found.Add((new ToolDiagnostic(
                file,
                Number(match.Groups["line"]),
                Number(match.Groups["column"]),
                match.Groups["severity"].Value,
                match.Groups["code"].Value,
                match.Groups["message"].Value.Trim(),
                Bound: true), project));
        }

        return found;
    }

    private static int Number(Group group) => group.Success ? int.Parse(group.Value, CultureInfo.InvariantCulture) : 0;

    // origin(line,col[,endLine,endCol]): severity CODE: message [project]; the position, and the project, may be absent.
    [GeneratedRegex(@"^\s*(?<origin>.+?)(?:\((?<line>\d+)(?:,(?<column>\d+))?(?:,\d+,\d+)?\))?\s*:\s*(?<severity>error|warning|info)\s+(?<code>[A-Za-z]+\d+)\s*:\s?(?<message>.*?)(?:\s+\[(?<project>[^\[\]]+)\])?\s*$", RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant)]
    private static partial Regex Canonical();
}
