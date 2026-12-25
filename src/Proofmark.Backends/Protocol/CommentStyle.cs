using System.Text.Json;

namespace Proofmark.Backends.Protocol;

/// <summary>How a block of claims opens in a language's comments: by a line, a tag or an indent.</summary>
/// <param name="Open">The line that opens it, such as <c>```claims</c>, or null for one an indent opens.</param>
/// <param name="Close">The line that closes it; null for a tag's, which the next tag or the comment's end closes.</param>
/// <param name="Indent">What each of its lines starts with after the comment's marker, such as a tab.</param>
internal sealed record CommentBlock(string? Open, string? Close, string? Indent);

/// <summary>
/// Where a language keeps claims in its source, as its backend says in <c>hello</c> (docs/18-backends.md): so each language
/// plugs in the comments its own tools keep as written, and the engine knows none of them.
/// </summary>
/// <param name="Files">The extensions of its source files, such as <c>.go</c>.</param>
/// <param name="Blocks">What opens a block; a <c>```claims</c> fence does in every language.</param>
/// <param name="Above">Whether a comment is under what it documents, as a docstring is.</param>
/// <param name="Members">Every member's name, from a language that registers them; null from one that finds them by name.</param>
internal sealed record CommentStyle(IReadOnlyList<string> Files, IReadOnlyList<CommentBlock> Blocks, bool Above, IReadOnlyList<string>? Members)
{
    /// <summary>A fence, which a page has too.</summary>
    public static CommentBlock Fence { get; } = new("```claims", "```", null);

    /// <summary>What a backend that says nothing about comments has: no source files.</summary>
    public static CommentStyle None { get; } = new([], [Fence], Above: false, null);

    /// <summary>Reads the <c>comments</c> of a <c>hello</c>; any part may be left out.</summary>
    /// <exception cref="InvalidOperationException">A part is of another JSON type.</exception>
    public static CommentStyle Read(JsonElement hello)
    {
        if (!hello.TryGetProperty("comments", out var comments))
        {
            return None;
        }

        var blocks = comments.TryGetProperty("blocks", out var written) ? written.EnumerateArray().Select(static block => new CommentBlock(Text(block, "open"), Text(block, "close"), Text(block, "indent"))) : [];
        return new CommentStyle(
            Texts(comments, "files") ?? [],
            [Fence, .. blocks.Where(static block => (block.Open ?? block.Indent) is { Length: > 0 })],
            comments.TryGetProperty("above", out var above) && above.GetBoolean(),
            Texts(comments, "members"));
    }

    private static string? Text(JsonElement of, string name) => of.TryGetProperty(name, out var text) ? text.GetString() : null;

    private static List<string>? Texts(JsonElement of, string name) =>
        of.TryGetProperty(name, out var texts) ? [.. texts.EnumerateArray().Select(static text => text.GetString() ?? "")] : null;
}
