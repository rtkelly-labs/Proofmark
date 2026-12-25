/* The conformance kit's library in C, as a backend of its own: what backends/conformance claims. */
#define _POSIX_C_SOURCE 200809L

#include <ctype.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#include "proofmark.h"

typedef struct point {
    int64_t x, y;
} point;

typedef struct counter {
    int64_t count;
} counter;

static int64_t add(int64_t a, int64_t b) { return a + b; }

static double scale(double x, double by) { return x * by; }

/* C reports an error in its result: here, false for a division by zero. */
static bool divide(int64_t a, int64_t b, int64_t *quotient) {
    if (b == 0) {
        return false;
    }
    *quotient = a / b;
    return true;
}

static int64_t apply(int64_t x, int64_t (*f)(int64_t)) { return f(x); }

static int64_t combine(int64_t x, int64_t y, int64_t (*f)(int64_t, int64_t)) { return f(x, y); }

static void map(const int64_t *items, size_t count, int64_t (*f)(int64_t), int64_t *made) {
    for (size_t i = 0; i < count; i++) {
        made[i] = f(items[i]);
    }
}

static int64_t increment(counter *c) { return ++c->count; }

static pm_value single_field(const char *name, int64_t value) {
    pm_value fields = pm_map(1);
    fields.as.list.items[0] = pm_string(name);
    fields.as.list.items[1] = pm_int(value);
    return fields;
}

static pm_value point_fields(const void *object) {
    const point *p = object;
    pm_value fields = pm_map(2);
    fields.as.list.items[0] = pm_string("x");
    fields.as.list.items[1] = pm_int(p->x);
    fields.as.list.items[2] = pm_string("y");
    fields.as.list.items[3] = pm_int(p->y);
    return fields;
}

static pm_value counter_fields(const void *object) { return single_field("count", ((const counter *)object)->count); }

static const pm_type point_type = {.name = "Point", .fields = point_fields, .destroy = free};
static const pm_type counter_type = {.name = "Counter", .fields = counter_fields, .destroy = free};

static pm_value new_point(int64_t x, int64_t y) {
    point *made = malloc(sizeof *made);
    *made = (point){x, y};
    return pm_object(&point_type, made);
}

static pm_value call_version(const pm_value *a, size_t count) {
    (void)a, (void)count;
    return pm_string("1.0");
}

static pm_value call_echo(const pm_value *a, size_t count) {
    (void)count;
    return a[0];
}

static pm_value call_add(const pm_value *a, size_t count) {
    (void)count;
    return pm_int(add(pm_to_int64(a[0]), pm_to_int64(a[1])));
}

static pm_value call_scale(const pm_value *a, size_t count) {
    (void)count;
    return pm_double(scale(pm_to_double(a[0]), a[1].kind == PM_ABSENT ? 2.0 : pm_to_double(a[1])));
}

static pm_value call_join(const pm_value *a, size_t count) {
    char joined[256] = "";
    for (size_t i = 1; i < count; i++) {
        snprintf(joined + strlen(joined), sizeof joined - strlen(joined), "%s%s", i > 1 ? pm_to_string(a[0]) : "", pm_to_string(a[i]));
    }
    return pm_string(joined);
}

static pm_value call_describe_int(const pm_value *a, size_t count) {
    (void)a, (void)count;
    return pm_string("int");
}

static pm_value call_describe_string(const pm_value *a, size_t count) {
    (void)a, (void)count;
    return pm_string("string");
}

static pm_value call_divide(const pm_value *a, size_t count) {
    (void)count;
    int64_t quotient;
    if (!divide(pm_to_int64(a[0]), pm_to_int64(a[1]), &quotient)) {
        pm_throw("DivideByZero", "divided by zero");
    }
    return pm_int(quotient);
}

static pm_value call_split(const pm_value *a, size_t count) {
    (void)count;
    const char *text = pm_to_string(a[0]), *separator = a[1].kind == PM_ABSENT ? "," : pm_to_string(a[1]);
    size_t parts = 1;
    for (const char *at = text; (at = strstr(at, separator)) != NULL; at += strlen(separator)) {
        parts++;
    }
    pm_value list = pm_list(parts);
    for (size_t i = 0; i < parts; i++) {
        const char *end = strstr(text, separator);
        list.as.list.items[i] = pm_string_of(text, end == NULL ? strlen(text) : (size_t)(end - text));
        text = end == NULL ? text : end + strlen(separator);
    }
    return list;
}

static pm_value call_tally(const pm_value *a, size_t count) {
    (void)count;
    pm_value counts = pm_map(a[0].as.list.count);
    size_t distinct = 0;
    for (size_t i = 0; i < a[0].as.list.count; i++) {
        size_t at = 0;
        while (at < distinct && strcmp(pm_to_string(counts.as.list.items[2 * at]), pm_to_string(a[0].as.list.items[i])) != 0) {
            at++;
        }
        if (at == distinct) {
            counts.as.list.items[2 * distinct++] = a[0].as.list.items[i];
            counts.as.list.items[2 * at + 1] = pm_int(0);
        }
        counts.as.list.items[2 * at + 1].as.integer++;
    }
    counts.as.list.count = distinct;
    return counts;
}

