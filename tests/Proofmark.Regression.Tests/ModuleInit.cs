using System.Runtime.CompilerServices;
using DiffEngine;

namespace Proofmark.Regression.Tests;

/// <summary>The suite's Verify settings, applied once before any test runs.</summary>
internal static class ModuleInit
{
    [ModuleInitializer]
    internal static void Init()
    {
        // Without this, null and an empty collection snapshot the same (the estate default).
        VerifierSettings.DontIgnoreEmptyCollections();

        // A mismatch writes a .received file and fails; it never opens a diff tool, on CI or on a shared machine.
        DiffRunner.Disabled = true;

        // Snapshots are UTF-8 without a byte-order mark, as .editorconfig asks of every file.
        VerifierSettings.UseUtf8NoBom();
    }
}
