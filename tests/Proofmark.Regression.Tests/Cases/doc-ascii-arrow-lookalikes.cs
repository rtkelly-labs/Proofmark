// guards: ASCII look-alikes in doc code blocks: a Mermaid edge reads as a claim and an XML comment as one with no outcome (pinned for a ruling)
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
