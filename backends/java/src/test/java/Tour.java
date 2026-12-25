import java.util.List;
import java.util.function.Consumer;
import java.util.function.IntPredicate;
import java.util.stream.Collectors;
import java.util.stream.IntStream;
import java.util.stream.Stream;

/** A tour of claims in Java: every claim in these comments is run. */
public final class Tour {
    private Tour() {}

    /**
     * A title as a link has it. A snippet of Java is Javadoc's own, and claims are the cases around it:
     *
     * {@snippet lang="java" :
     * var link = "/posts/" + Tour.slug(title);
     * }
     *
     * {@snippet lang="claims" :
     * "Hello, World" -- slug() --> "hello-world"
     * "  two   words  " -- slug() --> "two-words"
     * "" -- slug() --> ""
     * }
     */
    public static String slug(String title) {
        return Stream.of(title.toLowerCase().split("[^a-z0-9]+")).filter(word -> !word.isEmpty()).collect(Collectors.joining("-"));
    }

    /** An amount can't be shared out. */
    public static final class NoShares extends RuntimeException {}

    /**
     * Shares an amount out; the first shares take what is left over.
     *
     * {@snippet lang="claims" :
     * (bill = 100)
     * bill, 4 -- share() --> [25, 25, 25, 25]
     * bill, 3 -- share() --> [34, _, 33]
     * bill, 3 -- share().size() --> 3
     * bill, 0 -- share() --> throws NoShares
     * cents: 11, ways: 4 -- share() -->
     *     [3, 3, 3, 2]
     * }
     */
    public static List<Integer> share(int cents, int ways) {
        if (ways < 1) {
            throw new NoShares();
        }
        return IntStream.range(0, ways).mapToObj(i -> cents / ways + (i < cents % ways ? 1 : 0)).toList();
    }

    /** No attempt worked. */
    public static final class GaveUp extends RuntimeException {}

    /**
     * Sends until it works, and gives the attempt that did.
     *
     * {@snippet lang="claims" :
     * 3 -- retry(attempt => true) --> 1
     * 3 -- retry(attempt => attempt == 2) --> 2
     * 3 -- retry(attempt => false) --> throws GaveUp
     * }
     */
    public static int retry(int times, IntPredicate send) {
        return IntStream.rangeClosed(1, times).filter(send).findFirst().orElseThrow(GaveUp::new);
    }

    /**
     * Sends to each name. The claims define {@code send} nowhere, so it stands in and records its calls.
     *
     * {@snippet lang="claims" :
     * ["ada", "bob"] -- notify(send) --> send("bob") runs
     * [] -- notify(send) --> runs    (send not called)
     * }
     */
    public static void notify(List<String> names, Consumer<String> send) {
        names.forEach(send);
    }

    /** An account holds too little. */
    public static final class Overdrawn extends RuntimeException {}

    /** What somebody holds. */
    public record Account(String owner, int balance) {
        /**
         * The account with less in it.
         *
         * {@snippet lang="claims" :
         * (ada = Account("ada", 100))
         * ada -- withdraw(30) --> Account("ada", 70)
         * ada -- withdraw(30).withdraw(70).balance --> 0
         * ada -- withdraw(101) --> throws Overdrawn
         * }
         *
         * <p>It gives a new account, so this does not hold:
         *
         * <pre>{@code
         * ```claims fails
         * (ada = Account("ada", 100))
         * ada -- withdraw(30) --> ada
         * ```
         * }</pre>
         */
        public Account withdraw(int amount) {
            if (amount > balance) {
                throw new Overdrawn();
            }
            return new Account(owner, balance - amount);
        }
    }
}
