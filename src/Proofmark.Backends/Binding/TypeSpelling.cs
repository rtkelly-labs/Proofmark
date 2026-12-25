using System.Text.RegularExpressions;

namespace Proofmark.Backends.Binding;

/// <summary>
/// Compares types as a language writes them. One type has more than one spelling, so they are compared as written, then
/// without what does not tell two overloads apart, then without their packages:
/// <code>
/// const std::string&amp;    std.string    string          the same after the third
/// final long          long                          the same after the second
/// </code>
/// </summary>
internal static partial class TypeSpelling
{
    /// <summary>How closely two spellings are compared, the closest first.</summary>
    private static readonly Func<string, string>[] Forms = [Plain, Core, static type => Package().Replace(Core(type), "")];

    /// <summary>How many ways there are to compare two spellings.</summary>
    public static int Levels => Forms.Length;

    /// <summary>Whether two spellings are of one type, compared at a level from 0.</summary>
    public static bool Same(string left, string right, int level) => Forms[level](left) == Forms[level](right);

    /// <summary>One spelling of brackets, quotes and dots, and no space that says nothing: a claim's header has only square brackets.</summary>
    private static string Plain(string type) =>
        Space().Replace(type.Replace("::", ".", StringComparison.Ordinal).Replace('<', '[').Replace('>', ']').Replace('"', '\'').Trim(), static space => space.Groups["words"].Success ? " " : "");

    private static string Core(string type) => Plain(Modifier().Replace(type, " "));

    [GeneratedRegex(@"(?<words>(?<=\w)\s+(?=\w))|\s+")]
    private static partial Regex Space();

    // Annotations, qualifiers, lifetimes, references and an ellipsis.
    [GeneratedRegex(@"@[\w.]+(?:\([^()]*\))?|\b(?:const|final|readonly|volatile|mut)\b|'\w+\b(?!')|[&*]|\.\.\.")]
    private static partial Regex Modifier();

    [GeneratedRegex(@"\w+\.")]
    private static partial Regex Package();
}
