using System.Runtime.CompilerServices;
using Proofmark.Expressions;
using Proofmark.Values;

namespace Proofmark.Generator.Binding;

/// <summary>
/// The CEL types of a claim's pure CEL nodes, from the shared rules (<see cref="TypeRules"/>, <see cref="OperatorRules"/>,
/// <see cref="MacroRules"/>), so the claim lowers with CEL's meaning where CEL alone decides it. A node is pure when it
/// is a literal, a list or map of pure nodes, an operator on pure nodes, a macro over a pure range, or a macro's own
/// variable; anything .NET gives a type (a registered or documented call, a member, a lambda and its parameters) is not
/// typed here, and C# decides it. A pure piece CEL refuses keeps the Checker's own PM02xx.
/// <code>
/// 2147483647 + 1                    ──▶ int, lowered as Cel.Add(2147483647L, 1L)
/// 3 + 4                             ──▶ int, lowered as 7, so Kind(3 + 4) calls the overload Kind(7) does
/// ["a"].exists(x, x &lt; "b")       ──▶ x is a string, so x &lt; "b" orders ordinally
/// Some(2).Map(x =&gt; x + 1)         ──▶ untyped: Map and x are .NET's
/// 1 + 1.5                           ──▶ refused with the Checker's PM02xx
/// </code>
/// </summary>
internal sealed class ClaimTypes
{
    private readonly Dictionary<Expr, ExprType> _types = new(ByReference.Instance);
    private readonly Dictionary<Expr, Diagnostic> _refusals = new(ByReference.Instance);
    private readonly HashSet<Expr> _wide = new(ByReference.Instance);
    private readonly Dictionary<Expr, long?> _worked = new(ByReference.Instance);
    private readonly List<Dictionary<string, ExprType?>> _scopes = [];

    /// <summary>The node's CEL type, or null when CEL alone doesn't decide it (or refuses it).</summary>
    public ExprType? Of(Expr node) => _types.TryGetValue(node, out var type) && type.Kind is not (TypeKind.Error or TypeKind.Dyn) ? type : null;

    /// <summary>
    /// Whether the node is an int leaf (a literal, a <c>size</c>) of a piece that does CEL arithmetic: written as a
    /// 64-bit value, so it meets the arithmetic's results as one type, as CEL's ints are one type.
    /// </summary>
    public bool IsWide(Expr node) => _wide.Contains(node);

    /// <summary>
    /// What int arithmetic on literals alone gives, when a C# <c>int</c> holds it: <c>3 + 4</c> is then written as <c>7</c>
    /// is. Written 64-bit, C# would bind it to the <c>long</c> overload of a member and <c>7</c> to the <c>int</c> one.
    /// </summary>
    public int? Sum(Expr node) => node is CallExpr && Worked(node) is >= int.MinValue and <= int.MaxValue and var number ? (int)number : null;

    /// <summary>What a literal, or arithmetic on them, gives; null for any other node, and where CEL's 64 bits overflow.</summary>
    private long? Worked(Expr node)
    {
        if (node is ConstantExpr { Value: IntValue literal })
        {
            return literal.Number;
        }

        if (node is not CallExpr { Target: null } call || !Arithmetics.Contains(call.Function))
        {
            return null;
        }

        if (!_worked.TryGetValue(node, out var worked))
        {
            var operands = call.Arguments.Select(Worked).ToList();
            _worked[node] = worked = operands.Contains(null) ? null : Work(call.Function, operands[0]!.Value, operands[operands.Count - 1]!.Value);
        }

        return worked;
    }

    private static long? Work(string function, long left, long right)
    {
        // A decimal holds the sum of any two longs; a product past it is past a long too.
        try
        {
            var exact = function switch
            {
                Operators.Add => (decimal)left + right,
                Operators.Subtract => (decimal)left - right,
                Operators.Multiply => (decimal)left * right,
                Operators.Divide => decimal.Truncate((decimal)left / right),
                Operators.Remainder => (decimal)left % right,
                _ => -(decimal)right,
            };
            return exact is >= long.MinValue and <= long.MaxValue ? (long)exact : null;
        }
        catch (ArithmeticException)
        {
            return null;
        }
    }

    /// <summary>Why CEL refuses the pure piece rooted at <paramref name="node"/>, as the Checker says it, if it does.</summary>
    public Diagnostic? Refusal(Expr node) => _refusals.TryGetValue(node, out var refusal) ? refusal : null;

    /// <summary>Types the pieces of <paramref name="expression"/>, a piece of the claim.</summary>
    public void Infer(Expr expression) => Piece(expression);

    /// <summary>Walks a node whose parent isn't pure: a pure node here is a whole piece, checked as one.</summary>
    private void Piece(Expr node) => Refuse(node, Walk(node));

