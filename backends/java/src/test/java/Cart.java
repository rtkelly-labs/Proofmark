import java.util.List;
import java.util.stream.Stream;

public record Cart(String owner, List<String> names) {
    public Cart(String owner) {
        this(owner, List.of());
    }

    public Cart add(String name) {
        return new Cart(owner, Stream.concat(names.stream(), Stream.of(name)).toList());
    }

    public int total() {
        return Shop.total(names, price -> price);
    }
}
