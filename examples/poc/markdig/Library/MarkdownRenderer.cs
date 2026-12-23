using Markdig;

namespace Examples.MarkdownRendererDemo;

/// <summary>Example consumer of Markdig.</summary>
public static class MarkdownRenderer
{
    /// <summary>Renders trusted Markdown using the default pipeline.</summary>
    /// <remarks>
    /// <code>
    /// "Hello, world!" -- ToHtml() --> "&lt;p>Hello, world!&lt;/p>\n"
    /// "*italic*" -- ToHtml() --> "&lt;p>&lt;em>italic&lt;/em>&lt;/p>\n"
    /// "**bold**" -- ToHtml() --> "&lt;p>&lt;strong>bold&lt;/strong>&lt;/p>\n"
    /// "# Heading" -- ToHtml() --> "&lt;h1>Heading&lt;/h1>\n"
    /// "`code`" -- ToHtml() --> "&lt;p>&lt;code>code&lt;/code>&lt;/p>\n"
    /// "[link](https://example.com)" -- ToHtml() --> "&lt;p>&lt;a href=\"https://example.com\">link&lt;/a>&lt;/p>\n"
    /// "```\nvar x = 1;\n```" -- ToHtml() --> "&lt;pre>&lt;code>var x = 1;\n&lt;/code>&lt;/pre>\n"
    /// "a &amp; b" -- ToHtml() --> "&lt;p>a &amp;amp; b&lt;/p>\n"
    /// </code>
    /// </remarks>
    public static string ToHtml(string source) => Markdown.ToHtml(source);
}
