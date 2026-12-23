using Proofmark.Generator.Model;

namespace Proofmark.Generator.Emit;

/// <summary>
/// The emitter seam: a test case with this name, these traits and this body. Every front end (doc-comment claims,
/// Gherkin scenarios) builds these, and only an <see cref="ITestEmitter"/> knows the test framework. A case with
/// <see cref="Rows"/> is a theory: one run per row, with the row's values bound to <see cref="Parameters"/>.
/// <code>
/// TestCase("Map_some_2", [], [statement], spot)                       ──▶ one [Fact]
/// TestCase("Pay", [], [given, when, then], spot)                      ──▶ one [Fact], each step's lines at that step
/// TestCase("Map", [], [statement], spot, [int x], [row(1), row(2)])   ──▶ one [Theory], two rows
/// </code>
/// </summary>
/// <param name="Name">The method name: a C# identifier, unique in its class.</param>
/// <param name="DisplayName">What a test runner shows: the claim line or the scenario title.</param>
/// <param name="Traits">Categories (Gherkin tags, the documented member).</param>
/// <param name="Body">The test's statements in order, each with the spot it comes from: one for a claim line, one per
/// step for a scenario. They may <c>await</c> when <see cref="IsAsync"/> is set.</param>
/// <param name="Spot">Where the test is written: the claim line, or the scenario's keyword.</param>
internal sealed record TestCase(string Name, string DisplayName, EquatableArray<TestTrait> Traits, EquatableArray<TestStatement> Body, SourceSpot Spot)
{
    /// <summary>The theory's parameters, in order. Empty for a single case.</summary>
    public EquatableArray<TestParameter> Parameters { get; init; } = EquatableArray<TestParameter>.Empty;

    /// <summary>The theory's rows. Empty for a single case.</summary>
    public EquatableArray<TestRow> Rows { get; init; } = EquatableArray<TestRow>.Empty;

    /// <summary>Whether <see cref="Body"/> awaits; only then is the test method <c>async</c>.</summary>
    public bool IsAsync { get; init; }

    /// <summary>
    /// The claim's key, which the test times itself under when <c>PROOFMARK_TIMINGS</c> names a file
    /// (<c>ClaimTiming.Start</c>); empty for a test that isn't one claim's.
    /// </summary>
    public string Timed { get; init; } = "";

    /// <summary>
    /// The C# warnings the body gives that the binder already reported at the claim (PM0528): disabled around the
    /// body, and only there, so the user sees each one once, in claim terms.
    /// </summary>
    public EquatableArray<string> Silenced { get; init; } = EquatableArray<string>.Empty;
}

/// <summary>
/// C# for one claim line or one step, and where that was written. The emitter maps each of its lines to
/// <paramref name="Spot"/> with <c>#line</c>, so a failure's top frame is the claim's or the step's own line.
/// </summary>
/// <param name="Code">C# statements, one or more lines.</param>
/// <param name="Spot">The claim line or step the statements come from.</param>
internal sealed record TestStatement(string Code, SourceSpot Spot);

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
internal sealed record TestClass(string Namespace, string Name, EquatableArray<TestCase> Cases)
{
    /// <summary>Namespaces the class's code names types from without qualifying them. Empty by default.</summary>
    public EquatableArray<string> Usings { get; init; } = EquatableArray<string>.Empty;

    /// <summary>Whether the file enables nullable annotations; doc claims carry none, so theirs is disabled.</summary>
    public bool NullableEnabled { get; init; } = true;
}

/// <summary>Writes test classes as source for one test framework.</summary>
internal interface ITestEmitter
{
    /// <summary>The C# source of <paramref name="testClass"/>.</summary>
    string Emit(TestClass testClass);
}
