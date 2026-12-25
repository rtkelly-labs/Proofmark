package proofmark;

import java.io.IOException;
import java.io.UncheckedIOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.List;
import java.util.Map;
import java.util.Objects;

/**
 * Runs claims from Java: starts {@code proofmark run} over this backend and the running class path. A JUnit
 * {@code @TestFactory} makes a test of each result:
 * <pre>{@code
 * @TestFactory
 * Stream<DynamicTest> claims() {
 *     return Claims.run("src/test/claims").stream().map(claim -> dynamicTest(claim.name(), claim::check));
 * }
 * }</pre>
 */
public final class Claims {
    /** One claim's result; {@code code} and {@code message} are null when it holds. */
    public record Result(String file, int line, int column, String member, String claim, String outcome, String code, String message) {
        /** Where the claim is, and its text. */
        public String name() {
            return file + ":" + line + " " + claim;
        }

        /** Throws an {@link AssertionError} unless the claim holds. */
        public void check() {
            if (!outcome.equals("passed")) {
                throw new AssertionError(file + ":" + line + ":" + column + " " + code + " " + message);
            }
        }
    }

    private Claims() {
    }

    /** Every result of the claims under some paths; {@code PROOFMARK} names the engine when it is not on the path. */
    public static List<Result> run(String... paths) {
        var command = new ArrayList<>(List.of(Objects.requireNonNullElse(System.getenv("PROOFMARK"), "proofmark"), "run"));
        command.addAll(List.of(paths));
        var java = Path.of(System.getProperty("java.home"), "bin", "java").toString();
        command.addAll(List.of("--format", "json", "--", java, "-cp", System.getProperty("java.class.path"), Backend.class.getName()));
        try {
            var process = new ProcessBuilder(command).redirectError(ProcessBuilder.Redirect.INHERIT).start();
            var output = new String(process.getInputStream().readAllBytes(), StandardCharsets.UTF_8);
            int status = process.waitFor();
            if (status != 0 && status != 1) {
                throw new IllegalStateException("proofmark run failed with exit code " + status);
            }
            var results = new ArrayList<Result>();
            // The report is laid out for people, on many lines; between its values a line end is a space.
            for (var item : (List<?>) ((Map<?, ?>) Json.read(output.replaceAll("\\R", " "))).get("claims")) {
                var claim = (Map<?, ?>) item;
                results.add(new Result((String) claim.get("file"), (Integer) claim.get("line"), (Integer) claim.get("column"), (String) claim.get("member"), (String) claim.get("claim"), (String) claim.get("outcome"), (String) claim.get("code"), (String) claim.get("message")));
            }
            if (results.isEmpty()) {
                throw new IllegalStateException(String.join(", ", paths) + " has no claims");
            }
            return results;
        } catch (IOException missing) {
            throw new UncheckedIOException("the proofmark command did not run; put it on the path, or set PROOFMARK to it", missing);
        } catch (InterruptedException stopped) {
            Thread.currentThread().interrupt();
            throw new IllegalStateException("interrupted while claims ran", stopped);
        }
    }
}
