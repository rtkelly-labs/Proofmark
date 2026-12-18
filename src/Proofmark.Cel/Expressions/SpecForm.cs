namespace Proofmark.Expressions;

/// <summary>
/// The syntax the Proofmark spec surface reads on top of CEL, each lowering to the shared tree. The set is closed:
/// strict CEL refuses every one of them, and adding one means adding it here, where the grammar inventory counts it.
/// </summary>
/// <example>
/// <code>
/// NamedArgument      NewPet(name: "Rex")   ──▶ CallExpr with Names ["name"]
/// Lambda             xs.Map(x => x + 1)    ──▶ LambdaExpr(["x"], x + 1)
/// ZeroArgumentLambda Defer(() => Ok)       ──▶ LambdaExpr([], Ok)
/// DefinitionLambda   (f = x => x + 1)      ──▶ the definition's value is LambdaExpr(["x"], x + 1)
/// </code>
/// </example>
internal enum SpecForm
{
    /// <summary>A named call argument: <c>NewPet(name: "Rex")</c>.</summary>
    NamedArgument,

    /// <summary>A lambda with parameters as a call argument: <c>Map(x =&gt; x + 1)</c>.</summary>
    Lambda,

    /// <summary>A lambda with no parameters as a call argument: <c>Defer(() =&gt; Ok)</c>.</summary>
    ZeroArgumentLambda,

    /// <summary>A lambda as the whole value of a named definition: the <c>x =&gt; x + 1</c> of <c>(f = x =&gt; x + 1)</c>.</summary>
    DefinitionLambda,
}
