import java.util.List;
import java.util.Map;
import java.util.TreeMap;
import java.util.function.IntBinaryOperator;
import java.util.function.IntConsumer;
import java.util.function.IntSupplier;
import java.util.function.IntUnaryOperator;

/** The conformance kit's library in Java: what backends/conformance claims. */
public final class Kit {
    public static final String version = "1.0";

    private Kit() {
    }

    public static Object echo(Object value) {
        return value;
    }

    public static int add(int a, int b) {
        return a + b;
    }

    public static double scale(double x) {
        return scale(x, 2);
    }

    public static double scale(double x, double by) {
        return x * by;
    }

    public static String join(String separator, String... parts) {
        return String.join(separator, parts);
    }

    public static String describe(int value) {
        return "int";
    }

    public static String describe(String value) {
        return "string";
    }

    public static int divide(int a, int b) {
        if (b == 0) {
            throw new DivideByZero(a + " / 0");
        }
        return a / b;
    }

    public static List<String> split(String text) {
        return split(text, ",");
    }

    public static List<String> split(String text, String separator) {
        return List.of(text.split(java.util.regex.Pattern.quote(separator)));
    }

    public static Map<String, Integer> tally(List<String> words) {
        var counts = new TreeMap<String, Integer>();
        words.forEach(word -> counts.merge(word, 1, Integer::sum));
        return counts;
    }

    public static int apply(int x, IntUnaryOperator f) {
        return f.applyAsInt(x);
    }

    public static int combine(int x, int y, IntBinaryOperator f) {
        return f.applyAsInt(x, y);
    }

    public static List<Integer> map(List<Integer> items, java.util.function.Function<Integer, Integer> f) {
        return items.stream().map(f).toList();
    }

    public static void each(int[] items, IntConsumer visit) {
        for (int item : items) {
            visit.accept(item);
        }
    }

    public static int orElse(Integer value, IntSupplier fallback) {
        return value == null ? fallback.getAsInt() : value;
    }

    public static String shout(String text) {
        System.out.println(text);
        System.out.print(text);
        return text.toUpperCase(java.util.Locale.ROOT);
    }

    public static void exit(int code) {
        Runtime.getRuntime().halt(code);
    }

    public static int sleep(int milliseconds) throws InterruptedException {
        Thread.sleep(milliseconds);
        return milliseconds;
    }
}

final class DivideByZero extends RuntimeException {
    DivideByZero(String message) {
        super(message);
    }
}

record Point(int x, int y) {
    Point translate(int dx, int dy) {
        return new Point(x + dx, y + dy);
    }
}

final class Counter {
    public int count;

    Counter(int count) {
        this.count = count;
    }

    int increment() {
        return ++count;
    }
}
