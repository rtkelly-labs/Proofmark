using System.Globalization;
using System.Security;
using System.Text;
using System.Text.Json;

namespace Proofmark.Tool.Profiling;

/// <summary>
/// Claims' times as a flame graph's frames: each claim's stack is its project, its source, its header, its line, then
/// its parse, call and check, so a frame's width is the time under it. Written as an SVG to open in a browser, or as a
/// speedscope profile (speedscope.app) to explore.
/// </summary>
internal sealed class Flame
{
    private const double Width = 1200;
    private const int Height = 18;
    private const double CharacterWidth = 7;

    private readonly SortedDictionary<string, Flame> _children = new(StringComparer.Ordinal);

    private Flame(string name) => Name = name;

    /// <summary>The frame's name.</summary>
    public string Name { get; }

    /// <summary>The microseconds under it.</summary>
    public double Value { get; private set; }

    /// <summary>Its frames, by name.</summary>
    public IEnumerable<Flame> Children => _children.Values;

    /// <summary>Each claim's stack under one root: the stacks <see cref="Stacks"/> gives.</summary>
    public static Flame Of(IReadOnlyList<ClaimProfile> claims, Func<string, string> show)
    {
        var root = new Flame("all");
        foreach (var (stack, value) in Stacks(claims, show))
        {
            root.Value += value;
            var frame = root;
            foreach (var name in stack)
            {
                if (!frame._children.TryGetValue(name, out var child))
                {
                    child = frame._children[name] = new Flame(name);
                }

                child.Value += value;
                frame = child;
            }
        }

        return root;
    }

    /// <summary>Each claim's three stacks, ending parse, call and check, with their microseconds, each path as
    /// <paramref name="show"/> gives it; a parse of 0 (a claim whose line the tool can't read) is left out.</summary>
    public static IEnumerable<(IReadOnlyList<string> Stack, double Value)> Stacks(IReadOnlyList<ClaimProfile> claims, Func<string, string> show) =>
        claims.SelectMany(claim =>
        {
            // The project frame names the project, so a file's frame names it from there.
            var source = claim.File is { } file ? Path.GetRelativePath(Path.GetDirectoryName(claim.Project)!, file).Replace('\\', '/') : claim.DocumentationId;
            string[] frames = [show(claim.Project), source, .. claim.Header is { } header ? [header] : Array.Empty<string>(), $"line {claim.Line}"];
            return new (string Phase, double Value)[] { ("parse", claim.Parse), ("call", claim.Call), ("check", claim.Check) }
                .Where(static phase => phase.Phase != "parse" || phase.Value > 0)
                .Select(phase => ((IReadOnlyList<string>)[.. frames, phase.Phase], phase.Value));
        });

    /// <summary>The frames as a self-contained SVG: the root at the bottom, each frame's title its time and share.</summary>
    public string Svg(string title)
    {
        var depth = Depth(this);
        var height = ((depth + 1) * Height) + 40;
        var svg = new StringBuilder();
        _ = svg.Append(CultureInfo.InvariantCulture, $"""<svg xmlns="http://www.w3.org/2000/svg" width="{Width + 20}" height="{height}" viewBox="0 0 {Width + 20} {height}" font-family="monospace" font-size="12">""").Append('\n')
            .Append(CultureInfo.InvariantCulture, $"""<rect width="100%" height="100%" fill="#fdfaf3"/><text x="10" y="20" font-size="15">{SecurityElement.Escape(title)}</text>""").Append('\n');
        void Draw(Flame frame, double x, int level)
        {
            var width = Value > 0 ? frame.Value / Value * Width : Width;
            var y = height - ((level + 1) * Height);
            var label = frame.Name.Length * CharacterWidth <= width - 6 ? frame.Name
                : width >= 6 + (3 * CharacterWidth) ? string.Concat(frame.Name.AsSpan(0, (int)((width - 6) / CharacterWidth) - 2), "..")
                : "";
            var share = Value > 0 ? frame.Value / Value * 100 : 100;
            _ = svg.Append(CultureInfo.InvariantCulture, $"""<g><title>{SecurityElement.Escape(frame.Name)} ({frame.Value:0.0} µs, {share:0.0}%)</title><rect x="{x + 10:0.##}" y="{y}" width="{Math.Max(width - 1, 0.1):0.##}" height="{Height - 1}" fill="{Colour(frame.Name)}" rx="2"/>""");
            _ = label.Length > 0
                ? svg.Append(CultureInfo.InvariantCulture, $"""<text x="{x + 13:0.##}" y="{y + Height - 5}">{SecurityElement.Escape(label)}</text>""")
                : svg;
            _ = svg.Append("</g>\n");
            foreach (var child in frame.Children)
            {
                Draw(child, x, level + 1);
                x += Value > 0 ? child.Value / Value * Width : 0;
            }
        }

        Draw(this, 0, 0);
        return svg.Append("</svg>\n").ToString();
    }

    /// <summary>The frames as a speedscope profile (its file format's sampled kind), each stack one sample weighed in
    /// microseconds.</summary>
    public static string Speedscope(IReadOnlyList<ClaimProfile> claims, Func<string, string> show, string title)
    {
        var stacks = Stacks(claims, show).ToList();
        var frames = stacks.SelectMany(static stack => stack.Stack).Distinct(StringComparer.Ordinal).ToList();
        var index = frames.Select((name, at) => (name, at)).ToDictionary(static frame => frame.name, static frame => frame.at, StringComparer.Ordinal);
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteString("$schema", "https://www.speedscope.app/file-format-schema.json");
            json.WriteString("name", title);
            json.WriteString("exporter", "proofmark");
            json.WriteStartObject("shared");
            json.WriteStartArray("frames");
            foreach (var name in frames)
            {
                json.WriteStartObject();
                json.WriteString("name", name);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
            json.WriteStartArray("profiles");
            json.WriteStartObject();
            json.WriteString("type", "sampled");
            json.WriteString("name", title);
            json.WriteString("unit", "microseconds");
            json.WriteNumber("startValue", 0);
            json.WriteNumber("endValue", Math.Round(stacks.Sum(static stack => stack.Value), 1));
            json.WriteStartArray("samples");
            foreach (var (stack, _) in stacks)
            {
                json.WriteStartArray();
                foreach (var name in stack)
                {
                    json.WriteNumberValue(index[name]);
                }

                json.WriteEndArray();
            }

            json.WriteEndArray();
            json.WriteStartArray("weights");
            foreach (var (_, value) in stacks)
            {
                json.WriteNumberValue(Math.Round(value, 1));
            }

            json.WriteEndArray();
            json.WriteEndObject();
            json.WriteEndArray();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static int Depth(Flame frame) => frame.Children.Select(static child => Depth(child) + 1).DefaultIfEmpty(0).Max();

    /// <summary>A frame's fill: the three phases their own, any other frame a warm colour fixed by its name.</summary>
    private static string Colour(string name) => name switch
    {
        "parse" => "#8fb8de",
        "call" => "#f0a050",
        "check" => "#9ccc8a",
        _ => Warm(name),
    };

    private static string Warm(string name)
    {
        // FNV-1a, so a name keeps its colour from run to run (string.GetHashCode is randomised per process).
        var hash = 2166136261u;
        foreach (var character in name)
        {
            hash = (hash ^ character) * 16777619u;
        }

        return string.Create(CultureInfo.InvariantCulture, $"rgb({205 + (hash % 50)},{100 + ((hash >> 8) % 130)},{40 + ((hash >> 16) % 40)})");
    }
}
