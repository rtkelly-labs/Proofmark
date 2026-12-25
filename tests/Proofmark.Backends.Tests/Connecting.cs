using System.Text.Json;
using Proofmark.Backends.Binding;
using Proofmark.Backends.Protocol;
using Proofmark.Backends.Running;
using Proofmark.Claims;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Backends.Tests;

/// <summary>The protocol from the engine's side (docs/18-backends.md): what a backend may answer, and what is said when it doesn't.</summary>
public sealed class Connecting
{
    private static readonly CelValue One = new(Value.Of(1L));

    [Fact]
    public void Hello_agrees_the_protocol_and_learns_the_language()
    {
        var script = new Script(static _ => [Script.Hello]);
        using var backend = new BackendConnection(script);

        backend.Hello();

        Assert.Equal("Script", backend.Language);
        Assert.Equal(["""{"op":"hello","protocol":1}"""], script.Sent);
    }

    [Fact]
    public void Hello_may_say_where_the_language_keeps_claims_in_its_comments()
    {
        using var backend = new BackendConnection(new Script(static _ => ["\u001e" + """{"hello":{"protocol":1,"comments":{"files":[".go",null],"blocks":[{"indent":"\t"},{"open":"@code","close":"@end"},{"close":"x"}],"above":true,"members":["A.b"]}}}"""]));

        backend.Hello();

        Assert.Equal([".go", ""], backend.Comments.Files);
        Assert.Equal([CommentStyle.Fence, new(null, null, "\t"), new("@code", "@end", null)], backend.Comments.Blocks);
        Assert.True(backend.Comments.Above);
        Assert.Equal(["A.b"], backend.Comments.Members!);
    }

    [Theory]
    [InlineData("""{"hello":{"protocol":1}}""")]
    [InlineData("""{"hello":{"protocol":1,"comments":{}}}""")]
    [InlineData("""{"hello":{"protocol":1,"comments":{"above":false}}}""")]
    public void A_language_that_says_nothing_about_comments_has_a_fence_and_no_source_files(string hello)
    {
        using var backend = new BackendConnection(new Script(_ => ["\u001e" + hello]));

        backend.Hello();

        Assert.Empty(backend.Comments.Files);
        Assert.Equal([CommentStyle.Fence], backend.Comments.Blocks);
        Assert.False(backend.Comments.Above);
        Assert.Null(backend.Comments.Members);
    }

