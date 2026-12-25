// The conformance kit's library in C++, as a backend of its own: what backends/conformance claims.
#include <cctype>
#include <iostream>
#include <thread>

#include "proofmark.hpp"

namespace {

struct DivideByZero : std::runtime_error {
    using std::runtime_error::runtime_error;
};

struct Point {
    std::int64_t x, y;

    Point translate(std::int64_t dx, std::int64_t dy) const { return {x + dx, y + dy}; }
    friend bool operator==(const Point& left, const Point& right) { return left.x == right.x && left.y == right.y; }
};

class Counter {
public:
    explicit Counter(std::int64_t count) : count_(count) {}
    std::int64_t increment() { return ++count_; }
    std::int64_t count() const { return count_; }

private:
    std::int64_t count_;
};

std::int64_t add(std::int64_t a, std::int64_t b) { return a + b; }

double scale(double x, std::optional<double> by) { return x * by.value_or(2.0); }

std::string join(const std::string& separator, const proofmark::rest<std::string>& parts) {
    std::string joined;
    for (const auto& part : parts.items) {
        joined += (&part == &parts.items.front() ? "" : separator) + part;
    }
    return joined;
}

std::int64_t divide(std::int64_t a, std::int64_t b) {
    if (b == 0) {
        throw DivideByZero(std::to_string(a) + " / 0");
    }
    return a / b;
}

std::vector<std::string> split(std::string_view text, std::optional<std::string> separator) {
    std::string by = separator.value_or(",");
    std::vector<std::string> parts;
    for (std::size_t at; (at = text.find(by)) != std::string_view::npos; text.remove_prefix(at + by.size())) {
        parts.emplace_back(text.substr(0, at));
    }
    parts.emplace_back(text);
    return parts;
}

std::map<std::string, std::int64_t> tally(const std::vector<std::string>& words) {
    std::map<std::string, std::int64_t> counts;
    for (const auto& word : words) {
        ++counts[word];
    }
    return counts;
}

std::int64_t apply(std::int64_t x, const std::function<std::int64_t(std::int64_t)>& f) { return f(x); }

std::int64_t combine(std::int64_t x, std::int64_t y, const std::function<std::int64_t(std::int64_t, std::int64_t)>& f) {
    return f(x, y);
}

std::vector<std::int64_t> map(std::vector<std::int64_t> items, const std::function<std::int64_t(std::int64_t)>& f) {
    for (auto& item : items) {
        item = f(item);
    }
    return items;
}

void each(const std::vector<std::int64_t>& items, const std::function<void(std::int64_t)>& visit) {
    for (auto item : items) {
        visit(item);
    }
}

std::int64_t or_else(std::optional<std::int64_t> value, const std::function<std::int64_t()>& fallback) { return value ? *value : fallback(); }

std::string shout(std::string text) {
    std::cout << text << std::endl << text;
    for (auto& letter : text) {
        letter = static_cast<char>(std::toupper(static_cast<unsigned char>(letter)));
    }
    return text;
}

} // namespace

int main() {
    proofmark::registry kit;
    kit.type<Point>("Point").constructor<std::int64_t, std::int64_t>({"x", "y"}).field("x", &Point::x).field("y", &Point::y).method("translate", {"dx", "dy"}, &Point::translate);
    kit.type<Counter>("Counter").constructor<std::int64_t>({"count"}).field("count", &Counter::count).method("increment", {}, &Counter::increment);
    kit.value("Kit.version", "1.0")
        .function("Kit.echo", {"value"}, [](proofmark::value value) { return value; })
        .function("Kit.add", {"a", "b"}, add)
        .function("Kit.scale", {"x", "by"}, scale)
        .function("Kit.join", {"separator", "parts"}, join)
        .function("Kit.describe", {"value"}, [](std::int64_t) { return "int"; })
        .function("Kit.describe", {"value"}, [](const std::string&) { return "string"; })
        .function("Kit.divide", {"a", "b"}, divide)
        .function("Kit.split", {"text", "separator"}, split)
        .function("Kit.tally", {"words"}, tally)
        .function("Kit.apply", {"x", "f"}, apply)
        .function("Kit.combine", {"x", "y", "f"}, combine)
        .function("Kit.map", {"items", "f"}, map)
        .function("Kit.each", {"items", "visit"}, each)
        .function("Kit.orElse", {"value", "fallback"}, or_else)
        .function("Kit.shout", {"text"}, shout)
        .function("Kit.exit", {"code"}, [](int code) { std::exit(code); })
        .function("Kit.sleep", {"milliseconds"}, [](std::int64_t milliseconds) {
            std::this_thread::sleep_for(std::chrono::milliseconds(milliseconds));
            return milliseconds;
        });
    return kit.serve();
}
