using System.Text.Json;
using Proofmark.Backends.Protocol;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Backends.Tests;

/// <summary>The JSON each value crosses as, both ways, and the types a signature spells.</summary>
public sealed class Crossing
{
    [Theory]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("\"é \\\"q\\\"\"")]
    [InlineData("""{"int":"-5"}""")]
    [InlineData("""{"uint":"18446744073709551615"}""")]
    [InlineData("""{"double":"1.5"}""")]
    [InlineData("""{"double":"NaN"}""")]
    [InlineData("""{"double":"Infinity"}""")]
    [InlineData("""{"double":"-Infinity"}""")]
    [InlineData("""{"bytes":"AP8="}""")]
    [InlineData("""{"timestamp":"2024-02-29T00:00:00.5Z"}""")]
    [InlineData("""{"duration":"1.5s"}""")]
    [InlineData("""[{"int":"1"},"two",[]]""")]
    [InlineData("""{"map":[["a",{"int":"1"}]]}""")]
    [InlineData("""{"function":"f1"}""")]
    public void A_value_is_written_as_it_was_read(string json) => Assert.Equal(json, Written(Read(json)));

    [Fact]
    public void An_object_is_sent_back_as_its_handle_alone()
    {
        var read = Assert.IsType<ObjectValue>(Read("""{"object":"o1","type":"Cart","view":{"map":[["total",{"int":"3"}]]}}"""));

        Assert.Equal("""{"object":"o1"}""", Written(read));
        Assert.Equal("Cart {\"total\": 3}", read.Show());
        Assert.Null(Assert.IsType<ObjectValue>(Read("""{"object":"o1","type":"Cart"}""")).View);
    }

    [Fact]
    public void Lists_and_maps_that_hold_an_object_keep_it()
    {
        const string held = """{"object":"o1","type":"Cart"}""";

        var list = Read($"[{held}]");
        var map = Read($$"""{"map":[["a",{{held}}]]}""");

        Assert.Equal(("""[{"object":"o1"}]""", """{"map":[["a",{"object":"o1"}]]}"""), (Written(list), Written(map)));
        Assert.Equal(("[Cart]", "{\"a\": Cart}"), (list.Show(), map.Show()));
        _ = Assert.IsType<ErrorValue>(list.ToCel(), exactMatch: false);
        _ = Assert.IsType<ErrorValue>(map.ToCel(), exactMatch: false);
    }

    [Fact]
    public void An_argument_left_out_and_a_function_have_forms_of_their_own()
    {
        var function = new FunctionValue(new Closure("f2", 2, static _ => CelValue.Null));

        Assert.Equal("""{"absent":true}""", Written(null));
        Assert.Equal("""{"function":"f2","arity":2}""", Written(function));
        Assert.Equal("a function", function.Show());
        Assert.Equal("PM1009", Assert.IsType<ErrorValue>(function.ToCel()).Code);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("{}")]
    [InlineData("""{"int":5}""")]
    [InlineData("""{"int":"9223372036854775808"}""")]
    [InlineData("""{"uint":"-1"}""")]
    [InlineData("""{"double":"1e999"}""")]
    [InlineData("""{"double":"soon"}""")]
    [InlineData("""{"double":1}""")]
    [InlineData("""{"bytes":"%"}""")]
    [InlineData("""{"bytes":1}""")]
    [InlineData("""{"timestamp":"soon"}""")]
    [InlineData("""{"timestamp":1}""")]
    [InlineData("""{"duration":"soon"}""")]
    [InlineData("""{"duration":1}""")]
    [InlineData("""{"map":1}""")]
    [InlineData("""{"map":[1]}""")]
    [InlineData("""{"map":[[1]]}""")]
    [InlineData("""{"map":[["a",null],["a",null]]}""")]
    [InlineData("""{"function":"f9"}""")]
    [InlineData("""{"function":1}""")]
    [InlineData("""{"object":1,"type":"T"}""")]
    [InlineData("""{"object":"o1"}""")]
    [InlineData("""{"object":"o1","type":1}""")]
    [InlineData("""{"date":"today"}""")]
    public void What_encodes_no_value_is_refused(string json) => Assert.Throws<FormatException>(() => Read(json));

    [Fact]
    public void A_cel_value_no_language_has_is_refused()
    {
        var refused = Assert.Throws<ClaimRefusedException>(static () => Written(new CelValue(Value.Error("PM0302", "divides by zero"))));

        Assert.Equal("PM1009", refused.Code);
    }

    [Theory]
    [InlineData("int")]
    [InlineData("string?")]
    [InlineData("shop.Cart")]
    [InlineData("list")]
    [InlineData("list(int)")]
    [InlineData("map(string, list(double))")]
    [InlineData("function")]
    [InlineData("function() -> null")]
    [InlineData("function(int, string?) -> list(int)")]
    public void A_type_shows_as_it_is_spelled(string type) => Assert.Equal(type, HostType.Parse(type)!.ToString());

    [Fact]
    public void A_type_may_be_spaced_as_its_backend_likes() =>
        Assert.Equal("map(string, function(int) -> int)", HostType.Parse(" map( string ,function( int )  ->int ) ")!.ToString());

    [Theory]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("list(")]
    [InlineData("list()")]
    [InlineData("list(int")]
    [InlineData("list(int, int)")]
    [InlineData("map(int)")]
    [InlineData("map(-)")]
    [InlineData("function() ->")]
    [InlineData("int int")]
    [InlineData("int(string)")]
    public void What_is_no_type_reads_as_none(string text) => Assert.Null(HostType.Parse(text));

    [Fact]
    public void A_type_nested_past_reason_reads_as_none() =>
        Assert.Null(HostType.Parse(string.Concat(Enumerable.Repeat("list(", 40)) + "int" + new string(')', 40)));

    private static HostValue Read(string json) =>
        Wire.Value(JsonElement.Parse(json), static id => id == "f1" ? new FunctionValue(new Closure(id, null, static _ => CelValue.Null)) : null);

    private static string Written(HostValue? value)
    {
        var message = Wire.Message(writer =>
        {
            writer.WritePropertyName("v");
            Wire.Write(writer, value);
        });
        return message["{\"v\":".Length..^1];
    }
}
