// Runs Proofmark claims against C++17 or later. C++ keeps no list of its functions, so a test program names the ones its
// claims are about; their types are read from the functions themselves:
//
//     int main(int argc, char** argv) {
//         proofmark::registry shop;
//         shop.type<Cart>("Cart").constructor<std::string>({"owner"}).field("owner", &Cart::owner).method("total", {}, &Cart::total);
//         shop.function("Shop.price", {"name"}, price);
//         return shop.claims(argc, argv, "claims");
//     }
//
// docs/18-backends.md describes how each C++ value crosses to a claim. It is built on proofmark.h, for C.
#ifndef PROOFMARK_HPP
#define PROOFMARK_HPP

#include <algorithm>
#include <array>
#include <charconv>
#include <chrono>
#include <cstddef>
#include <cstdint>
#include <cstdlib>
#include <exception>
#include <functional>
#include <initializer_list>
#include <limits>
#include <list>
#include <map>
#include <memory>
#include <optional>
#include <set>
#include <stdexcept>
#include <string>
#include <string_view>
#include <tuple>
#include <type_traits>
#include <typeinfo>
#include <unordered_map>
#include <unordered_set>
#include <utility>
#include <variant>
#include <vector>

#include <cxxabi.h>

#include "proofmark.h"

namespace proofmark {

// Any value a claim can hold; a parameter of this type takes whatever a claim gives.
using value = pm_value;

// Every further argument of a call, as a last parameter.
template <class T>
struct rest {
    std::vector<T> items;
};

// Why a value can't cross.
class refused : public std::runtime_error {
public:
    using std::runtime_error::runtime_error;
};

// What a function the claim passed threw, when this process did not throw it.
class callback_error : public std::runtime_error {
public:
    callback_error(pm_value thrown, const std::string& message) : std::runtime_error(message), thrown_(thrown) {}
    const pm_value& thrown() const { return thrown_; }

private:
    pm_value thrown_;
};

namespace detail {
template <class T>
struct known;
template <class T>
pm_value keep(std::shared_ptr<T> object);
} // namespace detail

// How a type crosses; specialise it to give a type of your own a claim value. As it stands, it is for any other class: an
// object that stays in this process. Every parameter that names it, by value, reference or pointer, is given the one
// object, so a member that changes it changes what the claim reads.
template <class T, class = void>
struct convert {
    static_assert(std::is_class_v<T>, "proofmark has no claim value for this type; pass a lambda that takes and gives ones it has");
    static constexpr bool object = true;
    static std::string spell() {
        detail::known<T>::of().spelled = true;
        return detail::known<T>::of().name;
    }
    template <class U>
    static pm_value into(U&& value) {
        return detail::keep(std::make_shared<T>(std::forward<U>(value)));
    }
};

namespace detail {

inline std::string text(const pm_value& value) { return {value.as.text.data, value.as.text.length}; }

inline std::string nullable(std::string type) { return type == "dyn" || type == "null" || type.back() == '?' ? type : type + "?"; }

[[noreturn]] inline void misfit(const std::string& type) { throw refused("the argument does not fit C++'s " + type); }

inline void need(const pm_value& value, pm_kind kind, const char* type) {
    if (value.kind != kind) {
        misfit(type);
    }
}

inline std::string demangled(const char* name) {
    int status = 0;
    std::unique_ptr<char, void (*)(void*)> read(abi::__cxa_demangle(name, nullptr, nullptr, &status), std::free);
    std::string given = status == 0 ? read.get() : name;
    for (std::size_t at; (at = given.find("::")) != std::string::npos;) {
        given.replace(at, 2, ".");
    }
    return given;
}

template <class T, class = void>
struct has_equal : std::false_type {};
template <class T>
struct has_equal<T, std::void_t<decltype(static_cast<bool>(std::declval<const T&>() == std::declval<const T&>()))>> : std::true_type {};

// An object a claim holds is a shared pointer, whichever way C++ gave it.
template <class T>
struct kept {
    std::shared_ptr<T> object;
};

// What claims know of a type: its name and how to read its fields.
template <class T>
struct known {
    static known& of() {
        static known one;
        return one;
    }

