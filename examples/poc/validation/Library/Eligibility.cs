using FluentValidation;

namespace Examples.EligibilityDemo;

/// <summary>Example consumer of FluentValidation.</summary>
public static class Eligibility
{
    private static readonly InlineValidator<int> Ages = new();
    private static readonly InlineValidator<string> Names = new();

    static Eligibility()
    {
        Ages.RuleFor(age => age).InclusiveBetween(18, 65);
        Names.RuleFor(name => name).NotEmpty().MaximumLength(12);
    }

    /// <summary>Checks the inclusive age range for enrolment.</summary>
    /// <remarks>
    /// <code>
    /// 17 -- AgeAllowed() --> false
    /// 18 -- AgeAllowed() --> true
    /// 65 -- AgeAllowed() --> true
    /// 66 -- AgeAllowed() --> false
    /// </code>
    /// </remarks>
    public static bool AgeAllowed(int age) => Ages.Validate(age).IsValid;

    /// <summary>Requires a nonblank display name of at most twelve characters.</summary>
    /// <remarks>
    /// <code>
    /// "" -- NameAllowed() --> false
    /// "   " -- NameAllowed() --> false
    /// "ABCDEFGHIJKL" -- NameAllowed() --> true
    /// "ABCDEFGHIJKLM" -- NameAllowed() --> false
    /// </code>
    /// </remarks>
    public static bool NameAllowed(string name) => Names.Validate(name).IsValid;
}