    [Fact]
    public void Comments_of_another_shape_are_the_backend_s_fault()
    {
        using var backend = new BackendConnection(new Script(static _ => ["\u001e" + """{"hello":{"protocol":1,"comments":{"files":".go"}}}"""]));

        var refused = Assert.Throws<ClaimRefusedException>(backend.Hello);

        Assert.Equal("PM1001", refused.Code);
        Assert.StartsWith("the backend did not start: the backend broke the protocol: 'comments' has 'files', 'blocks', 'above' and 'members'", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\u001e{\"hello\":{\"protocol\":2}}", "the backend speaks protocol 2, not 1")]
    [InlineData("\u001e{\"hello\":{\"protocol\":\"1\"}}", "the backend speaks protocol 0, not 1")]
    [InlineData("\u001e{\"hello\":{\"protocol\":1.5}}", "the backend speaks protocol 0, not 1")]
    [InlineData("\u001e{\"hello\":{}}", "the backend speaks protocol 0, not 1")]
    [InlineData("\u001e{\"hello\":1}", "the backend speaks protocol 0, not 1")]
    [InlineData("\u001e{\"value\":1}", "the backend did not start: the backend broke the protocol: an answer has 'hello'")]
    [InlineData("no module named shop", "the backend did not start: the backend stopped: it exited with code 9")]
    public void A_backend_that_does_not_say_hello_is_refused(string line, string message)
    {
        using var backend = new BackendConnection(new Script(_ => [line]));

        var refused = Assert.Throws<ClaimRefusedException>(backend.Hello);

        Assert.Equal("PM1001", refused.Code);
        Assert.StartsWith(message, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_language_left_unsaid_is_empty()
    {
        using var backend = new BackendConnection(new Script(static _ => ["\u001e{\"hello\":{\"protocol\":1}}"]));

        backend.Hello();

        Assert.Equal("", backend.Language);
    }

    [Fact]
    public void What_the_code_under_test_prints_is_told_apart_from_a_message()
    {
        var script = new Script(static _ => ["a line", "", "the start of one\u001e{\"value\":{\"int\":\"1\"}}"]);
        using var backend = new BackendConnection(script);

        Assert.Equal(One, backend.Call("F", 0, []));
        Assert.Equal(["a line", "the start of one"], script.Printed);
    }

    [Theory]
    [InlineData("\u001enot json", "the backend sent not json, which is no message")]
    [InlineData("\u001e[1]", "the backend sent [1], which is no message")]
    [InlineData("\u001e{}", "the backend broke the protocol: an answer has 'value', but it sent {}")]
    [InlineData("\u001e{\"value\":5}", "the backend sent a value it did not encode: 5 encodes no value")]
    [InlineData("\u001e{\"error\":\"it broke\"}", "the backend failed, which is a fault in it and not in the claim: it broke")]
    [InlineData("\u001e{\"threw\":{}}", "the backend broke the protocol: 'threw' has the thrown type's names in 'types'")]
    [InlineData("\u001e{\"threw\":{\"types\":[]}}", "the backend broke the protocol: 'threw' has the thrown type's names in 'types'")]
    [InlineData("\u001e{\"threw\":{\"types\":\"E\"}}", "the backend broke the protocol: 'threw' has the thrown type's names in 'types'")]
    [InlineData("\u001e{\"threw\":\"E\"}", "the backend broke the protocol: 'threw' has the thrown type's names in 'types'")]
    public void An_answer_the_protocol_has_no_place_for_is_the_backend_s_fault(string line, string message)
    {
        using var backend = new BackendConnection(new Script(_ => [line]));

        var refused = Assert.Throws<ClaimRefusedException>(() => backend.Call("F", 0, []));

        Assert.Equal("PM1003", refused.Code);
        Assert.StartsWith(message, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_value_that_can_t_cross_refuses_the_claim_in_the_backend_s_words()
    {
        using var backend = new BackendConnection(new Script(static _ => ["\u001e{\"refused\":\"a stream has no value\"}"]));

        var refused = Assert.Throws<ClaimRefusedException>(() => backend.Call("F", 0, []));

        Assert.Equal(("PM1009", "a stream has no value"), (refused.Code, refused.Message));
    }

    [Fact]
    public void What_the_member_threw_is_an_exception_of_its_own()
    {
        using var backend = new BackendConnection(new Script(static _ => ["\u001e{\"threw\":{\"types\":[\"shop.Empty\",\"Error\"]}}"]));

        var threw = Assert.Throws<MemberThrewException>(() => backend.Call("F", 0, []));

        Assert.True(threw.Is("Empty") && threw.Is("shop.Empty") && threw.Is("Error") && !threw.Is("mpty"));
        Assert.Equal("shop.Empty", threw.Show());
        Assert.Equal("E: why", new MemberThrewException(["E"], "why").Show());
    }

    [Fact]
    public void A_backend_that_stopped_is_asked_nothing_more()
    {
        var script = new Script(static _ => []);
        using var backend = new BackendConnection(script);

        _ = Assert.Throws<ClaimRefusedException>(() => backend.Bind("F"));
        var again = Assert.Throws<ClaimRefusedException>(() => backend.Bind("F"));

        Assert.True(backend.Stopped);
        Assert.Equal(("PM1002", "the backend stopped: it exited with code 9"), (again.Code, again.Message));
        _ = Assert.Single(script.Sent);
    }

    [Fact]
    public void A_name_is_bound_once()
    {
        var script = new Script(static line => [line.Contains("none", StringComparison.Ordinal) ? "\u001e{\"bound\":[]}" : "\u001e{\"bound\":[{\"parameters\":[{\"name\":\"a\"}]}]}"]);
        using var backend = new BackendConnection(script);

        var member = backend.Bind("F")!;

        Assert.Same(member, backend.Bind("F"));
        Assert.Null(backend.Bind("none"));
        Assert.Null(backend.Bind("none"));
        Assert.Equal(2, script.Sent.Count);
        Assert.Equal("a: dyn", Assert.Single(Assert.Single(member.Overloads).Parameters).ToString());
    }

    [Theory]
    [InlineData("{\"bound\":1}", "'bound' is a list of overloads")]
    [InlineData("{\"bound\":[1]}", "an overload has 'parameters'")]
    [InlineData("{\"bound\":[{}]}", "an overload has 'parameters'")]
    [InlineData("{\"bound\":[{\"parameters\":1}]}", "an overload has 'parameters'")]
    [InlineData("{\"bound\":[{\"parameters\":[1]}]}", "a parameter has a 'name'")]
    [InlineData("{\"bound\":[{\"parameters\":[{}]}]}", "a parameter has a 'name'")]
    [InlineData("{\"bound\":[{\"parameters\":[{\"name\":1}]}]}", "a parameter has a 'name'")]
    [InlineData("{\"bound\":[{\"parameters\":[{\"name\":\"a\",\"spelled\":\"long\"}]}]}", "'spelled' is a list of a type's spellings")]
    [InlineData("{\"bound\":[{\"parameters\":[{\"name\":\"a\",\"spelled\":[1]}]}]}", "'spelled' is a list of a type's spellings")]
    [InlineData("{\"bound\":[{\"parameters\":[],\"result\":\"list(\"}]}", "'list(' is no type")]
    public void A_signature_the_protocol_has_no_place_for_is_the_backend_s_fault(string answer, string rule)
    {
        using var backend = new BackendConnection(new Script(_ => ["\u001e" + answer]));

        var refused = Assert.Throws<ClaimRefusedException>(() => backend.Bind("F"));

        Assert.Equal("PM1003", refused.Code);
        Assert.StartsWith($"the backend broke the protocol: {rule}", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_objects_are_equal_when_the_backend_says_so()
    {
        using var backend = new BackendConnection(new Script(static line => [line.Contains("o2", StringComparison.Ordinal) ? "\u001e{\"value\":true}" : "\u001e{\"value\":false}"]));

        Assert.True(backend.Same(new ObjectValue("o1", "T", null), new ObjectValue("o2", "T", null)));
        Assert.False(backend.Same(new ObjectValue("o1", "T", null), new ObjectValue("o3", "T", null)));
    }

    [Fact]
    public void Two_objects_of_one_type_are_equal_by_the_fields_both_show()
    {
        using var backend = new BackendConnection(new Script(static line => [line.Contains("\"bind\"", StringComparison.Ordinal) ? "\u001e{\"bound\":[{\"parameters\":[]}]}" : "\u001e{\"value\":false}"]));
        var evaluation = new ClaimEvaluation(backend, new MemberNames(backend, [], "F"), new Dictionary<string, ClaimText>());

        Assert.True(evaluation.Same(new ObjectValue("o1", "T", One), new ObjectValue("o2", "T", One)));
        Assert.False(evaluation.Same(new ObjectValue("o1", "T", One), new ObjectValue("o2", "U", One)));
        Assert.False(evaluation.Same(new ObjectValue("o1", "T", One), new ObjectValue("o2", "T", null)));
        Assert.False(evaluation.Same(new ObjectValue("o1", "T", null), new ObjectValue("o2", "T", One)));
    }

    [Fact]
    public void A_function_the_claim_passes_is_called_back_with_its_value_or_what_it_threw()
    {
        var calls = 0;
        var script = new Script(line => line.Contains("\"op\":\"call\"", StringComparison.Ordinal) ? ["\u001e{\"op\":\"invoke\",\"function\":\"f1\",\"arguments\":[{\"int\":\"1\"}]}"] : calls++ == 0 ? ["\u001e{\"value\":" + JsonElement.Parse(line).GetProperty("value").GetRawText() + "}"] : ["\u001e{\"threw\":{\"types\":[\"E\"],\"message\":\"why\"}}"]);
        using var backend = new BackendConnection(script);
        var given = backend.Function(1, arguments => calls == 0 ? arguments[0] : throw new MemberThrewException(["E"], "why"));

        Assert.Equal(One, backend.Call("F", 0, [given]));
        var threw = Assert.Throws<MemberThrewException>(() => backend.Call("F", 0, [given]));

        Assert.Equal("E: why", threw.Show());
        Assert.Equal("""{"op":"call","member":"F","overload":0,"arguments":[{"function":"f1","arity":1}]}""", script.Sent[0]);
        Assert.Equal("""{"threw":{"types":["E"],"message":"why"}}""", script.Sent[^1]);
    }

    [Theory]
    [InlineData("{\"threw\":{\"types\":[\"proofmark.Refused\"]}}")]
    [InlineData("{\"value\":null}")]
    public void A_refusal_in_a_function_the_claim_passes_reaches_the_claim_whatever_the_backend_does_with_it(string after)
    {
        var script = new Script(line => [line.Contains("\"op\"", StringComparison.Ordinal) ? "\u001e{\"op\":\"invoke\",\"function\":\"f1\",\"arguments\":[]}" : "\u001e" + after]);
        using var backend = new BackendConnection(script);
        _ = backend.Function(null, static _ => throw new ClaimRefusedException("PM0525", "'y' is not defined"));

        var refused = Assert.Throws<ClaimRefusedException>(() => backend.Call("F", 0, []));

        Assert.Equal(("PM0525", "'y' is not defined"), (refused.Code, refused.Message));
    }

    [Theory]
    [InlineData("{\"op\":\"invoke\"}")]
    [InlineData("{\"op\":\"invoke\",\"function\":\"f9\",\"arguments\":[]}")]
    [InlineData("{\"op\":\"invoke\",\"function\":\"f1\"}")]
    [InlineData("{\"op\":\"invoke\",\"function\":\"f1\",\"arguments\":1}")]
    public void An_invoke_of_nothing_is_the_backend_s_fault(string invoke)
    {
        var script = new Script(line => [line.Contains("\"op\"", StringComparison.Ordinal) ? "\u001e" + invoke : "\u001e{\"value\":null}"]);
        using var backend = new BackendConnection(script);
        _ = backend.Function(null, static _ => CelValue.Null);

        var refused = Assert.Throws<ClaimRefusedException>(() => backend.Call("F", 0, []));

        Assert.StartsWith("the backend broke the protocol: 'invoke' names a function the claim passed", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_backend_that_stops_inside_a_nested_call_is_sent_no_answer()
    {
        var script = new Script(static line => line.Contains("outer", StringComparison.Ordinal) ? ["\u001e{\"op\":\"invoke\",\"function\":\"f1\",\"arguments\":[]}"] : []);
        using var backend = new BackendConnection(script);
        _ = backend.Function(0, _ => backend.Call("inner", 0, []));

        var refused = Assert.Throws<ClaimRefusedException>(() => backend.Call("outer", 0, []));

        Assert.Equal("PM1002", refused.Code);
        Assert.Equal(2, script.Sent.Count);
    }

    [Fact]
    public void A_claim_s_functions_end_with_it()
    {
        var script = new Script(static line => [line.Contains("call", StringComparison.Ordinal) ? "\u001e{\"op\":\"invoke\",\"function\":\"f1\",\"arguments\":[]}" : "\u001e{\"value\":null}"]);
        using var backend = new BackendConnection(script);
        _ = backend.Function(0, static _ => CelValue.Null);

        backend.Reset();

        Assert.Equal("PM1003", Assert.Throws<ClaimRefusedException>(() => backend.Call("F", 0, [])).Code);
    }
}
