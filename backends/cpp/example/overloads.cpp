// One name for several types: which overload a comment's claims are about.
#include <cstdint>
#include <string>

#include "proofmark.hpp"

/// The bytes an int takes. An int and a long long are both a whole number to a claim, and this one runs what it stands on.
///
/// @code{.claims}
/// 7 -- width() --> 4
/// @endcode
int width(int) { return sizeof(int); }

/// The bytes a 64-bit number takes, whatever its platform calls it.
///
/// @code{.claims}
/// 7 -- width() --> 8
/// @endcode
int width(std::int64_t value) { return sizeof(value); }

/// The letters a text has.
///
/// @code{.claims}
/// "tea" -- width() --> 3
/// @endcode
///
/// A number is another overload's, whatever would run:
///
/// ```claims refuses PM1005
/// 7 -- width() --> 4
/// ```
int width(const std::string& value) { return static_cast<int>(value.size()); }

int main(int argc, char** argv) {
    proofmark::registry overloads;
    overloads.function<int (*)(int)>("width", {"value"}, width)
        .function<int (*)(std::int64_t)>("width", {"value"}, width)
        .function<int (*)(const std::string&)>("width", {"value"}, width);
    return overloads.claims(argc, argv, "example/overloads.cpp");
}
