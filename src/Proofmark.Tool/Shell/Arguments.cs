namespace Proofmark.Tool.Shell;

/// <summary>A command's options: which take no value, and which take one (each with its spellings).</summary>
/// <param name="Flags">Options that take no value, such as <c>--check</c>.</param>
/// <param name="Values">Each spelling of an option that takes a value, mapped to its long name: <c>-c</c> to <c>--configuration</c>.</param>
/// <param name="Properties">Whether <c>-p:Name=Value</c> (or <c>--property:Name=Value</c>) passes MSBuild properties through.</param>
internal sealed record OptionSpec(IReadOnlyCollection<string> Flags, IReadOnlyDictionary<string, string> Values, bool Properties);

/// <summary>A command line, read without reflection: its paths, its options, and the MSBuild properties it passes through.</summary>
internal sealed class Arguments
{
    private readonly Dictionary<string, List<string>> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _flags = new(StringComparer.Ordinal);

    private Arguments()
    {
    }

    /// <summary>The arguments that are no option, in order.</summary>
    public List<string> Paths { get; } = [];

    /// <summary>Each <c>-p:Name=Value</c>, as <c>Name=Value</c>.</summary>
    public List<string> Properties { get; } = [];

    /// <summary>Whether the option was given.</summary>
    public bool Has(string flag) => _flags.Contains(flag);

    /// <summary>The value of an option, by its long name (the last, when it is given more than once), or null.</summary>
    public string? Value(string name) => _values.GetValueOrDefault(name)?[^1];

    /// <summary>Every value of an option given more than once, by its long name, in order.</summary>
    public IReadOnlyList<string> Values(string name) => _values.GetValueOrDefault(name) ?? [];

    /// <summary>Reads <paramref name="args"/> by <paramref name="spec"/>; <paramref name="error"/> says what was wrong, or is null.</summary>
    public static Arguments Parse(IReadOnlyList<string> args, OptionSpec spec, out string? error)
    {
        var read = new Arguments();
        error = null;
        for (var i = 0; i < args.Count && error is null; i++)
        {
            var arg = args[i];
            var (name, inline) = arg.IndexOf('=', StringComparison.Ordinal) is > 2 and var at && arg.StartsWith("--", StringComparison.Ordinal)
                ? (arg[..at], arg[(at + 1)..])
                : (arg, null);
            if (spec.Properties && (arg.StartsWith("-p:", StringComparison.Ordinal) || arg.StartsWith("--property:", StringComparison.Ordinal)))
            {
                var property = arg[(arg.IndexOf(':', StringComparison.Ordinal) + 1)..];
                if (property.IndexOf('=', StringComparison.Ordinal) < 1)
                {
                    error = $"'{arg}' sets no property; write -p:Name=Value";
                }

                read.Properties.Add(property);
            }
            else if (spec.Flags.Contains(name) && inline is null)
            {
                _ = read._flags.Add(name);
            }
            else if (spec.Values.TryGetValue(name, out var option))
            {
                var value = inline ?? (i + 1 < args.Count ? args[++i] : null);
                if (value is null)
                {
                    error = $"{name} needs a value";
                }
                else
                {
                    read._values[option] = [.. read.Values(option), value];
                }
            }
            else if (arg.StartsWith('-') && arg.Length > 1)
            {
                error = $"'{arg}' is no option of this command";
            }
            else
            {
                read.Paths.Add(arg);
            }
        }

        return read;
    }
}