    /// <summary>The node's type, null when it isn't pure, and whether a rule refused something in it.</summary>
    private (ExprType? Type, bool Refused) Walk(Expr node)
    {
        var (type, refused) = node switch
        {
            ConstantExpr constant => (TypeRules.Literal(constant.Value), false),
            IdentifierExpr identifier => (Bound(identifier.Name), false),
            ListExpr list when !Enumerable.Range(0, list.Elements.Count).Any(list.IsOptional) => All(list.Elements, types => types.Count == 0 ? ExprType.ListOf(ExprType.Dyn) : TypeRules.List(types)),
            MapExpr map when !map.Entries.Any(entry => entry.IsOptional) => Map(map),
            ComprehensionExpr { Variable2.Length: 0 } loop => Macro(loop.Macro),
            CallExpr { Target: null } call when Typed.Contains(call.Function) || (call.Function == "size" && call.Arguments.Count == 1)
                => All(call.Arguments, types => Operator(call.Function, types)),
            CallExpr { Target: { } receiver } call when Methods.Contains(call.Function) => Method(receiver, call),
            LambdaExpr lambda => Lambda(lambda),
            _ => Impure(node),
        };
        if (type is not null)
        {
            _types[node] = type;
        }

        return (type, refused);
    }

    private static readonly HashSet<string> Typed = new(StringComparer.Ordinal)
    {
        Operators.Add, Operators.Subtract, Operators.Multiply, Operators.Divide, Operators.Remainder, Operators.Negate,
        Operators.Less, Operators.LessOrEqual, Operators.Greater, Operators.GreaterOrEqual,
        Operators.Equal, Operators.NotEqual, Operators.And, Operators.Or, Operators.Not, Operators.Conditional,
        Operators.In, Operators.Index,
    };

    // CEL's own functions on a receiver: on a pure receiver, CEL's rules type them; on any other, they are .NET's.
    private static readonly HashSet<string> Methods = new(StringComparer.Ordinal) { "contains", "startsWith", "endsWith", "size" };

    /// <summary>A CEL function on a receiver, <c>"ab".endsWith("b")</c>: pure when the receiver is.</summary>
    private (ExprType? Type, bool Refused) Method(Expr receiver, CallExpr call)
    {
        List<Expr> parts = [receiver, .. call.Arguments];
        return All(parts, types => OperatorRules.Resolve(call.Function, types[0], types.Skip(1).ToList()));
    }

    /// <summary>A node made of <paramref name="parts"/>: typed by <paramref name="rule"/> when every part is pure.</summary>
    private (ExprType? Type, bool Refused) All(IReadOnlyList<Expr> parts, Func<List<ExprType>, ExprType?> rule)
    {
        var walked = parts.Select(Walk).ToList();
        if (walked.Any(part => part.Type is null))
        {
            // Not pure: each pure part is a piece of its own.
            for (var i = 0; i < parts.Count; i++)
            {
                Refuse(parts[i], walked[i]);
            }

            return (null, false);
        }

        var types = walked.Select(part => part.Type!).ToList();
        var refused = walked.Any(part => part.Refused);
        return types.Any(type => type.Kind is TypeKind.Error) || rule(types) is not { } type
            ? (ExprType.Error, true)
            : (type, refused);
    }

    private static ExprType? Operator(string function, List<ExprType> types) => function switch
    {
        Operators.Equal or Operators.NotEqual => TypeRules.Equality(types[0], types[1]),
        Operators.And or Operators.Or => types.All(TypeRules.IsCondition) ? ExprType.Bool : null,
        Operators.Not => TypeRules.IsCondition(types[0]) ? ExprType.Bool : null,
        Operators.Conditional => TypeRules.IsCondition(types[0]) ? TypeRules.Branches(types[1], types[2]) : null,
        _ => OperatorRules.Resolve(function, null, types),
    };

    private (ExprType? Type, bool Refused) Map(MapExpr map)
    {
        var parts = map.Entries.SelectMany(entry => new[] { entry.Key, entry.Value }).ToList();
        return All(parts, types =>
        {
            var keys = types.Where((_, i) => i % 2 == 0).ToList();
            var values = types.Where((_, i) => i % 2 == 1).ToList();
            return keys.Count == 0 ? ExprType.MapOf(ExprType.Dyn, ExprType.Dyn) : keys.All(TypeRules.IsKey) ? TypeRules.Map(keys, values) : null;
        });
    }