    std::string name = demangled(typeid(T).name());
    bool spelled = false;
    std::vector<std::pair<std::string, std::function<pm_value(const T&)>>> fields;
    pm_type type{name.c_str(), read, has_equal<T>::value ? equal : nullptr, [](void* object) { delete static_cast<kept<T>*>(object); }};

    static pm_value read(const void* object) {
        auto& own = of().fields;
        pm_value map = pm_map(own.size());
        for (std::size_t i = 0; i < own.size(); i++) {
            map.as.list.items[2 * i] = pm_string(own[i].first.c_str());
            try {
                map.as.list.items[2 * i + 1] = own[i].second(*static_cast<const kept<T>*>(object)->object);
            } catch (const std::exception&) {
                // One whose fields can't cross still does, without them.
                return pm_map(0);
            }
        }
        return map;
    }

    static bool equal(const void* left, const void* right) {
        if constexpr (has_equal<T>::value) {
            return static_cast<bool>(*static_cast<const kept<T>*>(left)->object == *static_cast<const kept<T>*>(right)->object);
        } else {
            return left == right;
        }
    }
};

template <class T>
pm_value keep(std::shared_ptr<T> object) {
    using plain = std::remove_const_t<T>;
    return object == nullptr ? pm_null() : pm_object(&known<plain>::of().type, new kept<plain>{std::const_pointer_cast<plain>(std::move(object))});
}

template <class T>
std::shared_ptr<T>& held(const pm_value& value) {
    if (value.kind != PM_OBJECT || value.as.object.type != &known<T>::of().type) {
        misfit(known<T>::of().name);
    }
    return static_cast<kept<T>*>(value.as.object.pointer)->object;
}

// The value a parameter's own type is made from: `const std::string&` from a std::string, `Cart&` from the Cart kept.
template <class P>
using bare = std::remove_cv_t<std::remove_reference_t<P>>;

template <class T, class = void>
struct is_object : std::false_type {};
template <class T>
struct is_object<T, std::enable_if_t<convert<T>::object>> : std::true_type {};

template <class P>
struct argument {
    std::optional<bare<P>> own;
    bare<P>* lent = nullptr;

    explicit argument(const pm_value& value) {
        if constexpr (is_object<bare<P>>::value) {
            lent = held<bare<P>>(value).get();
        } else {
            own.emplace(convert<bare<P>>::from(value));
        }
    }

