import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;
import static org.junit.jupiter.api.DynamicTest.dynamicTest;

import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.List;
import java.util.stream.Stream;
import org.junit.jupiter.api.DynamicTest;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.TestFactory;
import org.junit.jupiter.api.io.TempDir;
import proofmark.Claims;

/** The shared example as a Java project tests it, and what claims that don't pass do to their tests. */
class ClaimsTest {
    @TempDir
    Path made;

    @TestFactory
    Stream<DynamicTest> claims() {
        return Claims.run("../example/shop.claims").stream().map(claim -> dynamicTest(claim.name(), claim::check));
    }

    @Test
    void aClaimThatDoesNotHoldFailsItsTest() throws IOException {
        var results = run("Shop.price\n    \"tea\" -- price() --> 300\n    \"tea\" -- cost() --> 250\n");

        assertTrue(assertThrows(AssertionError.class, results.get(0)::check).getMessage().contains(":2:5 PM0501 "));
        assertTrue(assertThrows(AssertionError.class, results.get(1)::check).getMessage().contains(":3:5 PM1004 "));
    }

    @Test
    void aFileWithNoClaimsIsAnError() {
        assertTrue(assertThrows(IllegalStateException.class, () -> run("# Nothing yet.\n")).getMessage().endsWith("has no claims"));
    }

    @Test
    void aRunThatCanNotStartIsAnError() {
        assertThrows(IllegalStateException.class, () -> Claims.run("missing.claims"));
    }

    private List<Claims.Result> run(String text) throws IOException {
        return Claims.run(Files.writeString(made.resolve("made.claims"), text).toString());
    }
}