    /// <summary>A macro: its variable takes the range's item type, so the parts that use it are pure too.</summary>
    private (ExprType? Type, bool Refused) Macro(CallExpr macro)
    {
        var range = Walk(macro.Target!);
        var item = range.Type is { } ranged ? MacroRules.Item(ranged) : null;
        var variable = ((IdentifierExpr)macro.Arguments[0]).Name;
        _scopes.Add(new Dictionary<string, ExprType?>(StringComparer.Ordinal) { [variable] = item });
        var parts = macro.Arguments.Skip(1).Select(Walk).ToList();
        _scopes.RemoveAt(_scopes.Count - 1);
        if (item is null || parts.Any(part => part.Type is null))
        {
            Refuse(macro.Target!, range);
            for (var i = 0; i < parts.Count; i++)
            {
                Refuse(macro.Arguments[i + 1], parts[i]);
            }

            return (null, false);
        }

        // A condition (all, exists, exists_one, filter, and map's filter) must be a bool, as the Checker requires.
        var conditions = macro.Function == "map" ? parts.Take(parts.Count - 1) : parts;
        var refused = range.Refused || parts.Any(part => part.Refused) || !conditions.All(part => TypeRules.IsCondition(part.Type!));
        var transform = macro.Function == "map" ? parts[parts.Count - 1].Type : null;
        return refused ? (ExprType.Error, true) : (MacroRules.Result(macro.Function, item, transform)!, false);
    }

    /// <summary>A lambda is .NET's; its parameters hide any macro variable of the same name.</summary>
    private (ExprType? Type, bool Refused) Lambda(LambdaExpr lambda)
    {
        var scope = new Dictionary<string, ExprType?>(StringComparer.Ordinal);
        foreach (var parameter in lambda.Parameters)
        {
            scope[parameter] = null;
        }

        _scopes.Add(scope);
        Piece(lambda.Body);
        _scopes.RemoveAt(_scopes.Count - 1);
        return (null, false);
    }

    /// <summary>A node .NET types (a call, a member): each pure node under it is a piece of its own.</summary>
    private (ExprType? Type, bool Refused) Impure(Expr node)
    {
        foreach (var child in Children(node))
        {
            Piece(child);
        }

        return (null, false);
    }

    private static IEnumerable<Expr> Children(Expr node) => node switch
    {
        SelectExpr select => [select.Operand],
        CallExpr call => call.Target is { } receiver ? [receiver, .. call.Arguments] : call.Arguments,
        ListExpr list => list.Elements,
        MapExpr map => map.Entries.SelectMany(entry => new[] { entry.Key, entry.Value }),
        _ => [],
    };

    /// <summary>A part that was walked as part of an impure parent is a piece: record its refusal, if any.</summary>
    private void Refuse(Expr part, (ExprType? Type, bool Refused) walked)
    {
        if (walked.Type is not null && Arithmetic(part))
        {
            Widen(part);
        }

        if (walked.Type is not null && walked.Refused)
        {
            // The Checker's own first diagnostic. Were it ever to accept what the shared rules refuse, nothing is
            // refused, and C# decides the piece.
            foreach (var diagnostic in Checker.Check(part, new Source(new string(' ', part.Span.End)), Shape.Empty).Diagnostics.Take(1))
            {
                _refusals[part] = diagnostic;
            }
        }
    }

    /// <summary>Whether a pure node, or one under it, is int or uint arithmetic that is not a number already.</summary>
    private bool Arithmetic(Expr node) => Sum(node) is null
        && ((node is CallExpr call && Arithmetics.Contains(call.Function) && Of(node)?.Kind is TypeKind.Int or TypeKind.Uint) || Pure(node).Any(Arithmetic));

    private static readonly HashSet<string> Arithmetics = new(StringComparer.Ordinal)
    {
        Operators.Add, Operators.Subtract, Operators.Multiply, Operators.Divide, Operators.Remainder, Operators.Negate,
    };

    /// <summary>Marks the int leaves of a pure piece as 64-bit.</summary>
    private void Widen(Expr node)
    {
        if (Of(node)?.Kind is TypeKind.Int && (node is ConstantExpr or CallExpr { Function: "size" } || Sum(node) is not null))
        {
            _ = _wide.Add(node);
        }

        foreach (var child in Pure(node))
        {
            Widen(child);
        }
    }

    /// <summary>The pure children of a pure node: what the piece is made of.</summary>
    private IEnumerable<Expr> Pure(Expr node) => (node is ComprehensionExpr loop ? [loop.Macro.Target!, .. loop.Macro.Arguments.Skip(1)] : Children(node))
        .Where(child => _types.ContainsKey(child));

    /// <summary>A macro variable's item type; null for a lambda parameter, a .NET name, or an untyped item.</summary>
    private ExprType? Bound(string name)
    {
        for (var i = _scopes.Count - 1; i >= 0; i--)
        {
            if (_scopes[i].TryGetValue(name, out var type))
            {
                return type is { Kind: not TypeKind.Dyn } ? type : null;
            }
        }

        return null;
    }

    /// <summary>Nodes by identity: two equal literals in a claim are two nodes.</summary>
    internal sealed class ByReference : IEqualityComparer<Expr>
    {
        public static readonly ByReference Instance = new();

        public bool Equals(Expr? x, Expr? y) => ReferenceEquals(x, y);

        public int GetHashCode(Expr obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
