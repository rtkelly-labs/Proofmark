/** One name for several types: which overload a comment's claims are about. */
public final class Overloads {
    private Overloads() {
    }

    /**
     * The bits an int takes. An int and a long are both a whole number to a claim, and this one runs what it stands on.
     *
     * {@snippet lang="claims" :
     * 7 -- width() --> 32
     * }
     */
    public static int width(int value) {
        return Integer.SIZE;
    }

    /**
     * The bits a long takes.
     *
     * {@snippet lang="claims" :
     * 7 -- width() --> 64
     * }
     */
    public static int width(final long value) {
        return Long.SIZE;
    }

    /**
     * The letters a text has.
     *
     * {@snippet lang="claims" :
     * "tea" -- width() --> 3
     * }
     *
     * <p>A number is another overload's, whatever would run:
     *
     * <pre>{@code
     * ```claims refuses PM1005
     * 7 -- width() --> 32
     * ```
     * }</pre>
     */
    public static int width(String value) {
        return value.length();
    }
}
