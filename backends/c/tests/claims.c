/* The backend's own claims, run as a user's test program runs theirs. */
#include <stdlib.h>
#include <string.h>

#include "proofmark.h"

typedef struct cart {
    int count;
} cart;

static int price(const char *name) { return name != NULL && strcmp(name, "tea") == 0 ? 250 : -1; }

static double mean(const double *items, size_t count) {
    double total = 0;
    for (size_t i = 0; i < count; i++) {
        total += items[i];
    }
    return total / (double)count;
}

static pm_value cart_fields(const void *object) {
    pm_value fields = pm_map(1);
    fields.as.list.items[0] = pm_string("count");
    fields.as.list.items[1] = pm_int(((const cart *)object)->count);
    return fields;
}

static const pm_type cart_type = {.name = "Cart", .fields = cart_fields, .destroy = free};

static pm_value call_price(const pm_value *a, size_t count) {
    (void)count;
    int found = price(pm_to_string(a[0]));
    if (found < 0) {
        pm_throw("NotFound", "no such item");
    }
    return pm_int(found);
}

static pm_value call_narrow(const pm_value *a, size_t count) {
    (void)count;
    return pm_int(pm_to_int(a[0]));
}

static pm_value call_mean(const pm_value *a, size_t count) {
    (void)count;
    return pm_double(mean(pm_to_doubles(a[0]), a[0].as.list.count));
}

static pm_value call_later(const pm_value *a, size_t count) {
    (void)count;
    int64_t nanos = (int64_t)a[0].as.time.nanos + a[1].as.time.nanos, seconds = a[0].as.time.seconds + a[1].as.time.seconds;
    return pm_timestamp(seconds + nanos / 1000000000, (int32_t)(nanos % 1000000000));
}

static pm_value call_latin(const pm_value *a, size_t count) {
    (void)a, (void)count;
    return pm_string("caf\xe9");
}

static int compare(const void *left, const void *right) {
    pm_value given[] = {pm_int(*(const int64_t *)left), pm_int(*(const int64_t *)right)};
    return pm_to_int(pm_invoke(pm_argument(1), given, 2));
}

static pm_value call_sort(const pm_value *a, size_t count) {
    (void)count;
    size_t length = a[0].as.list.count;
    int64_t *items = pm_to_int64s(a[0]);
    qsort(items, length, sizeof *items, compare);
    pm_value list = pm_list(length);
    for (size_t i = 0; i < length; i++) {
        list.as.list.items[i] = pm_int(items[i]);
    }
    return list;
}

static pm_value call_cart(const pm_value *a, size_t count) {
    (void)a, (void)count;
    return pm_object(&cart_type, calloc(1, sizeof(cart)));
}

static pm_value call_add(const pm_value *a, size_t count) {
    (void)count;
    cart *c = pm_to_object(a[0], &cart_type);
    return pm_int(c->count += pm_to_int(a[1]));
}

static pm_value call_width32(const pm_value *a, size_t count) {
    (void)a, (void)count;
    return pm_int(32);
}

static pm_value call_width64(const pm_value *a, size_t count) {
    (void)a, (void)count;
    return pm_int(64);
}

int main(int argc, char **argv) {
    pm_registry *shop = pm_new();
    pm_function(shop, "Shop.price(name: string?) -> int", call_price);
    pm_function(shop, "Shop.narrow(n: int) -> int", call_narrow);
    pm_function(shop, "Shop.mean(items: list(double)) -> double", call_mean);
    pm_function(shop, "Shop.later(time: timestamp, by: duration) -> timestamp", call_later);
    pm_function(shop, "Shop.latin -> bytes", call_latin);
    pm_function(shop, "Shop.sort(items: list(int), order: function(int, int) -> int) -> list(int)", call_sort);
    pm_function(shop, "Shop.width(value: int {int|int32_t}) -> int", call_width32);
    pm_function(shop, "Shop.width(value: int {int64_t}) -> int", call_width64);
    pm_function(shop, "Cart() -> Cart", call_cart);
    pm_function(shop, "Cart.add(this: Cart, count: int) -> int", call_add);
    return pm_claims(shop, argc, argv, "shop.claims");
}
