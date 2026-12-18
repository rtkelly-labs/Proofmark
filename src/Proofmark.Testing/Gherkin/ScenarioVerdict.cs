using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace Proofmark.Testing.Gherkin;

/// <summary>
/// What tests generated from Gherkin scenarios call when a step fails. A failed setup names the <c>Given</c> that broke,
/// not the <c>Then</c>; a predicate that does not hold shows the values its subject had. Each throws
/// <see cref="ClaimFailedException"/> and is hidden from the stack trace, so the top frame is the step's own line.
/// <code>
/// Given createPet(NewPet(name: "Rex")) --> Created, it gave Conflict ──▶ PM0701 setup failed: Given createPet(NewPet(name: "Rex")) --> Created gave Conflict
/// Then response.total > 0, total was -5                              ──▶ PM0702 Then response.total > 0 does not hold: total is -5
/// </code>
/// </summary>
public static class ScenarioVerdict
{
    /// <summary>A <c>Given</c> prior call gave <paramref name="actual"/>, which is not what the step says.</summary>
    /// <param name="given">The <c>Given</c> step's text, after its keyword.</param>
    /// <param name="actual">What the call gave.</param>
    [StackTraceHidden]
    [DoesNotReturn]
    public static void SetupGave(string given, object? actual) =>
        throw new ClaimFailedException("PM0701", $"setup failed: Given {given} gave {Notation.Describe(actual)}");

    /// <summary>A <c>Given</c> prior call threw <paramref name="thrown"/>.</summary>
    /// <param name="given">The <c>Given</c> step's text, after its keyword.</param>
    /// <param name="thrown">What the call threw.</param>
    [StackTraceHidden]
    [DoesNotReturn]
    public static void SetupThrew(string given, Exception thrown)
    {
        ArgumentNullException.ThrowIfNull(thrown);
        throw new ClaimFailedException("PM0701", $"setup failed: Given {given} threw {thrown.GetType().Name}: {thrown.Message}", thrown);
    }

    /// <summary>
    /// A <c>Then</c> predicate does not hold. The message lists the values it reads, in order, at most
    /// <see cref="Notation.MaxItems"/> of them.
    /// <code>
    /// ("a &lt; b", ("a", 2), ("b", 1)) ──▶ PM0702 Then a &lt; b does not hold: a is 2, b is 1
    /// ("false")                        ──▶ PM0702 Then false does not hold
    /// </code>
    /// </summary>
    /// <param name="predicate">The <c>Then</c> step's text, after its keyword.</param>
    /// <param name="subject">Each value the predicate reads, by the name it reads it under.</param>
    [StackTraceHidden]
    [DoesNotReturn]
    public static void DoesNotHold(string predicate, params (string Name, object? Value)[] subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        var values = subject.Take(Notation.MaxItems).Select(s => $"{s.Name} is {Notation.Describe(s.Value)}").ToList();
        if (subject.Length > Notation.MaxItems)
        {
            values.Add($"and {subject.Length - Notation.MaxItems} more");
        }

        var said = values.Count == 0 ? string.Empty : ": " + string.Join(", ", values);
        throw new ClaimFailedException("PM0702", $"Then {predicate} does not hold{said}");
    }
}
