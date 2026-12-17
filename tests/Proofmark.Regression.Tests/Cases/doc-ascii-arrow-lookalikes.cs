// guards: ASCII look-alikes in doc code blocks: a Mermaid block is not read as claims (another lang), but an XML comment in a plain block is
// expect: PM0622 at doc-ascii-arrow-lookalikes.cs:12:22
public static class Flow
{
    /// <code lang="mermaid">
    /// graph TD
    /// A --> B
    /// </code>
    public static void Run() { }

    /// <code>
    /// &lt;!-- note --&gt;
    /// while (x --> 0) { }
    /// </code>
    public static void Note() { }
}
