using Proofmark.Expressions;

namespace Proofmark.Scenarios;

/// <summary>
/// The spec surface's expression front end: strict CEL, as <see cref="Parser"/> reads it, plus the spec forms that
/// claims and Gherkin steps use: named call arguments, lambdas as call arguments, zero-argument lambdas and a lambda as
/// a definition's whole value. Every one lowers to Proofmark.Cel's tree, and a text strict CEL accepts gives the same
/// tree here. It never throws: bad input gives a diagnostic.
/// </summary>
/// <example>
/// <code>
/// SpecParser.Parse("NewPet(name: \"Rex\")").Expression.ToString()  ──▶ "NewPet(name: \"Rex\")"
/// Parser.Parse("NewPet(name: \"Rex\")").Diagnostics[0].Message       ──▶ "named arguments aren't CEL; pass 'name' by position"
/// SpecParser.ParseDefinitionValue(new Source("x => x + 1")).Expression ──▶ LambdaExpr(["x"], x + 1)
/// </code>
/// </example>
public static class SpecParser
{
    /// <summary>Parses a spec expression that starts at line 1, column 1.</summary>
    /// <param name="text">The expression text.</param>
    /// <returns>The tree, or the diagnostics.</returns>
    public static ParseResult Parse(string text) => Parse(new Source(text));

    /// <summary>Parses a spec expression whose diagnostics should point at its host document.</summary>
    /// <param name="source">The expression text and its host position.</param>
    /// <returns>The tree, or the diagnostics.</returns>
    public static ParseResult Parse(Source source) => Parser.Parse(source, spec: true, definition: false);

    /// <summary>
    /// Parses the value of a named definition, such as the <c>x =&gt; x + 1</c> of <c>(f = x =&gt; x + 1)</c>: an expression,
    /// or a lambda, which <see cref="Parse(Source)"/> refuses outside a call. The definition's own syntax belongs to its host.
    /// </summary>
    /// <param name="source">The value's text and its host position.</param>
    /// <returns>The tree, or the diagnostics.</returns>
    public static ParseResult ParseDefinitionValue(Source source) => Parser.Parse(source, spec: true, definition: true);
}
