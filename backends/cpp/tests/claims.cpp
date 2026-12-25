// The backend's own claims, run as a user's test program runs theirs.
#include <algorithm>

#include "proofmark.hpp"

struct ShopError : std::runtime_error {
    using std::runtime_error::runtime_error;
};

struct NotFound : ShopError {
    using ShopError::ShopError;
};

struct Cart {
    std::string owner;
    int count = 0;

    int add(int more) { return count += more; }
};

static int price(const std::string& name) {
    if (name.empty()) {
        throw 1;
    }
    return name == "tea" ? 250 : throw NotFound(name);
}

static std::string recover(const std::function<int()>& find) {
    try {
        return std::to_string(find());
    } catch (const NotFound& error) {
        return std::string("NotFound: ") + error.what();
    }
}

static std::unique_ptr<Cart> open(const std::string& owner) { return owner.empty() ? nullptr : std::make_unique<Cart>(Cart{owner, 0}); }

static void fill(Cart& cart, int count) { cart.count = count; }

int main(int argc, char** argv) {
    using clock = std::chrono::system_clock;
    proofmark::registry shop;
    shop.type<Cart>("Cart").constructor<std::string>({"owner"}).field("owner", &Cart::owner).field("count", &Cart::count).method("add", {"count"}, &Cart::add);
    shop.function("Shop.price", {"name"}, price)
        .function("Shop.recover", {"find"}, recover)
        .function("Shop.at", {"items", "index"}, [](const std::vector<int>& items, std::size_t index) { return items.at(index); })
        .function("Shop.small", {"n"}, [](std::int8_t n) { return static_cast<std::int8_t>(n + 1); })
        .function("Shop.tenth", {}, [] { return 0.1F; })
        .function("Shop.pair", {"n"}, [](int n) { return std::pair(n, std::to_string(n)); })
        .function("Shop.later", {"time", "by"}, [](clock::time_point time, std::chrono::milliseconds by) { return time + by; })
        .function("Shop.bytes", {"bytes"}, [](std::vector<std::byte> bytes) {
            std::reverse(bytes.begin(), bytes.end());
            return bytes;
        })
        .function("Shop.open", {"owner"}, open)
        .function("Shop.fill", {"cart", "count"}, fill)
        .function("Shop.newest", {"carts"}, [](const std::vector<Cart>& carts) { return carts.back(); });
    return shop.claims(argc, argv, "shop.claims");
}