/* The second argument of whichever call is running, as the function pointer C takes. */
static int64_t second(int64_t item) {
    pm_value given = pm_int(item);
    return pm_to_int64(pm_invoke(pm_argument(1), &given, 1));
}

static pm_value call_apply(const pm_value *a, size_t count) {
    (void)count;
    return pm_int(apply(pm_to_int64(a[0]), second));
}

static int64_t third(int64_t x, int64_t y) {
    pm_value given[] = {pm_int(x), pm_int(y)};
    return pm_to_int64(pm_invoke(pm_argument(2), given, 2));
}

static pm_value call_combine(const pm_value *a, size_t count) {
    (void)count;
    return pm_int(combine(pm_to_int64(a[0]), pm_to_int64(a[1]), third));
}

static pm_value call_map(const pm_value *a, size_t count) {
    (void)count;
    size_t length = a[0].as.list.count;
    int64_t *made = pm_allocate(length * sizeof *made);
    map(pm_to_int64s(a[0]), length, second, made);
    pm_value list = pm_list(length);
    for (size_t i = 0; i < length; i++) {
        list.as.list.items[i] = pm_int(made[i]);
    }
    return list;
}

static pm_value call_each(const pm_value *a, size_t count) {
    (void)count;
    for (size_t i = 0; i < a[0].as.list.count; i++) {
        pm_invoke(a[1], &a[0].as.list.items[i], 1);
    }
    return pm_null();
}

static pm_value call_or_else(const pm_value *a, size_t count) {
    (void)count;
    return a[0].kind == PM_NULL ? pm_invoke(a[1], NULL, 0) : a[0];
}

static pm_value call_shout(const pm_value *a, size_t count) {
    (void)count;
    const char *text = pm_to_string(a[0]);
    printf("%s\n%s", text, text);
    char *loud = pm_allocate(strlen(text) + 1);
    for (size_t i = 0; text[i] != '\0'; i++) {
        loud[i] = (char)toupper((unsigned char)text[i]);
    }
    return pm_string(loud);
}

static pm_value call_exit(const pm_value *a, size_t count) {
    (void)count;
    exit(pm_to_int(a[0]));
}

static pm_value call_sleep(const pm_value *a, size_t count) {
    (void)count;
    int64_t milliseconds = pm_to_int64(a[0]);
    nanosleep(&(struct timespec){.tv_sec = milliseconds / 1000, .tv_nsec = milliseconds % 1000 * 1000000}, NULL);
    return a[0];
}

static pm_value call_point(const pm_value *a, size_t count) {
    (void)count;
    return new_point(pm_to_int64(a[0]), pm_to_int64(a[1]));
}

static pm_value call_translate(const pm_value *a, size_t count) {
    (void)count;
    const point *p = pm_to_object(a[0], &point_type);
    return new_point(p->x + pm_to_int64(a[1]), p->y + pm_to_int64(a[2]));
}

static pm_value call_counter(const pm_value *a, size_t count) {
    (void)count;
    counter *made = malloc(sizeof *made);
    made->count = pm_to_int64(a[0]);
    return pm_object(&counter_type, made);
}

static pm_value call_increment(const pm_value *a, size_t count) {
    (void)count;
    return pm_int(increment(pm_to_object(a[0], &counter_type)));
}

int main(void) {
    pm_registry *kit = pm_new();
    pm_function(kit, "Kit.version -> string", call_version);
    pm_function(kit, "Kit.echo(value: dyn) -> dyn", call_echo);
    pm_function(kit, "Kit.add(a: int, b: int) -> int", call_add);
    pm_function(kit, "Kit.scale(x: double, by?: double) -> double", call_scale);
    pm_function(kit, "Kit.join(separator: string, ...parts: string) -> string", call_join);
    pm_function(kit, "Kit.describe(value: int) -> string", call_describe_int);
    pm_function(kit, "Kit.describe(value: string) -> string", call_describe_string);
    pm_function(kit, "Kit.divide(a: int, b: int) -> int", call_divide);
    pm_function(kit, "Kit.split(text: string, separator?: string) -> list(string)", call_split);
    pm_function(kit, "Kit.tally(words: list(string)) -> map(string, int)", call_tally);
    pm_function(kit, "Kit.apply(x: int, f: function(int) -> int) -> int", call_apply);
    pm_function(kit, "Kit.combine(x: int, y: int, f: function(int, int) -> int) -> int", call_combine);
    pm_function(kit, "Kit.map(items: list(int), f: function(int) -> int) -> list(int)", call_map);
    pm_function(kit, "Kit.each(items: list(int), visit: function(int) -> null)", call_each);
    pm_function(kit, "Kit.orElse(value: int?, fallback: function() -> int) -> int", call_or_else);
    pm_function(kit, "Kit.shout(text: string) -> string", call_shout);
    pm_function(kit, "Kit.exit(code: int)", call_exit);
    pm_function(kit, "Kit.sleep(milliseconds: int) -> int", call_sleep);
    pm_function(kit, "Point(x: int, y: int) -> Point", call_point);
    pm_function(kit, "Point.translate(this: Point, dx: int, dy: int) -> Point", call_translate);
    pm_function(kit, "Counter(count: int) -> Counter", call_counter);
    pm_function(kit, "Counter.increment(this: Counter) -> int", call_increment);
    return pm_serve(kit);
}
