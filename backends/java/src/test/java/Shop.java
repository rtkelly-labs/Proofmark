import java.util.List;
import java.util.Map;
import java.util.function.IntUnaryOperator;
import java.util.function.ObjIntConsumer;

public final class Shop {
    private static final Map<String, Integer> PRICES = Map.of("tea", 250, "mug", 650);

    /**
     * What one item costs.
     *
     * <pre>{@code
     * ```claims
     * Shop.price
     *     "tea" -- price() --> 250
     *     "hat" -- price() --> throws NotFound
     * ```
     * }</pre>
     */
    public static int price(String name) {
        if (!PRICES.containsKey(name)) {
            throw new NotFound(name);
        }
        return PRICES.get(name);
    }

    public static int total(List<String> names, IntUnaryOperator discount) {
        return names.stream().mapToInt(Shop::price).map(discount).sum();
    }

    public static void receipt(List<String> names, ObjIntConsumer<String> line) {
        names.forEach(name -> line.accept(name, price(name)));
    }
}
