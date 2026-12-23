using Humanizer;

namespace Examples.InflectionDemo;

/// <summary>Example consumer of Humanizer.Core.</summary>
public static class Inflection
{
    /// <summary>Pluralizes a singular English noun.</summary>
    /// <remarks>
    /// <code>
    /// "person" -- Pluralize() --> "people"
    /// "category" -- Pluralize() --> "categories"
    /// "quiz" -- Pluralize() --> "quizzes"
    /// "sheep" -- Pluralize() --> "sheep"
    /// "mouse" -- Pluralize() --> "mice"
    /// </code>
    /// </remarks>
    public static string Pluralize(string noun) => noun.Pluralize();

    /// <summary>Returns the singular form of a plural English noun.</summary>
    /// <remarks>
    /// <code>
    /// "People" -- Singularize() --> "Person"
    /// "statuses" -- Singularize() --> "status"
    /// </code>
    /// </remarks>
    public static string Singularize(string noun) => noun.Singularize();

    /// <summary>Converts an identifier to snake case.</summary>
    /// <remarks>
    /// <code>
    /// "HTMLParser" -- Underscore() --> "html_parser"
    /// </code>
    /// </remarks>
    public static string Underscore(string name) => name.Underscore();
}
