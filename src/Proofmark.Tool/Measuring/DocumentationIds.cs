using System.Text.RegularExpressions;
using System.Xml;

namespace Proofmark.Tool.Measuring;

/// <summary>A documentation ID taken apart: <c>M:NodaTime.Period.Between(NodaTime.LocalDate,NodaTime.LocalDate)</c>.</summary>
/// <param name="Id">The ID as written.</param>
/// <param name="Kind">Its kind letter: <c>M</c>, <c>P</c>, <c>T</c>, ….</param>
/// <param name="Type">The declaring type, in full.</param>
/// <param name="Name">The member's name, without its generic arity.</param>
/// <param name="Arity">The member's generic arity (<c>``2</c>), or 0.</param>
/// <param name="Parameters">Each parameter's type.</param>
/// <param name="Return">A conversion's return type (after <c>~</c>), or null.</param>
internal sealed partial record DocumentationId(string Id, char Kind, string Type, string Name, int Arity, IReadOnlyList<string> Parameters, string? Return)
{
    /// <summary>Takes <paramref name="id"/> (a kind letter and a colon, then the rest) apart, as the complexity report's
    /// <c>parse_doc_id</c> does.</summary>
    public static DocumentationId Parse(string id)
    {
        var rest = id[2..];
        string? returns = null;
        if (rest.IndexOf('~', StringComparison.Ordinal) is var tilde and >= 0)
        {
            (rest, returns) = (rest[..tilde], rest[(tilde + 1)..]);
        }

        var head = rest;
        IReadOnlyList<string> parameters = [];
        if (rest.IndexOf('(', StringComparison.Ordinal) is var open and >= 0)
        {
            head = rest[..open];
            parameters = SplitParameters(rest[(open + 1)..].TrimEnd(')'));
        }

        // The declaring type is everything before the last dot, and a run of dots (..ctor) stays with the name.
        var dot = head.LastIndexOf('.');
        while (dot > 0 && head[dot - 1] == '.')
        {
            dot--;
        }

        var type = dot >= 0 ? head[..dot] : "";
        var name = head[(dot + 1)..];
        var generic = GenericArity().Match(name);
        return generic.Success
            ? new DocumentationId(id, id[0], type, generic.Groups[1].Value, int.Parse(generic.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), parameters, returns)
            : new DocumentationId(id, id[0], type, name, 0, parameters, returns);
    }

    /// <summary>A parameter list split at its top-level commas (braces and brackets nest).</summary>
    public static IReadOnlyList<string> SplitParameters(string list)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < list.Length; i++)
        {
            depth += list[i] switch
            {
                '{' or '[' => 1,
                '}' or ']' => -1,
                _ => 0,
            };
            if (list[i] == ',' && depth == 0)
            {
                parts.Add(list[start..i]);
                start = i + 1;
            }
        }

        if (start < list.Length)
        {
            parts.Add(list[start..]);
        }

        return parts;
    }

    /// <summary>The types a documentation-ID type writes: <c>System.Func{``0,``1}</c> is three (a named type and two
    /// type-parameter references).</summary>
    public static int TypeAtoms(string type)
    {
        var bare = type.Replace("@", "", StringComparison.Ordinal).Replace("[]", "", StringComparison.Ordinal);
        return Named().Count(bare) + References().Count(GenericName().Replace(bare, ""));
    }

    /// <summary>How deep a documentation-ID type's generic arguments nest.</summary>
    public static int GenericDepth(string type)
    {
        var (depth, deepest) = (0, 0);
        foreach (var c in type)
        {
            depth += c switch
            {
                '{' => 1,
                '}' => -1,
                _ => 0,
            };
            deepest = Math.Max(deepest, depth);
        }

        return deepest;
    }

    /// <summary>The generic arity a type's own name carries: <c>IPattern`1</c> is 1; <c>``0</c> references don't count.</summary>
    public static int TypeArity(string type) =>
        TypeParameters().Matches(MethodParameters().Replace(type, "")).Sum(static match => int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));

    [GeneratedRegex("^(.*?)``(\\d+)$")]
    private static partial Regex GenericArity();

    [GeneratedRegex("[A-Za-z_][A-Za-z0-9_.`]*")]
    private static partial Regex Named();

    [GeneratedRegex("`+\\d+")]
    private static partial Regex References();

    [GeneratedRegex("[A-Za-z_][A-Za-z0-9_.]*`\\d+")]
    private static partial Regex GenericName();

    [GeneratedRegex("`(\\d+)")]
    private static partial Regex TypeParameters();

    [GeneratedRegex("``\\d+")]
    private static partial Regex MethodParameters();
}

/// <summary>
/// What a package's XML documentation lists: each type's namespace by its short name, and each method's and property's
/// overloads by declaring type and name. Read from the documentation files only; nothing is bound.
/// </summary>
internal sealed partial class Documentation
{
    private Documentation(IReadOnlyDictionary<string, string> types, IReadOnlyDictionary<(char, string, string), IReadOnlyList<DocumentationId>> groups)
    {
        Types = types;
        Groups = groups;
    }

    /// <summary>No documentation: no type and no member is known.</summary>
    public static Documentation None { get; } = Of([]);

    /// <summary>Each documented type's namespace, by its short name without arity (the last one listed wins).</summary>
    public IReadOnlyDictionary<string, string> Types { get; }

    /// <summary>Each documented method's or property's overloads, by kind, declaring type and name.</summary>
    public IReadOnlyDictionary<(char Kind, string Type, string Name), IReadOnlyList<DocumentationId>> Groups { get; }

    /// <summary>The documentation <paramref name="ids"/> list.</summary>
    public static Documentation Of(IEnumerable<string> ids)
    {
        var types = new Dictionary<string, string>(StringComparer.Ordinal);
        var groups = new Dictionary<(char, string, string), List<DocumentationId>>();
        foreach (var id in ids)
        {
            if (id.StartsWith("T:", StringComparison.Ordinal))
            {
                var full = id[2..];
                var dot = full.LastIndexOf('.');
                types[TypeArity().Replace(full[(dot + 1)..], "")] = dot >= 0 ? full[..dot] : full;
            }
            else if (id.StartsWith("M:", StringComparison.Ordinal) || id.StartsWith("P:", StringComparison.Ordinal))
            {
                var parsed = DocumentationId.Parse(id);
                var key = (parsed.Kind, parsed.Type, parsed.Name);
                groups[key] = [.. groups.GetValueOrDefault(key) ?? [], parsed];
            }
        }

        return new Documentation(types, groups.ToDictionary(static pair => pair.Key, static pair => (IReadOnlyList<DocumentationId>)pair.Value));
    }

    /// <summary>The member IDs of XML documentation <paramref name="files"/>, in order.</summary>
    public static IEnumerable<string> Read(IEnumerable<string> files)
    {
        foreach (var file in files)
        {
            using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            while (reader.Read())
            {
                if (reader is { NodeType: XmlNodeType.Element, Name: "member" } && reader.GetAttribute("name") is { } name)
                {
                    yield return name;
                }
            }
        }
    }

    [GeneratedRegex("`\\d+$")]
    private static partial Regex TypeArity();
}
