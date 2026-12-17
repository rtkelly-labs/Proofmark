using Proofmark.Expressions;

namespace Proofmark.Cel.Tests;

/// <summary>
/// The spec surface's reading of a text, through the grammar's internal spec mode: these suites pin the spec forms
/// where the grammar lives.
/// </summary>
internal static class Spec
{
    public static ParseResult Parse(string text) => Parse(new Source(text));

    public static ParseResult Parse(Source source) => Parser.Parse(source, spec: true, definition: false);

    public static ParseResult ParseDefinitionValue(Source source) => Parser.Parse(source, spec: true, definition: true);
}
