using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// CEL's optionals have no .NET value for a claim to give or compare, so each form is PM0522 naming what it is and the
/// plain form to write instead, never a PM0520 asking to register a function.
/// </summary>
public sealed class Optionals
{
    [Fact]
    public void Each_optional_form_is_refused_with_the_plain_form_to_write()
    {
        var generated = DocProject.Of("""
            namespace Lib;

            public static class Calc
            {
                /// <summary>Measures.</summary>
                /// <code>
                /// "a" -- Len() --> {"a": 3}.?a.orValue(0) - 2
                /// "a" -- Len() --> {"a": 3}[?"a"].orValue(0) - 2
                /// "a" -- Len() --> optional.of(1).value()
                /// "a" -- Len() --> optional.none().orValue(1)
                /// "a" -- Len() --> optional.ofNonZeroValue(1).value()
                /// "a" -- Len() --> size([?optional.of(1)])
                /// "a" -- Len() --> size({?"a": optional.of(1)})
                /// (one = {"a": 1}.?a.value())
                /// "a" -- Len() --> one
                /// </code>
                public static int Len(string s) => s.Length;
            }
            """).Generate();

        Assert.Equal(
            [
                """PM0522 /lib/Lib.cs(14,16): '{"a": 1}.?a' is CEL's optional selection, which is not run as a test yet; select the field plainly where it is always there""",
                """PM0522 /lib/Lib.cs(7,26): '{"a": 3}.?a' is CEL's optional selection, which is not run as a test yet; select the field plainly where it is always there""",
                """PM0522 /lib/Lib.cs(8,26): '{"a": 3}[?"a"]' is CEL's optional index, which is not run as a test yet; index it plainly where the item is always there""",
                "PM0522 /lib/Lib.cs(9,26): 'optional.of(1)' is CEL's optional, which is not run as a test yet; write the value itself",
                "PM0522 /lib/Lib.cs(10,26): 'optional.none()' is CEL's optional, which is not run as a test yet; write the value itself",
                "PM0522 /lib/Lib.cs(11,26): 'optional.ofNonZeroValue(1)' is CEL's optional, which is not run as a test yet; write the value itself",
                "PM0522 /lib/Lib.cs(12,31): '[?optional.of(1)]' is CEL's optional element, which is not run as a test yet; write each element plainly",
                """PM0522 /lib/Lib.cs(13,31): '{?"a": optional.of(1)}' is CEL's optional entry, which is not run as a test yet; write each entry plainly""",
                $"PM0533 /lib/Lib.cs(15,9): '{WalkingSkeleton.Printed("\"a\" -- Len() --> one")}' uses one, whose definition at line 14 is refused, so the claim is not run; fix the definition",
            ],
            generated.Diagnostics);
    }
}