    P pass() {
        // Not kept as a pointer, since an argument moves before it is passed.
        bare<P>& value = lent != nullptr ? *lent : *own;
        if constexpr (std::is_lvalue_reference_v<P>) {
            return value;
        } else if constexpr (std::is_rvalue_reference_v<P> || !is_object<bare<P>>::value) {
            return std::move(value);
        } else {
            return P(value);
        }
    }
};

template <class T>
pm_value given(T&& result) {
    return convert<bare<T>>::into(std::forward<T>(result));
}

template <class R, class F, class... A>
pm_value outcome(F&& call, A&&... arguments) {
    if constexpr (std::is_void_v<R>) {
        std::forward<F>(call)(std::forward<A>(arguments)...);
        return pm_null();
    } else {
        return given(std::forward<F>(call)(std::forward<A>(arguments)...));
    }
}

// The last exception a claim's member threw, so a function that gets it back from a claim's lambda can catch it.
struct last_thrown {
    std::exception_ptr error;
    std::string types;
    std::string message;
};
inline last_thrown& last() {
    static last_thrown one;
    return one;
}

inline std::string names(const pm_value& types) {
    std::string all;
    for (std::size_t i = 0; i < types.as.list.count; i++) {
        all += text(types.as.list.items[i]) + "\n";
    }
    return all;
}

// A type's name and its bases', nearest first.
inline void bases(const std::type_info* type, std::vector<std::string>& all) {
    all.push_back(demangled(type->name()));
    if (auto* one = dynamic_cast<const abi::__si_class_type_info*>(type)) {
        bases(one->__base_type, all);
    } else if (auto* many = dynamic_cast<const abi::__vmi_class_type_info*>(type)) {
        for (unsigned i = 0; i < many->__base_count; i++) {
            bases(many->__base_info[i].__base_type, all);
        }
    }
}

// What was caught, as the engine reads it: its types, then its message.
inline pm_value describe(const std::string& message) {
    std::vector<std::string> all;
    if (auto* type = abi::__cxa_current_exception_type()) {
        bases(type, all);
    }
    pm_value thrown = pm_list(2);
    thrown.as.list.items[0] = pm_list(all.size());
    for (std::size_t i = 0; i < all.size(); i++) {
        thrown.as.list.items[0].as.list.items[i] = pm_string(all[i].c_str());
    }
    thrown.as.list.items[1] = pm_string(message.c_str());
    last() = {std::current_exception(), names(thrown.as.list.items[0]), message};
    return thrown;
}

template <class R>
R answer(const pm_value& function, const std::vector<pm_value>& arguments) {
    pm_value result;
    switch (pm_try_invoke(function, arguments.data(), arguments.size(), &result)) {
    case PM_NULL:
        if constexpr (std::is_void_v<R>) {
            return;
        } else {
            return argument<R>(result).pass();
        }
    case PM_LIST:
        if (last().error != nullptr && last().types == names(result.as.list.items[0]) && last().message == text(result.as.list.items[1])) {
            std::rethrow_exception(last().error);
        }
        throw callback_error(result, text(result.as.list.items[1]));
    default:
        throw refused(text(result));
    }
}

} // namespace detail

template <>
struct convert<pm_value> {
    static std::string spell() { return "dyn"; }
    static pm_value from(const pm_value& value) { return value; }
    static pm_value into(const pm_value& value) { return value; }
};

template <>
struct convert<bool> {
    static std::string spell() { return "bool"; }
    static bool from(const pm_value& value) {
        detail::need(value, PM_BOOL, "bool");
        return value.as.truth;
    }
    static pm_value into(bool value) { return pm_bool(value); }
};

template <>
struct convert<char> {
    static std::string spell() { return "string"; }
    static char from(const pm_value& value) {
        if (value.kind != PM_STRING || value.as.text.length != 1) {
            detail::misfit("char");
        }
        return value.as.text.data[0];
    }
    static pm_value into(char value) { return pm_string_of(&value, 1); }
};

template <class T>
struct convert<T, std::enable_if_t<std::is_integral_v<T>>> {
    static std::string spell() { return std::is_signed_v<T> ? "int" : "uint"; }
    static T from(const pm_value& value) {
        bool fits = false;
        if (value.kind == PM_INT) {
            fits = value.as.integer < 0 ? std::is_signed_v<T> && value.as.integer >= static_cast<std::int64_t>(std::numeric_limits<T>::min()) : static_cast<std::uint64_t>(value.as.integer) <= static_cast<std::uint64_t>(std::numeric_limits<T>::max());
        } else if (value.kind == PM_UINT) {
            fits = value.as.natural <= static_cast<std::uint64_t>(std::numeric_limits<T>::max());
        }
        if (!fits) {
            throw refused((value.kind == PM_INT ? std::to_string(value.as.integer) : value.kind == PM_UINT ? std::to_string(value.as.natural) : "the argument") + " does not fit C++'s " + detail::demangled(typeid(T).name()));
        }
        return static_cast<T>(value.kind == PM_INT ? value.as.integer : static_cast<std::int64_t>(value.as.natural));
    }
    static pm_value into(T value) {
        if constexpr (std::is_signed_v<T>) {
            return pm_int(value);
        } else {
            return pm_uint(value);
        }
    }
};

// An enum crosses as its number.
template <class T>
struct convert<T, std::enable_if_t<std::is_enum_v<T>>> {
    using number = std::underlying_type_t<T>;
    static std::string spell() { return convert<number>::spell(); }
    static T from(const pm_value& value) { return static_cast<T>(convert<number>::from(value)); }
    static pm_value into(T value) { return convert<number>::into(static_cast<number>(value)); }
};

template <class T>
struct convert<T, std::enable_if_t<std::is_floating_point_v<T>>> {
    static std::string spell() { return "double"; }
    static T from(const pm_value& value) {
        detail::need(value, PM_DOUBLE, "double");
        return static_cast<T>(value.as.number);
    }
    static pm_value into(T value) {
        if constexpr (std::is_same_v<T, float>) {
            // The double its shortest decimal names, so 0.1f is 0.1.
            std::array<char, 64> digits{};
            std::to_chars(digits.data(), digits.data() + digits.size() - 1, value);
            return pm_double(std::strtod(digits.data(), nullptr));
        } else {
            return pm_double(static_cast<double>(value));
        }
    }
};

template <>
struct convert<std::string> {
    static std::string spell() { return "string"; }
    static std::string from(const pm_value& value) {
        detail::need(value, PM_STRING, "std::string");
        return detail::text(value);
    }
    static pm_value into(const std::string& value) { return pm_string_of(value.data(), value.size()); }
};

// Text the claim holds until it ends, so a view or a pointer to it may be kept as long.
template <>
struct convert<std::string_view> {
    static std::string spell() { return "string"; }
    static std::string_view from(const pm_value& value) {
        detail::need(value, PM_STRING, "std::string_view");
        return {value.as.text.data, value.as.text.length};
    }
    static pm_value into(std::string_view value) { return pm_string_of(value.data(), value.size()); }
};

template <>
struct convert<const char*> {
    static std::string spell() { return "string?"; }
    static const char* from(const pm_value& value) {
        if (value.kind == PM_NULL) {
            return nullptr;
        }
        detail::need(value, PM_STRING, "const char*");
        return value.as.text.data;
    }
    static pm_value into(const char* value) { return pm_string(value); }
};

template <std::size_t N>
struct convert<char[N]> : convert<const char*> {};

template <>
struct convert<std::monostate> {
    static std::string spell() { return "null"; }
    static std::monostate from(const pm_value&) { return {}; }
    static pm_value into(std::monostate) { return pm_null(); }
};

template <class T>
struct convert<std::optional<T>> {
    static constexpr bool optional = true;
    static std::string spell() { return detail::nullable(convert<T>::spell()); }
    static std::optional<T> from(const pm_value& value) {
        if (value.kind == PM_NULL || value.kind == PM_ABSENT) {
            return std::nullopt;
        }
        return detail::argument<T>(value).pass();
    }
    static pm_value into(const std::optional<T>& value) { return value ? detail::given(*value) : pm_null(); }
};

// Bytes: a claim writes b"...". A vector of any other number is a list.
template <>
struct convert<std::vector<std::byte>> {
    static std::string spell() { return "bytes"; }
    static std::vector<std::byte> from(const pm_value& value) {
        detail::need(value, PM_BYTES, "std::vector<std::byte>");
        auto* first = reinterpret_cast<const std::byte*>(value.as.text.data);
        return {first, first + value.as.text.length};
    }
    static pm_value into(const std::vector<std::byte>& value) { return pm_bytes(value.data(), value.size()); }
};

namespace detail {

template <class C, class T>
struct convert_list {
    static std::string spell() { return "list(" + convert<T>::spell() + ")"; }
    static C from(const pm_value& value) {
        need(value, PM_LIST, "list");
        C items;
        for (std::size_t i = 0; i < value.as.list.count; i++) {
            items.insert(items.end(), argument<T>(value.as.list.items[i]).pass());
        }
        return items;
    }
    static pm_value into(const C& value) {
        pm_value list = pm_list(value.size());
        std::size_t i = 0;
        for (const auto& item : value) {
            list.as.list.items[i++] = given(static_cast<const T&>(item));
        }
        return list;
    }
};

template <class C, class K, class V>
struct convert_map {
    static std::string spell() { return "map(" + convert<K>::spell() + ", " + convert<V>::spell() + ")"; }
    static C from(const pm_value& value) {
        need(value, PM_MAP, "map");
        C map;
        for (std::size_t i = 0; i < value.as.list.count; i++) {
            map.emplace(argument<K>(value.as.list.items[2 * i]).pass(), argument<V>(value.as.list.items[2 * i + 1]).pass());
        }
        return map;
    }
    static pm_value into(const C& value) {
        pm_value map = pm_map(value.size());
        std::size_t i = 0;
        for (const auto& [key, item] : value) {
            map.as.list.items[i++] = given(key);
            map.as.list.items[i++] = given(item);
        }
        return map;
    }
};

template <class T, class... E>
struct convert_tuple {
    static std::string spell() { return "list"; }
    static T from(const pm_value& value) {
        need(value, PM_LIST, "tuple");
        if (value.as.list.count != sizeof...(E)) {
            throw refused("a tuple of " + std::to_string(sizeof...(E)) + " can't hold " + std::to_string(value.as.list.count));
        }
        return from(value, std::index_sequence_for<E...>());
    }
    static pm_value into(const T& value) {
        return std::apply([](const auto&... each) {
            pm_value list = pm_list(sizeof...(each));
            std::size_t i = 0;
            ((list.as.list.items[i++] = given(each)), ...);
            return list;
        }, value);
    }

private:
    template <std::size_t... I>
    static T from(const pm_value& value, std::index_sequence<I...>) {
        return T(argument<E>(value.as.list.items[I]).pass()...);
    }
};

} // namespace detail

template <class T>
struct convert<std::vector<T>> : detail::convert_list<std::vector<T>, T> {};
template <class T>
struct convert<std::list<T>> : detail::convert_list<std::list<T>, T> {};
template <class T>
struct convert<std::set<T>> : detail::convert_list<std::set<T>, T> {};
template <class T>
struct convert<std::unordered_set<T>> : detail::convert_list<std::unordered_set<T>, T> {};
template <class K, class V>
struct convert<std::map<K, V>> : detail::convert_map<std::map<K, V>, K, V> {};
template <class K, class V>
struct convert<std::unordered_map<K, V>> : detail::convert_map<std::unordered_map<K, V>, K, V> {};
template <class A, class B>
struct convert<std::pair<A, B>> : detail::convert_tuple<std::pair<A, B>, A, B> {};
template <class... E>
struct convert<std::tuple<E...>> : detail::convert_tuple<std::tuple<E...>, E...> {};

template <class T>
struct convert<rest<T>> {
    static constexpr bool variadic = true;
    static std::string spell() { return convert<T>::spell(); }
};

template <class R, class P>
struct convert<std::chrono::duration<R, P>> {
    using length = std::chrono::duration<R, P>;
    static std::string spell() { return "duration"; }
    static length from(const pm_value& value) {
        detail::need(value, PM_DURATION, "std::chrono::duration");
        return std::chrono::duration_cast<length>(std::chrono::seconds(value.as.time.seconds) + std::chrono::nanoseconds(value.as.time.nanos));
    }
    static pm_value into(length value) {
        auto seconds = std::chrono::duration_cast<std::chrono::seconds>(value);
        return pm_duration(seconds.count(), static_cast<std::int32_t>(std::chrono::duration_cast<std::chrono::nanoseconds>(value - seconds).count()));
    }
};

template <class D>
struct convert<std::chrono::time_point<std::chrono::system_clock, D>> {
    using time = std::chrono::time_point<std::chrono::system_clock, D>;
    static std::string spell() { return "timestamp"; }
    static time from(const pm_value& value) {
        detail::need(value, PM_TIMESTAMP, "std::chrono::time_point");
        return time(std::chrono::duration_cast<D>(std::chrono::seconds(value.as.time.seconds) + std::chrono::nanoseconds(value.as.time.nanos)));
    }
    static pm_value into(time value) {
        auto seconds = std::chrono::floor<std::chrono::seconds>(value.time_since_epoch());
        return pm_timestamp(seconds.count(), static_cast<std::int32_t>(std::chrono::duration_cast<std::chrono::nanoseconds>(value.time_since_epoch() - seconds).count()));
    }
};

// A claim's function. Call it on the thread that called the member, before the member returns.
template <class R, class... A>
struct convert<std::function<R(A...)>> {
    static std::string spell() {
        std::string taken;
        ((taken += (taken.empty() ? "" : ", ") + convert<detail::bare<A>>::spell()), ...);
        if constexpr (std::is_void_v<R>) {
            return "function(" + taken + ") -> null";
        } else {
            return "function(" + taken + ") -> " + convert<detail::bare<R>>::spell();
        }
    }
    static std::function<R(A...)> from(const pm_value& value) {
        detail::need(value, PM_FUNCTION, "std::function");
        return [value](A... arguments) -> R { return detail::answer<R>(value, {detail::given(arguments)...}); };
    }
};

template <class T>
struct convert<std::shared_ptr<T>> {
    static std::string spell() { return detail::nullable(convert<std::remove_const_t<T>>::spell()); }
    static std::shared_ptr<T> from(const pm_value& value) { return value.kind == PM_NULL ? nullptr : detail::held<std::remove_const_t<T>>(value); }
    static pm_value into(std::shared_ptr<T> value) { return detail::keep(std::move(value)); }
};

template <class T>
struct convert<std::unique_ptr<T>> {
    static std::string spell() { return detail::nullable(convert<std::remove_const_t<T>>::spell()); }
    static pm_value into(std::unique_ptr<T> value) { return detail::keep(std::shared_ptr<T>(std::move(value))); }
};

// A pointer to an object. One a member returns is borrowed: whatever owns it must outlive the claim.
template <class T>
struct convert<T*, std::enable_if_t<std::is_class_v<T>>> {
    static std::string spell() { return detail::nullable(convert<std::remove_const_t<T>>::spell()); }
    static T* from(const pm_value& value) { return value.kind == PM_NULL ? nullptr : detail::held<std::remove_const_t<T>>(value).get(); }
    static pm_value into(T* value) { return detail::keep(std::shared_ptr<T>(value, [](T*) {})); }
};

namespace detail {

template <class T, class = void>
struct is_optional : std::false_type {};
template <class T>
struct is_optional<T, std::enable_if_t<convert<T>::optional>> : std::true_type {};

template <class T>
struct is_vector : std::false_type {};
template <class... T>
struct is_vector<std::vector<T...>> : std::true_type {};

template <class T>
struct is_std_optional : std::false_type {};
template <class T>
struct is_std_optional<std::optional<T>> : std::true_type {};

template <class T>
struct is_rest : std::false_type {};
template <class T>
struct is_rest<rest<T>> : std::true_type {};

template <class P>
struct rest_argument {
    bare<P> own;
    P pass() {
        if constexpr (std::is_lvalue_reference_v<P>) {
            return own;
        } else {
            return std::move(own);
        }
    }
};

template <class P>
using taken = std::conditional_t<is_rest<bare<P>>::value, rest_argument<P>, argument<P>>;

// A parameter's argument; a rest one takes every argument from its place on.
template <class P>
taken<P> take(const pm_value* arguments, std::size_t count, std::size_t index) {
    if constexpr (is_rest<bare<P>>::value) {
        taken<P> all;
        for (; index < count; index++) {
            using item = typename decltype(all.own.items)::value_type;
            all.own.items.push_back(argument<item>(arguments[index]).pass());
        }
        return all;
    } else {
        (void)count;
        return argument<P>(arguments[index]);
    }
}

using names_list = std::initializer_list<const char*>;

// How C++ writes a parameter's type, by each name it may be declared with: an int and a long are both an int to a claim.
template <class T>
std::vector<std::string> spelled() {
    if constexpr (std::is_same_v<T, std::string>) {
        return {"std::string"};
    } else if constexpr (std::is_same_v<T, const char*>) {
        return {"const char*"};
    } else if constexpr (std::is_integral_v<T>) {
        std::vector<std::string> names{demangled(typeid(T).name())};
        const std::pair<bool, const char*> aliases[] = {
            {std::is_same_v<T, unsigned>, "unsigned"},
            {std::is_same_v<T, std::int8_t>, "std::int8_t"},
            {std::is_same_v<T, std::uint8_t>, "std::uint8_t"},
            {std::is_same_v<T, std::int16_t>, "std::int16_t"},
            {std::is_same_v<T, std::uint16_t>, "std::uint16_t"},
            {std::is_same_v<T, std::int32_t>, "std::int32_t"},
            {std::is_same_v<T, std::uint32_t>, "std::uint32_t"},
            {std::is_same_v<T, std::int64_t>, "std::int64_t"},
            {std::is_same_v<T, std::uint64_t>, "std::uint64_t"},
            {std::is_same_v<T, std::size_t>, "std::size_t"},
            {std::is_same_v<T, std::ptrdiff_t>, "std::ptrdiff_t"},
        };
        for (const auto& [same, alias] : aliases) {
            if (same) {
                names.emplace_back(alias);
            }
        }
        return names;
    } else if constexpr (is_object<T>::value) {
        return {known<T>::of().name};
    } else {
        return {demangled(typeid(T).name())};
    }
}
template <class T, template <class...> class Of, class... Rest>
std::vector<std::string> spelled_in(const std::string& name, const Of<T, Rest...>*) {
    std::vector<std::string> all;
    for (const std::string& item : spelled<T>()) {
        all.push_back(name + "<" + item + ">");
    }
    return all;
}

// The spellings as a signature carries them, " {long|std::int64_t}".
template <class T>
std::string braced() {
    std::vector<std::string> names;
    if constexpr (is_vector<T>::value) {
        names = spelled_in("std::vector", static_cast<const T*>(nullptr));
    } else if constexpr (is_std_optional<T>::value) {
        names = spelled_in("std::optional", static_cast<const T*>(nullptr));
    } else {
        names = spelled<T>();
    }
    std::string all;
    for (std::string name : names) {
        // A lambda's own name has the braces that would end the list.
        std::replace_if(name.begin(), name.end(), [](char letter) { return letter == '{' || letter == '}' || letter == '|'; }, '?');
        all += (all.empty() ? " {" : "|") + name;
    }
    return all + "}";
}

template <class... A>
std::string signature(const std::string& name, const std::string& receiver, names_list names, const std::string& result) {
    if (names.size() != sizeof...(A)) {
        throw std::logic_error(name + " takes " + std::to_string(sizeof...(A)) + ", but " + std::to_string(names.size()) + " are named");
    }
    std::string all = receiver;
    auto next = names.begin();
    ((all += (all.empty() ? "" : ", ") + std::string(is_rest<bare<A>>::value ? "..." : "") + *next++ + (is_optional<bare<A>>::value ? "?" : "") + ": " + convert<bare<A>>::spell() + braced<bare<A>>()), ...);
    return name + "(" + all + ") -> " + result;
}

template <class R>
std::string result() {
    if constexpr (std::is_void_v<R>) {
        return "null";
    } else {
        return convert<bare<R>>::spell();
    }
}

using call = std::function<pm_value(const pm_value*, std::size_t)>;

// Runs a member; what it throws ends the claim's call only once every C++ object here has gone.
inline pm_value run(void* context, const pm_value* arguments, std::size_t count) {
    pm_value fault{};
    try {
        return (*static_cast<call*>(context))(arguments, count);
    } catch (const refused& why) {
        fault = pm_string(why.what());
    } catch (const callback_error& error) {
        fault = error.thrown();
    } catch (const std::exception& error) {
        fault = describe(error.what());
    } catch (...) {
        fault = describe("");
    }
    pm_throw_types(&fault);
}

inline void add(pm_registry* registry, const std::string& signature, call body) {
    pm_function_with(registry, signature.c_str(), run, new call(std::move(body)), [](void* context) { delete static_cast<call*>(context); });
}

// A callable's signature.
template <class F>
struct shape : shape<decltype(&F::operator())> {};

template <class R, class... A>
struct shape<R (*)(A...)> {
    using given = R;
    template <class F, std::size_t... I>
    static void add(pm_registry* registry, const char* name, names_list names, F f, std::index_sequence<I...>) {
        detail::add(registry, signature<A...>(name, "", names, result<R>()), [f = std::move(f)](const pm_value* arguments, std::size_t count) mutable {
            (void)arguments, (void)count;
            [[maybe_unused]] auto values = std::tuple<taken<A>...>(take<A>(arguments, count, I)...);
            return outcome<R>(f, std::get<I>(values).pass()...);
        });
    }
    template <class F>
    static void add(pm_registry* registry, const char* name, names_list names, F f) {
        add(registry, name, names, std::move(f), std::index_sequence_for<A...>());
    }
};
template <class R, class... A>
struct shape<R (*)(A...) noexcept> : shape<R (*)(A...)> {};
template <class C, class R, class... A>
struct shape<R (C::*)(A...)> : shape<R (*)(A...)> {
    template <class T, class F, std::size_t... I>
    static void method(pm_registry* registry, const std::string& name, names_list names, F f, std::index_sequence<I...>) {
        detail::add(registry, signature<A...>(name, "this: " + known<T>::of().name, names, result<R>()), [f](const pm_value* arguments, std::size_t count) {
            (void)count;
            T& object = *held<T>(arguments[0]);
            [[maybe_unused]] auto values = std::tuple<taken<A>...>(take<A>(arguments, count, I + 1)...);
            return outcome<R>([&](auto&&... each) -> decltype(auto) { return (object.*f)(std::forward<decltype(each)>(each)...); }, std::get<I>(values).pass()...);
        });
    }
    template <class T, class F>
    static void method(pm_registry* registry, const std::string& name, names_list names, F f) {
        method<T>(registry, name, names, f, std::index_sequence_for<A...>());
    }
};
template <class C, class R, class... A>
struct shape<R (C::*)(A...) const> : shape<R (C::*)(A...)> {};
template <class C, class R, class... A>
struct shape<R (C::*)(A...) noexcept> : shape<R (C::*)(A...)> {};
template <class C, class R, class... A>
struct shape<R (C::*)(A...) const noexcept> : shape<R (C::*)(A...)> {};

} // namespace detail

// What claims may do with a class.
template <class T>
class type_registry {
public:
    type_registry(pm_registry* registry, const std::string& name) : registry_(registry), known_(detail::known<T>::of()) {
        if (known_.spelled && known_.name != name) {
            throw std::logic_error("register the type " + name + " before a function that names it");
        }
        known_.name = name;
        known_.type.name = known_.name.c_str();
    }

