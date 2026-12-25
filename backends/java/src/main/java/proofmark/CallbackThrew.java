package proofmark;

import java.util.List;

/** What a function the claim passed threw, when it was not thrown by this process. */
final class CallbackThrew extends RuntimeException {
    private static final long serialVersionUID = 1L;

    private final transient List<Object> types;

    CallbackThrew(List<Object> types, String message) {
        super(message);
        this.types = types;
    }

    List<Object> types() {
        return types;
    }
}
