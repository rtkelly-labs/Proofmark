#include <functional>
#include <map>
#include <optional>
#include <proofmark.hpp>
#include <stdexcept>
#include <string>
#include <vector>

// The code the claims are about.

struct NotFound : std::runtime_error {
    using std::runtime_error::runtime_error;
};

/// What one item costs.
///
/// ```claims
/// Shop.price
///     "tea" -- price() --> 250
///     "hat" -- price() --> throws NotFound
/// ```
static int price(const std::string& name) {
    static const std::map<std::string, int> prices{{"tea", 250}, {"mug", 650}};
    const auto found = prices.find(name);
    return found == prices.end() ? throw NotFound(name) : found->second;
}

static int total(const std::vector<std::string>& names, const std::function<int(int)>& discount) {
    int sum = 0;
    for (const auto& name : names) {
        sum += discount(price(name));
    }
    return sum;
}

static void receipt(const std::vector<std::string>& names, const std::function<void(std::string, int)>& line) {
    for (const auto& name : names) {
        line(name, price(name));
    }
}

struct Cart {
    std::string owner;
    std::vector<std::string> names;

    Cart add(const std::string& name) const {
        auto with = *this;
        with.names.push_back(name);
        return with;
    }

    int total() const {
        return ::total(names, [](int price) { return price; });
    }
};

// What the claims call it by.

int main(int argc, char** argv) {
    proofmark::registry shop;
    shop.type<Cart>("Cart").field("owner", &Cart::owner).field("names", &Cart::names).method("add", {"name"}, &Cart::add).method("total", {}, &Cart::total);
    shop.function("Cart", {"owner", "names"}, [](std::string owner, std::optional<std::vector<std::string>> names) { return Cart{owner, names.value_or(std::vector<std::string>{})}; })
        .function("Shop.price", {"name"}, price)
        .function("Shop.total", {"names", "discount"}, total)
        .function("Shop.receipt", {"names", "line"}, receipt);
    return shop.claims(argc, argv, "../example/shop.claims");
}