    // Lets claims make one: `Cart("Ana")`.
    template <class... A>
    type_registry& constructor(detail::names_list names) {
        detail::shape<T (*)(A...)>::add(registry_, known_.name.c_str(), names, [](A... arguments) { return T{std::forward<A>(arguments)...}; });
        return *this;
    }

    // Shows a claim a field, or what a method such as a getter gives.
    template <class M>
    type_registry& field(const std::string& name, M member) {
        known_.fields.emplace_back(name, [member](const T& object) { return detail::given(std::invoke(member, object)); });
        return *this;
    }

    // Lets claims call a method: `method("total", {}, &Cart::total)`.
    template <class M>
    type_registry& method(const std::string& name, detail::names_list names, M member) {
        detail::shape<M>::template method<T>(registry_, known_.name + "." + name, names, member);
        return *this;
    }

private:
    pm_registry* registry_;
    detail::known<T>& known_;
};

// The members claims may name.
class registry {
public:
    // Lets claims call a function, a static method or a lambda. A name given twice has two overloads; a std::optional
    // parameter may be left out, and a proofmark::rest one takes every argument left.
    template <class F>
    registry& function(const char* name, detail::names_list names, F f) {
        detail::shape<F>::add(own_.get(), name, names, std::move(f));
        return *this;
    }

    // Lets claims read a constant.
    template <class T>
    registry& value(const char* name, T constant) {
        detail::add(own_.get(), std::string(name) + " -> " + convert<detail::bare<T>>::spell(), [constant](const pm_value*, std::size_t) { return detail::given(constant); });
        return *this;
    }

    // Lets claims name a class; do it before a function that takes or gives one.
    template <class T>
    type_registry<T> type(const std::string& name) {
        return {own_.get(), name};
    }

    // The main of a test program: checks the claims under a path and gives the exit code (see pm_claims).
    int claims(int argc, char** argv, const char* path) { return pm_claims(own_.release(), argc, argv, path); }

    // Answers the engine, for a program that is only a backend.
    int serve() { return pm_serve(own_.release()); }

private:
    struct free {
        void operator()(pm_registry* registry) const { pm_free(registry); }
    };
    std::unique_ptr<pm_registry, free> own_{pm_new_for("C++")};
};

} // namespace proofmark

#endif
