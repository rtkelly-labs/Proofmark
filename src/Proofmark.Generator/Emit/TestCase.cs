using Proofmark.Generator.Model;

namespace Proofmark.Generator.Emit;

/// <summary>
/// The emitter seam: a test case with this name, these traits and this body. Every front end (doc-comment claims,
/// Gherkin scenarios) builds these, and only an <see cref="ITestEmitter"/> knows the test framework. A case with
/// <see cref="Rows"/> is a theory: one run per row, with the row's values bound to <see cref="Parameters"/>.
/// <code>
/// TestCase("Map_some_2", [], "…", spot)                         ──▶ one [Fact]
/// TestCase("Map", [], "…", spot, [int x], [row(1), row(2)])     ──▶ one [Theory], two rows
/// </code>
/// </summary>
/// <param name="Name">The method name: a C# identifier, unique in its class.</param>
/// <param name="DisplayName">What a test runner shows: the claim line or the scenario title.</param>
/// <param name="Traits">Categories (Gherkin tags, the documented member).</param>
/// <param name="Body">C# statements, one or more lines. They may <c>await</c> when <see cref="IsAsync"/> is set.</param>
/// <param name="Spot">Where the body comes from. The emitter maps every body line to it with <c>#line</c>, so a
/// failure's top frame is the claim's own line.</param>
internal sealed record TestCase(string Name, string DisplayName, EquatableArray<TestTrait> Traits, string Body, SourceSpot Spot)
{
    /// <summary>The theory's parameters, in order. Empty for a single case.</summary>
    public EquatableArray<TestParameter> Parameters { get; init; } = EquatableArray<TestParameter>.Empty;

    /// <summary>The theory's rows. Empty for a single case.</summary>
    public EquatableArray<TestRow> Rows { get; init; } = EquatableArray<TestRow>.Empty;

    /// <summary>Whether <see cref="Body"/> awaits; only then is the test method <c>async</c>.</summary>
    public bool IsAsync { get; init; }
}

/// <summary>
/// A trait: a name and a value. A bare tag is <c>("Category", "smoke")</c>, a <c>@name:value</c> tag is
/// <c>("name", "value")</c>, and a doc claim carries <c>("Member", docId)</c>.
/// </summary>
/// <param name="Name">The trait name.</param>
/// <param name="Value">The trait value.</param>
internal sealed record TestTrait(string Name, string Value);

/// <summary>A theory parameter: its C# type and name.</summary>
/// <param name="Type">The fully qualified C# type, such as <c>global::System.Int32</c>.</param>
/// <param name="Name">The parameter name, a C# identifier.</param>
internal sealed record TestParameter(string Type, string Name);

/// <summary>
/// One theory row. Each argument is a C# expression already typed by the front end (an Examples cell is a typed
/// expression, not text), so rows are built in the test body, not passed through attributes.
/// </summary>
/// <param name="DisplayName">What a test runner shows for this row.</param>
/// <param name="Arguments">One C# expression per parameter, in order.</param>
/// <param name="Spot">Where the row is written: an Examples row, or an aligned claim line.</param>
internal sealed record TestRow(string DisplayName, EquatableArray<string> Arguments, SourceSpot Spot)
{
    /// <summary>Traits of this row alone, such as an Examples block's tags. Empty by default.</summary>
    public EquatableArray<TestTrait> Traits { get; init; } = EquatableArray<TestTrait>.Empty;
}

/// <summary>The generated test class: one per documented member, or one per feature.</summary>
/// <param name="Namespace">The namespace of the generated class.</param>
/// <param name="Name">The class name, a C# identifier.</param>
/// <param name="Cases">The tests, in source order.</param>
internal sealed record TestClass(string Namespace, string Name, EquatableArray<TestCase> Cases);

/// <summary>Writes test classes as source for one test framework.</summary>
internal interface ITestEmitter
{
    /// <summary>The C# source of <paramref name="testClass"/>.</summary>
    string Emit(TestClass testClass);
}
