#include <cctype>
#include <functional>
#include <proofmark.hpp>
#include <stdexcept>
#include <string>
#include <vector>

// A tour of claims in C++: every claim in these comments is run.

/// A title as a link has it.
///
/// @code{.claims}
/// "Hello, World" -- slug() --> "hello-world"
/// "  two   words  " -- slug() --> "two-words"
/// "" -- slug() --> ""
/// @endcode
static std::string slug(const std::string& title) {
    std::string made;
    bool apart = false;
    for (const unsigned char c : title) {
        if (std::isalnum(c) == 0) {
            apart = !made.empty();
            continue;
        }
        made += apart ? "-" : "";
        made += static_cast<char>(std::tolower(c));
        apart = false;
    }
    return made;
}

struct NoShares : std::runtime_error {
    NoShares() : std::runtime_error("no shares") {}
};

/// Shares an amount out; the first shares take what is left over.
///
/// @code{.claims}
/// (bill = 100)
/// bill, 4 -- share() --> [25, 25, 25, 25]
/// bill, 3 -- share() --> [34, _, 33]
/// bill, 3 -- share().size() --> 3
/// bill, 0 -- share() --> throws NoShares
/// cents: 11, ways: 4 -- share() -->
///     [3, 3, 3, 2]
/// @endcode
static std::vector<int> share(int cents, int ways) {
    if (ways < 1) {
        throw NoShares();
    }
    std::vector<int> shares;
    for (int i = 0; i < ways; i++) {
        shares.push_back(cents / ways + (i < cents % ways ? 1 : 0));
    }
    return shares;
}

struct GaveUp : std::runtime_error {
    GaveUp() : std::runtime_error("gave up") {}
};

/// Sends until it works, and gives the attempt that did.
///
/// @code{.claims}
/// 3 -- retry(attempt => true) --> 1
/// 3 -- retry(attempt => attempt == 2) --> 2
/// 3 -- retry(attempt => false) --> throws GaveUp
/// @endcode
static int retry(int times, const std::function<bool(int)>& send) {
    for (int attempt = 1; attempt <= times; attempt++) {
        if (send(attempt)) {
            return attempt;
        }
    }
    throw GaveUp();
}

/// Sends to each name. The claims define `send` nowhere, so it stands in and records its calls.
///
/// @code{.claims}
/// ["ada", "bob"] -- notify(send) --> send("bob") runs
/// [] -- notify(send) --> runs    (send not called)
/// @endcode
static void notify(const std::vector<std::string>& names, const std::function<void(std::string)>& send) {
    for (const auto& name : names) {
        send(name);
    }
}

struct Overdrawn : std::runtime_error {
    Overdrawn() : std::runtime_error("overdrawn") {}
};

struct Account {
    std::string owner;
    int balance;

    /// The account with less in it.
    ///
    /// @code{.claims}
    /// (ada = Account("ada", 100))
    /// ada -- withdraw(30) --> Account("ada", 70)
    /// ada -- withdraw(30).withdraw(70).balance --> 0
    /// ada -- withdraw(101) --> throws Overdrawn
    /// @endcode
    ///
    /// It gives a new account, so this does not hold:
    ///
    /// ```claims fails
    /// (ada = Account("ada", 100))
    /// ada -- withdraw(30) --> ada
    /// ```
    Account withdraw(int amount) const {
        return amount > balance ? throw Overdrawn() : Account{owner, balance - amount};
    }
};

int main(int argc, char** argv) {
    proofmark::registry tour;
    tour.type<Account>("Account").field("owner", &Account::owner).field("balance", &Account::balance).method("withdraw", {"amount"}, &Account::withdraw);
    tour.function("Account", {"owner", "balance"}, [](std::string owner, int balance) { return Account{owner, balance}; })
        .function("slug", {"title"}, slug)
        .function("share", {"cents", "ways"}, share)
        .function("retry", {"times", "send"}, retry)
        .function("notify", {"names", "send"}, notify);
    return tour.claims(argc, argv, "example/tour.cpp");
}
