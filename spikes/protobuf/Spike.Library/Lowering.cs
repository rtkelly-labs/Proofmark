using System.Text;
using Google.Protobuf;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using CelValue = Proofmark.Values.Value;

namespace Spike;

/// <summary>
/// Stands in for the missing seam: Proofmark's parser refuses <c>Name{field: value}</c> (PM0113), so this pre-pass
/// builds each message literal through descriptors, binds it to a fresh variable, and leaves the rest of the
/// expression (select, <c>has()</c>, <c>==</c>) to the real parser and evaluator. Spike code: a text scan, not a parser.
/// </summary>
public sealed class Lowering(string container, Representation representation)
{
    private readonly Dictionary<string, CelValue> _bindings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IMessage> _messages = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, CelValue> Bindings => _bindings;

    /// <summary>The expression with every message literal replaced by a variable bound to the built message.</summary>
    public string Lower(string text)
    {
        var output = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c is '\'' or '"')
            {
                var end = SkipString(text, i);
                output.Append(text, i, end - i);
                i = end;
            }
            else if (c == '`')
            {
                var end = text.IndexOf('`', i + 1) + 1;
                output.Append(text, i, end - i);
                i = end;
            }
            else if ((char.IsLetter(c) || c == '_' || c == '.') && (i == 0 || !IsPart(text[i - 1])))
            {
                var end = i + 1;
                while (end < text.Length && (IsPart(text[end]) || text[end] == '.'))
                {
                    end++;
                }

                var name = text.Substring(i, end - i);
                var brace = end;
                while (brace < text.Length && text[brace] == ' ')
                {
                    brace++;
                }

                if (brace < text.Length && text[brace] == '{' && name is not ("in" or "true" or "false" or "null") && name.Trim('.').Length > 0)
                {
                    var close = Match(text, brace);
                    output.Append(Build(name.TrimStart('.'), text.Substring(brace + 1, close - brace - 1)));
                    i = close + 1;
                }
                else
                {
                    output.Append(name);
                    i = end;
                }
            }
            else
            {
                output.Append(c);
                i++;
            }
        }

        return output.ToString();
    }

    private string Build(string typeName, string body)
    {
        var type = Catalog.Find(typeName) ?? Catalog.Find(container + "." + typeName)
            ?? throw new InvalidOperationException($"unknown message type {typeName}");
        var message = Catalog.New(type);
        foreach (var part in Split(body).Where(p => p.Trim().Length > 0))
        {
            var colon = part.IndexOf(':');
            var fieldName = part.Substring(0, colon).Trim().Trim('`');
            var field = type.FindFieldByName(fieldName) ?? throw new InvalidOperationException($"{type.FullName} has no field {fieldName}");
            var lowered = Lower(part.Substring(colon + 1)).Trim();
            _messages.TryGetValue(lowered, out var literal);
            var value = literal is null ? Evaluate(lowered) : _bindings[lowered];
            Adapter.Set(message, field, value, literal);
        }

        var binding = $"lit{_bindings.Count}";
        _messages[binding] = message;
        _bindings[binding] = Adapter.ToValue(message, representation);
        return binding;
    }

    private CelValue Evaluate(string text)
    {
        var parsed = Parser.Parse(text);
        return parsed.Expression is null
            ? throw new InvalidOperationException("parse: " + parsed.Diagnostics[0])
            : Evaluator.Evaluate(parsed.Expression, _bindings, Evaluator.DefaultStepLimit, container);
    }

    private static bool IsPart(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static int SkipString(string text, int start)
    {
        var quote = text[start];
        var triple = start + 2 < text.Length && text[start + 1] == quote && text[start + 2] == quote;
        var i = start + (triple ? 3 : 1);
        while (i < text.Length)
        {
            if (text[i] == '\\')
            {
                i += 2;
            }
            else if (triple ? i + 2 < text.Length && text[i] == quote && text[i + 1] == quote && text[i + 2] == quote : text[i] == quote)
            {
                return i + (triple ? 3 : 1);
            }
            else
            {
                i++;
            }
        }

        return text.Length;
    }

    private static int Match(string text, int open)
    {
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '\'' or '"':
                    i = SkipString(text, i) - 1;
                    break;
                case '{' or '(' or '[':
                    depth++;
                    break;
                case '}' or ')' or ']':
                    if (--depth == 0)
                    {
                        return i;
                    }

                    break;
            }
        }

        throw new InvalidOperationException("unbalanced braces");
    }

    private static IEnumerable<string> Split(string body)
    {
        var depth = 0;
        var start = 0;
        for (var i = 0; i < body.Length; i++)
        {
            switch (body[i])
            {
                case '\'' or '"':
                    i = SkipString(body, i) - 1;
                    break;
                case '{' or '(' or '[':
                    depth++;
                    break;
                case '}' or ')' or ']':
                    depth--;
                    break;
                case ',' when depth == 0:
                    yield return body.Substring(start, i - start);
                    start = i + 1;
                    break;
            }
        }

        yield return body.Substring(start);
    }
}
