using Proofmark.Backends.Binding;
using Proofmark.Backends.Protocol;
using Proofmark.Claims;
using Proofmark.Expressions;

namespace Proofmark.Backends.Running;

/// <summary>
/// Runs claims against a backend, one at a time and in order. Every claim gives a result: one that can't run is refused
/// at its own line, and one that stops the backend fails alone, since the next claim starts a fresh one.
/// </summary>
/// <param name="connect">Starts a backend; called again after one stops.</param>
internal sealed class ClaimRunner(Func<BackendConnection> connect) : IDisposable
{
    private const string Hole = "_";
    private const string Runs = "runs";

    private static readonly Dictionary<string, HostValue> NoLocals = new(StringComparer.Ordinal);

    private BackendConnection? _backend;
    private ClaimRefusedException? _down;

    /// <summary>The result of each claim in <paramref name="source"/>, in line order; a line already refused has none here.</summary>
    public IEnumerable<ClaimResult> Run(ClaimsSource source, CancellationToken cancellationToken)
    {
        foreach (var block in source.Blocks)
        {
            var text = string.Join("\n", block.Lines.Select(static line => line.Text));
            var parsed = ClaimParser.ParseBlock(text, new Position(1, 1), cancellationToken);
            var definitions = new Dictionary<string, ClaimText>(StringComparer.Ordinal);
            foreach (var definition in parsed.Lines.OfType<ClaimDefinition>())
            {
                _ = definitions.TryAdd(definition.Name.Text, definition.Value);
            }

            foreach (var claim in parsed.Claims)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var line = block.Lines[claim.Location.Line - 1];
                if (!line.Refused)
                {
                    var (outcome, code, message) = Judge(claim, line.Text, source.Usings, block, definitions);
                    yield return new ClaimResult(source.Path, line.Number, line.Column, block.Header, line.Text, outcome, code, message);
                }
            }
        }
    }

    /// <summary>Where the backend's language keeps claims in its source; it throws when the backend can't start.</summary>
    public CommentStyle Comments() => Backend().Comments;

    /// <summary>Whether the backend has a member: one it refuses is there, and the claim says why it can't run.</summary>
    public bool Has(string name)
    {
        try
        {
            return Backend().Bind(name) is not null;
        }
        catch (ClaimRefusedException)
        {
            return true;
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _backend?.Dispose();

    private (ClaimOutcome Outcome, string? Code, string? Message) Judge(Claim claim, string text, IReadOnlyList<string> usings, ClaimsSourceBlock block, IReadOnlyDictionary<string, ClaimText> definitions)
    {
        try
        {
            var backend = Backend();
            var evaluation = new ClaimEvaluation(backend, new MemberNames(backend, usings, block.Header, block.Declared), definitions);
            var failure = Check(claim, text, evaluation, definitions);
            if (!evaluation.CalledMember)
            {
                return (ClaimOutcome.Refused, "PM1004", $"the claim never calls {block.Header}, the member it is under; move it under the member it calls");
            }

            return failure is { } failed ? (ClaimOutcome.Failed, failed.Code, failed.Message) : (ClaimOutcome.Passed, null, null);
        }
        catch (ClaimRefusedException stopped) when (stopped.Code == "PM1002")
        {
            return (ClaimOutcome.Failed, stopped.Code, $"{Excerpt.Of(text)} does not hold: {stopped.Message}");
        }
        catch (ClaimRefusedException refused)
        {
            return (ClaimOutcome.Refused, refused.Code, refused.Message);
        }
        finally
        {
            Finish();
        }
    }

    /// <summary>The running backend, started when there is none; one that can't start is tried once, not once a claim.</summary>
    private BackendConnection Backend()
    {
        if (_down is not null)
        {
            throw _down;
        }

        if (_backend is null)
        {
            BackendConnection? started = null;
            try
            {
                started = connect();
                started.Hello();
            }
            catch (ClaimRefusedException refused)
            {
                started?.Dispose();
                _down = refused;
                throw;
            }

            _backend = started;
        }

        return _backend;
    }

    /// <summary>Makes the backend ready for the next claim: its objects forgotten, or a stopped one let go.</summary>
    private void Finish()
    {
        if (_backend is not { } running)
        {
            return;
        }

        var over = running.Stopped;
        if (!over)
        {
            try
            {
                running.Reset();
            }
            catch (ClaimRefusedException)
            {
                // It stopped after its answer, or no longer answers in turn.
                over = true;
            }
        }

        if (over)
        {
            running.Dispose();
            _backend = null;
        }
    }

    /// <summary>Why the claim does not hold, or null when it does.</summary>
    private static (string Code, string Message)? Check(Claim claim, string text, ClaimEvaluation evaluation, IReadOnlyDictionary<string, ClaimText> definitions)
    {
        foreach (var given in claim.Given)
        {
            if (given is not GivenPriorCall prior)
            {
                throw new ClaimRefusedException("PM1008", $"'given {Excerpt.Of(given.Text.Text)}' sets up a stand-in or a fake, which a backend can't build; pass the value or a lambda instead");
            }

            if (Fails(evaluation, new ThenValue(prior.Expected), () => evaluation.Operation(Read(prior.Call), [], NoLocals)) is { } unset)
            {
                return ("PM0701", $"setup failed: given {Excerpt.Of(prior.Text.Text)}{unset}");
            }
        }

        var (operation, inputs, locals, step) = Step(claim.When, definitions);
        var arguments = inputs.Select(input => new Argument(input.Name?.Text, Given(evaluation, Read(input.Value)))).ToList();
        if (locals)
        {
            var hole = new Dictionary<string, HostValue>(StringComparer.Ordinal) { [Hole] = arguments[0].Value };
            arguments.Clear();
            return Verdict(claim, text, step, evaluation, () => evaluation.Operation(operation, [], hole));
        }

        return Verdict(claim, text, step, evaluation, () => evaluation.Operation(operation, arguments, NoLocals));
    }

    private static (string Code, string Message)? Verdict(Claim claim, string text, string? step, ClaimEvaluation evaluation, Func<HostValue> call)
    {
        var shown = $"{Excerpt.Of(text)}{(step is null ? "" : $" ({step})")}";
        if (Fails(evaluation, claim.Then[0], call) is { } failure)
        {
            return ("PM0501", $"{shown} does not hold{failure}");
        }

        foreach (var note in claim.Notes.OfType<NotCalledNote>())
        {
            var record = Recorded(evaluation, note.Callee.Text) ?? throw new ClaimRefusedException("PM0525", $"'{note.Callee.Text}' is passed to nothing, so '{note.Callee.Text} not called' says nothing; pass it to a member that takes a function");
            if (record.Calls.Count > 0)
            {
                return ("PM0502", $"{note.Callee.Text} was called {Calls(record)}; the claim says it was not called");
            }
        }

        return null;
    }

    /// <summary>The operation to run and its inputs, a named step applied; whether the one input goes at a <c>_</c>.</summary>
    private static (Expr Operation, IReadOnlyList<ClaimInput> Inputs, bool AtHole, string? Step) Step(ClaimWhen when, IReadOnlyDictionary<string, ClaimText> definitions)
    {
        var operation = Read(when.Operation);
        if (operation is not IdentifierExpr { Name: var name } || !definitions.TryGetValue(name, out var defined) || defined.Expression is not CallExpr call)
        {
            return (operation, when.Inputs, false, null);
        }

        var holes = Holes(call);
        if (holes > 1)
        {
            throw new ClaimRefusedException("PM0522", $"'{name}' is a step with {holes} '_', but a step takes one input; make another step for the other");
        }

        if (when.Inputs.Count == 0 || (holes == 1 && when.Inputs.Count > 1))
        {
            throw new ClaimRefusedException("PM0522", $"'{name}' is a step, which takes {(holes == 1 ? "one input, at its '_'" : "its input from the claim")}; give it one, such as x -- {name}");
        }

        return (call, when.Inputs, holes == 1, $"{name} is {defined.Text}");
    }

    /// <summary>How the call's outcome differs from the one claimed, as the end of a message; null when it is the one claimed.</summary>
    private static string? Fails(ClaimEvaluation evaluation, IClaimOutcome outcome, Func<HostValue> call)
    {
        HostValue gave;
        try
        {
            gave = call();
        }
        catch (MemberThrewException threw)
        {
            return outcome is ThenThrows { Exception.Text: var expected } && threw.Is(expected) ? null : $": it threw {threw.Show()}";
        }

        switch (outcome)
        {
            case ThenThrows:
                return $": it threw nothing, and gave {Excerpt.Of(gave.Show())}";
            case ThenRuns runs:
                return Ran(evaluation, runs);
            default:
                var value = Read(((ThenValue)outcome).Text);
                if (value is IdentifierExpr { Name: Runs })
                {
                    return null;
                }

                if (value is IdentifierExpr { Name: Hole })
                {
                    throw new ClaimRefusedException("PM0522", "'--> _' says nothing about what the call gives; write --> runs to claim only that it completes");
                }

                return (Holes(value) == 0 ? evaluation.Same(gave, Expected(evaluation, value)) : Matches(evaluation, gave, value)) ? null : $": it gave {Excerpt.Of(gave.Show())}";
        }
    }

    /// <summary>The value an input writes, where a name nothing defines stands in for a function.</summary>
    private static HostValue Given(ClaimEvaluation evaluation, Expr value) => Written("input", value, () => evaluation.Argument(value, NoLocals));

    /// <summary>The value an outcome writes.</summary>
    private static HostValue Expected(ClaimEvaluation evaluation, Expr value) => Written("outcome", value, () => evaluation.Value(value));

    /// <summary>A value the claim writes beside its call. What it calls is not what the claim is about, so one that throws refuses the claim.</summary>
    private static HostValue Written(string part, Expr value, Func<HostValue> evaluate)
    {
        try
        {
            return evaluate();
        }
        catch (MemberThrewException threw)
        {
            throw new ClaimRefusedException("PM1005", $"the {part} '{Excerpt.Of(value.ToString())}' has no value: it threw {threw.Show()}");
        }
    }

    /// <summary>Whether a value has the shape of an outcome with holes: a list's items, a map's keys, a constructor's arguments.</summary>
    private static bool Matches(ClaimEvaluation evaluation, HostValue gave, Expr pattern)
    {
        switch (pattern)
        {
            case IdentifierExpr { Name: Hole }:
                return true;
            case var whole when Holes(whole) == 0:
                return evaluation.Same(gave, Expected(evaluation, whole));
            case ListExpr { OptionalIndices.Count: 0 } list:
                return ArgumentFit.Items(gave) is { } items && items.Count == list.Elements.Count
                    && items.Zip(list.Elements).All(pair => Matches(evaluation, pair.First, pair.Second));
            case MapExpr map when map.Entries.All(static entry => !entry.IsOptional && Holes(entry.Key) == 0):
                return ArgumentFit.Entries(gave) is { } entries && entries.Count == map.Entries.Count
                    && map.Entries.All(want => Expected(evaluation, want.Key) is var key && entries.Any(entry => evaluation.Same(entry.Key, key) && Matches(evaluation, entry.Value, want.Value)));
            case CallExpr call when !CelNames.Defines(call) && call.Names.Count == 0:
                var shape = evaluation.Shape(call) ?? throw new ClaimRefusedException("PM1004", $"'{Excerpt.Of(call.ToString())}' is a pattern of no constructor the backend has with {call.Arguments.Count} parameters");
                return gave is ObjectValue o && o.Type == shape.Type
                    && call.Arguments.Zip(shape.Fields).All(pair => pair.First is IdentifierExpr { Name: Hole }
                        || (ArgumentFit.Entries(o.View ?? CelValue.Null) ?? []).Any(field => field.Key.Show() == new CelValue(Proofmark.Values.Value.Of(pair.Second)).Show() && Matches(evaluation, field.Value, pair.First)));
            default:
                throw new ClaimRefusedException("PM0522", "'_' matches any value only in an outcome, as a list's item, a map's value or a constructor's argument, such as Point(_, 2)");
        }
    }

    /// <summary>Whether a stand-in was called as <c>--> f(1) runs</c> says.</summary>
    private static string? Ran(ClaimEvaluation evaluation, ThenRuns runs)
    {
        if (Read(runs.Call) is not CallExpr { Target: null } call || Recorded(evaluation, call.Function) is not { } record)
        {
            throw new ClaimRefusedException("PM0525", $"'{Excerpt.Of(runs.Text.Text)}' names no function the claim passes; pass it to a member that takes one");
        }

        var expected = call.Arguments.ToList();
        return record.Calls.Any(given => given.Count == expected.Count && given.Zip(expected).All(pair => Matches(evaluation, pair.First, pair.Second)))
            ? null
            : $": {call.Function} was {(record.Calls.Count == 0 ? "not called" : $"called {Calls(record)}")}";
    }

    /// <summary>The function a claim calls <paramref name="name"/>: a stand-in or a definition by its name, else by the parameter it was passed at.</summary>
    private static CallRecord? Recorded(ClaimEvaluation evaluation, string name) =>
        evaluation.Functions.Values.FirstOrDefault(record => record.Name == name && record.Parameter is not null)
        ?? evaluation.Functions.Values.FirstOrDefault(record => record.Parameter == name);

    private static string Calls(CallRecord record)
    {
        var given = string.Join(" and ", record.Calls.Take(3).Select(static call => $"({string.Join(", ", call.Select(static argument => Excerpt.Of(argument.Show())))})"));
        return $"{(record.Calls.Count switch { 1 => "once", 2 => "twice", var count => $"{count} times" })}, with {given}{(record.Calls.Count > 3 ? " first" : "")}";
    }

    /// <summary>The expression a text reads as; the engine runs no line whose text did not read.</summary>
    private static Expr Read(ClaimText text) =>
        text.Expression ?? throw new ClaimRefusedException("PM1008", $"'{Excerpt.Of(text.Text)}' is no expression");

    private static int Holes(Expr expression) => CelNames.Read(expression).Count(static name => name == Hole);
}
