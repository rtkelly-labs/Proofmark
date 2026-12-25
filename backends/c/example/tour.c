#include <ctype.h>
#include <proofmark.h>
#include <stdlib.h>
#include <string.h>

/* A tour of claims in C: every claim in these comments is run. C has no lists, exceptions or closures of its own, so each
 * function here is written on Proofmark's values; example/shop.c wraps plain C instead. */

/**
 * A title as a link has it.
 *
 * @code{.claims}
 * "Hello, World" -- slug() --> "hello-world"
 * "  two   words  " -- slug() --> "two-words"
 * "" -- slug() --> ""
 * @endcode
 */
static pm_value slug(const pm_value *a, size_t count) {
    (void)count;
    char made[128];
    size_t length = 0;
    for (const char *c = pm_to_string(a[0]); *c != '\0' && length + 1 < sizeof made; c++) {
        if (isalnum((unsigned char)*c)) {
            made[length++] = (char)tolower((unsigned char)*c);
        } else if (length > 0 && made[length - 1] != '-') {
            made[length++] = '-';
        }
    }
    length -= length > 0 && made[length - 1] == '-';
    made[length] = '\0';
    return pm_string(made);
}

/**
 * Shares an amount out; the first shares take what is left over.
 *
 * @code{.claims}
 * (bill = 100)
 * bill, 4 -- share() --> [25, 25, 25, 25]
 * bill, 3 -- share() --> [34, _, 33]
 * bill, 3 -- share().size() --> 3
 * bill, 0 -- share() --> throws NoShares
 * cents: 11, ways: 4 -- share() -->
 *     [3, 3, 3, 2]
 * @endcode
 */
static pm_value share(const pm_value *a, size_t count) {
    (void)count;
    long long cents = pm_to_int(a[0]);
    long long ways = pm_to_int(a[1]);
    if (ways < 1) {
        pm_throw("NoShares", "no shares");
    }
    pm_value shares = pm_list((size_t)ways);
    for (long long i = 0; i < ways; i++) {
        shares.as.list.items[i] = pm_int(cents / ways + (i < cents % ways));
    }
    return shares;
}

/**
 * Sends until it works, and gives the attempt that did.
 *
 * @code{.claims}
 * 3 -- retry(attempt => true) --> 1
 * 3 -- retry(attempt => attempt == 2) --> 2
 * 3 -- retry(attempt => false) --> throws GaveUp
 * @endcode
 */
static pm_value retry(const pm_value *a, size_t count) {
    (void)count;
    for (long long attempt = 1; attempt <= pm_to_int(a[0]); attempt++) {
        pm_value sent = pm_int(attempt);
        if (pm_to_bool(pm_invoke(a[1], &sent, 1))) {
            return sent;
        }
    }
    pm_throw("GaveUp", "gave up");
}

/**
 * Sends to each name. The claims define `send` nowhere, so it stands in and records its calls.
 *
 * @code{.claims}
 * ["ada", "bob"] -- notify(send) --> send("bob") runs
 * [] -- notify(send) --> runs    (send not called)
 * @endcode
 */
static pm_value notify(const pm_value *a, size_t count) {
    (void)count;
    for (size_t i = 0; i < a[0].as.list.count; i++) {
        pm_invoke(a[1], &a[0].as.list.items[i], 1);
    }
    return pm_null();
}

typedef struct account {
    char owner[32];
    long long balance;
} account;

static pm_value account_fields(const void *object) {
    const account *held = object;
    pm_value fields = pm_map(2);
    fields.as.list.items[0] = pm_string("owner");
    fields.as.list.items[1] = pm_string(held->owner);
    fields.as.list.items[2] = pm_string("balance");
    fields.as.list.items[3] = pm_int(held->balance);
    return fields;
}

static const pm_type account_type = {.name = "Account", .fields = account_fields, .destroy = free};

static pm_value open_account(const pm_value *a, size_t count) {
    (void)count;
    account *made = calloc(1, sizeof *made);
    strncpy(made->owner, pm_to_string(a[0]), sizeof made->owner - 1);
    made->balance = pm_to_int(a[1]);
    return pm_object(&account_type, made);
}

/**
 * The account with less in it.
 *
 * @code{.claims}
 * (ada = Account("ada", 100))
 * ada -- withdraw(30) --> Account("ada", 70)
 * ada -- withdraw(30).withdraw(70).balance --> 0
 * ada -- withdraw(101) --> throws Overdrawn
 * @endcode
 *
 * It gives a new account, so this does not hold:
 *
 * ```claims fails
 * (ada = Account("ada", 100))
 * ada -- withdraw(30) --> ada
 * ```
 */
static pm_value withdraw(const pm_value *a, size_t count) {
    (void)count;
    const account *held = pm_to_object(a[0], &account_type);
    if (pm_to_int(a[1]) > held->balance) {
        pm_throw("Overdrawn", held->owner);
    }
    account *made = malloc(sizeof *made);
    *made = *held;
    made->balance -= pm_to_int(a[1]);
    return pm_object(&account_type, made);
}

int main(int argc, char **argv) {
    pm_registry *tour = pm_new();
    pm_function(tour, "slug(title: string) -> string", slug);
    pm_function(tour, "share(cents: int, ways: int) -> list(int)", share);
    pm_function(tour, "retry(times: int, send: function(int) -> bool) -> int", retry);
    pm_function(tour, "notify(names: list(string), send: function(string) -> null) -> null", notify);
    pm_function(tour, "Account(owner: string, balance: int) -> Account", open_account);
    pm_function(tour, "Account.withdraw(this: Account, amount: int) -> Account", withdraw);
    return pm_claims(tour, argc, argv, "example/tour.c");
}
