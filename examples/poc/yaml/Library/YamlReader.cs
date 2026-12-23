using YamlDotNet.Serialization;

namespace Examples.YamlReaderDemo;

/// <summary>Example consumer of YamlDotNet.</summary>
public static class YamlReader
{
    /// <summary>Counts entries in a YAML sequence of strings.</summary>
    /// <remarks>
    /// <code>
    /// "[]" -- CountItems() --> 0
    /// "[a]" -- CountItems() --> 1
    /// "[a, b, c]" -- CountItems() --> 3
    /// "[\"a, b\", c]" -- CountItems() --> 2
    /// "[a, b" -- CountItems() --> throws YamlException
    /// </code>
    /// </remarks>
    public static int CountItems(string yaml) =>
        new DeserializerBuilder().Build().Deserialize<List<string>>(yaml).Count;

    /// <summary>Reads the required name field from a YAML mapping.</summary>
    /// <remarks>
    /// <code>
    /// "{name: Alice}" -- ReadName() --> "Alice"
    /// "{name: \"Ada, Lovelace\", age: 36}" -- ReadName() --> "Ada, Lovelace"
    /// "{}" -- ReadName() --> throws KeyNotFoundException
    /// </code>
    /// </remarks>
    public static string ReadName(string yaml) =>
        new DeserializerBuilder().Build().Deserialize<Dictionary<string, string>>(yaml)["name"];
}
