using Proofmark.Expressions;
using Proofmark.Hosting;
using Proofmark.Testing;
using Proofmark.Testing.Fakes;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Regression.Tests.Surface;

/// <summary>
/// The pieces a host or a generated test holds on to: fragments and their maps compared by value, a diagnostic's parts,
/// the bounds Notation describes values within, and the exception a failed claim throws. The public API gate found these
/// unbound; each is named here where a host would use it.
/// </summary>
public sealed class HostingSurface
{
    [Fact]
    public void A_fragment_rebuilt_from_its_parts_equals_it_and_locates_through_its_map()
    {
        var fragment = new FragmentWriter("pets.yaml", new Position(4, 7)).Write("f() ──▶ 1", new Position(4, 7)).ToFragment(FragmentKind.Claims, "adopt");
        var copy = new HostedFragment(fragment.Kind, fragment.Subject, fragment.Text, fragment.Map);

        Assert.Equal(fragment, copy);
        Assert.Equal(fragment.Map.GetHashCode(), copy.Map.GetHashCode());
        Assert.Equal(new SourceLocation("pets.yaml", 4, 9), fragment.Map.Locate(1, 3));
        Assert.Equal(fragment.Locate(1, 3), fragment.Map.Locate(1, 3));
    }

    [Fact]
    public void A_diagnostic_keeps_its_code_message_and_location()
    {
        var diagnostic = new HostDiagnostic("YH01", "a tab indents this line", new SourceLocation("pets.yaml", 2, 1));

        Assert.Equal(("YH01", "a tab indents this line", 2), (diagnostic.Code, diagnostic.Message, diagnostic.Location.Line));
    }

    [Fact]
    public void Notation_shows_at_most_MaxText_characters_and_MaxItems_items()
    {
        var text = new string('a', Notation.MaxText + 5);
        var items = Enumerable.Range(1, Notation.MaxItems + 2).ToList();

        Assert.Equal($"\"{new string('a', Notation.MaxText)}\"… ({Notation.MaxText + 5} characters)", Notation.Describe(text));
        Assert.Equal("[1, 2, 3, 4, 5, 6, 7, 8, 9, 10, and 2 more]", Notation.Describe(items));
    }

    [Fact]
    public void A_failed_claim_carries_its_code_and_cause_and_leads_its_message_with_the_code()
    {
        var cause = new InvalidOperationException("boom");
        var failed = new ClaimFailedException("PM0501", "expected 2, got 3", cause);

        Assert.Equal(("PM0501", "PM0501 expected 2, got 3", cause), (failed.Code, failed.Message, failed.InnerException));
    }

    [Fact]
    public void A_fake_condition_keeps_its_member_and_text()
    {
        var condition = new FakeCondition("Pay", "amount > 0");

        Assert.Equal(("Pay", "amount > 0"), (condition.Member, condition.Text));
    }

    [Fact]
    public void A_value_held_as_Value_reports_its_kind()
    {
        Value[] values = [Value.Null, Value.True, Value.Of(1L), Value.Of(1UL), Value.Of(1.0), Value.Of("a"), Value.OfBytes([1]), Value.List(), Value.Map([]), Value.Error("e", "m")];

        Assert.Equal(
            [ValueKind.Null, ValueKind.Bool, ValueKind.Int, ValueKind.Uint, ValueKind.Double, ValueKind.String, ValueKind.Bytes, ValueKind.List, ValueKind.Map, ValueKind.Error],
            values.Select(static v => v.Kind));
    }
}
