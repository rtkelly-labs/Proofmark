using Proofmark.Expressions;
using static Proofmark.Expressions.TokenKind;

namespace Proofmark.Oracle;

internal sealed record RuleDef(string Rule, object[] Rhs);

internal static class CelGrammar
{
    public const TokenKind Label = (TokenKind)100;

    public static RuleDef[] Build(bool spec, bool definition)
    {
        List<RuleDef> rules = [];
        void Add(string rule, params object[] rhs) => rules.Add(new RuleDef(rule, rhs));
        Add("Whole", "Expr"); Add("Expr", "Or"); Add("Expr", "Or", Question, "Or", Colon, "Expr");
        Add("Or", "And"); Add("Or", "Or", OrOr, "And"); Add("And", "Rel"); Add("And", "And", AndAnd, "Rel");
        Add("Rel", "Add");
        Add("Rel", "Rel", EqualEqual, "Add"); Add("Rel", "Rel", BangEqual, "Add"); Add("Rel", "Rel", Less, "Add");
        Add("Rel", "Rel", LessEqual, "Add"); Add("Rel", "Rel", Greater, "Add"); Add("Rel", "Rel", GreaterEqual, "Add");
        Add("Rel", "Rel", In, "Add"); Add("Add", "Mul"); Add("Add", "Add", Plus, "Mul"); Add("Add", "Add", Minus, "Mul");
        Add("Mul", "Unary"); Add("Mul", "Mul", Star, "Unary"); Add("Mul", "Mul", Slash, "Unary"); Add("Mul", "Mul", Percent, "Unary");
        Add("Unary", "Postfix"); Add("Unary", Bang, "Unary"); Add("Unary", Minus, "Unary");
        Add("Postfix", "Primary"); Add("Postfix", "Postfix", Dot, "Field"); Add("Postfix", "Postfix", Dot, Question, "Field");
        Add("Postfix", "Postfix", Dot, Identifier, OpenParen, "Args", CloseParen);
        Add("Postfix", "Postfix", OpenBracket, "Expr", CloseBracket);
        Add("Postfix", "Postfix", OpenBracket, Question, "Expr", CloseBracket);
        Add("Field", Identifier); Add("Field", QuotedName);
        Add("Primary", IntLiteral); Add("Primary", UintLiteral); Add("Primary", DoubleLiteral); Add("Primary", StringLiteral);
        Add("Primary", BytesLiteral); Add("Primary", True); Add("Primary", False); Add("Primary", Null); Add("Primary", Identifier);
        Add("Primary", Identifier, OpenParen, "Args", CloseParen); Add("Primary", Dot, Identifier);
        Add("Primary", Dot, Identifier, OpenParen, "Args", CloseParen); Add("Primary", OpenParen, "Expr", CloseParen);
        Add("Primary", OpenBracket, CloseBracket); Add("Primary", OpenBracket, "ListItems", CloseBracket);
        Add("Primary", OpenBracket, "ListItems", Comma, CloseBracket); Add("Primary", OpenBrace, CloseBrace);
        Add("Primary", OpenBrace, "MapEntries", CloseBrace); Add("Primary", OpenBrace, "MapEntries", Comma, CloseBrace);
        Add("ListItems", "ListItem"); Add("ListItems", "ListItems", Comma, "ListItem");
        Add("ListItem", "Expr"); Add("ListItem", Question, "Expr");
        Add("MapEntries", "MapEntry"); Add("MapEntries", "MapEntries", Comma, "MapEntry");
        Add("MapEntry", "Expr", Colon, "Expr"); Add("MapEntry", Question, "Expr", Colon, "Expr");
        Add("Args"); Add("Args", "ArgList"); Add("Args", "ArgList", Comma);
        Add("ArgList", spec ? "Argument" : "Expr"); Add("ArgList", "ArgList", Comma, spec ? "Argument" : "Expr");
        if (spec)
        {
            Add("Argument", "Value"); Add("Argument", Label, Colon, "Value"); Add("Value", "Expr"); Add("Value", Arrow, "Expr");
            if (definition)
            {
                Add("Whole", Arrow, "Expr");
            }
        }
        return [.. rules];
    }
}
