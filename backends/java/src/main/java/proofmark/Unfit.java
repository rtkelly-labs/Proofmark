package proofmark;

/** A value no claim can hold, with why. */
final class Unfit extends RuntimeException {
    private static final long serialVersionUID = 1L;

    Unfit(String message) {
        super(message);
    }
}
