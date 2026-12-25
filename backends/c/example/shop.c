#include <proofmark.h>
#include <stdlib.h>
#include <string.h>

/* The code the claims are about. */

typedef struct cart {
    char owner[32];
    char names[8][32];
    size_t count;
} cart;

static int price(const char *name) { return strcmp(name, "tea") == 0 ? 250 : strcmp(name, "mug") == 0 ? 650 : -1; }

static void cart_add(cart *into, const char *name) { strncpy(into->names[into->count++], name, sizeof into->names[0] - 1); }

/* What the claims call it by: each member's signature, and a function that reads its arguments and gives its value. */

/**
 * What one item costs.
 *
 * ```claims
 * Shop.price
 *     "tea" -- price() --> 250
 *     "hat" -- price() --> throws NotFound
 * ```
 */
static int found(const char *name) {
    int is = price(name);
    if (is < 0) {
        pm_throw("NotFound", name);
    }
    return is;
}

static pm_value shop_price(const pm_value *a, size_t count) {
    (void)count;
    return pm_int(found(pm_to_string(a[0])));
}

static pm_value shop_total(const pm_value *a, size_t count) {
    (void)count;
    int total = 0;
    for (size_t i = 0; i < a[0].as.list.count; i++) {
        pm_value one = pm_int(found(pm_to_string(a[0].as.list.items[i])));
        total += pm_to_int(pm_invoke(a[1], &one, 1));
    }
    return pm_int(total);
}

static pm_value shop_receipt(const pm_value *a, size_t count) {
    (void)count;
    for (size_t i = 0; i < a[0].as.list.count; i++) {
        pm_value name = a[0].as.list.items[i];
        pm_invoke(a[1], (pm_value[]){name, pm_int(found(pm_to_string(name)))}, 2);
    }
    return pm_null();
}

static pm_value cart_fields(const void *object) {
    const cart *c = object;
    pm_value names = pm_list(c->count);
    for (size_t i = 0; i < c->count; i++) {
        names.as.list.items[i] = pm_string(c->names[i]);
    }
    pm_value fields = pm_map(2);
    fields.as.list.items[0] = pm_string("owner");
    fields.as.list.items[1] = pm_string(c->owner);
    fields.as.list.items[2] = pm_string("names");
    fields.as.list.items[3] = names;
    return fields;
}

static const pm_type cart_type = {.name = "Cart", .fields = cart_fields, .destroy = free};

static pm_value new_cart(const pm_value *a, size_t count) {
    cart *made = calloc(1, sizeof *made);
    strncpy(made->owner, pm_to_string(a[0]), sizeof made->owner - 1);
    for (size_t i = 0; count > 1 && i < a[1].as.list.count; i++) {
        cart_add(made, pm_to_string(a[1].as.list.items[i]));
    }
    return pm_object(&cart_type, made);
}

static pm_value add_to_cart(const pm_value *a, size_t count) {
    (void)count;
    cart *made = malloc(sizeof *made);
    *made = *(const cart *)pm_to_object(a[0], &cart_type);
    cart_add(made, pm_to_string(a[1]));
    return pm_object(&cart_type, made);
}

static pm_value cart_total(const pm_value *a, size_t count) {
    (void)count;
    const cart *c = pm_to_object(a[0], &cart_type);
    int total = 0;
    for (size_t i = 0; i < c->count; i++) {
        total += price(c->names[i]);
    }
    return pm_int(total);
}

int main(int argc, char **argv) {
    pm_registry *shop = pm_new();
    pm_function(shop, "Shop.price(name: string) -> int", shop_price);
    pm_function(shop, "Shop.total(names: list(string), discount: function(int) -> int) -> int", shop_total);
    pm_function(shop, "Shop.receipt(names: list(string), line: function(string, int) -> null) -> null", shop_receipt);
    pm_function(shop, "Cart(owner: string) -> Cart", new_cart);
    pm_function(shop, "Cart(owner: string, names: list(string)) -> Cart", new_cart);
    pm_function(shop, "Cart.add(this: Cart, name: string) -> Cart", add_to_cart);
    pm_function(shop, "Cart.total(this: Cart) -> int", cart_total);
    return pm_claims(shop, argc, argv, "../example/shop.claims");
}
