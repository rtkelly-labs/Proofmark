namespace Proofmark.Expressions;

// The grammar inventory counts these extensions. Strict mode must reject each one.
internal enum SpecForm
{
    NamedArgument,

    Lambda,

    ZeroArgumentLambda,

    DefinitionLambda,
}
