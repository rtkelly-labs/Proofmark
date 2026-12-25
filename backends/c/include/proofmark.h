/*
 * Runs Proofmark claims against C. C keeps no list of its functions, so a test program names the ones its claims are
 * about, each with its signature and a function that unpacks the arguments:
 *
 *     static pm_value call_add(const pm_value *a, size_t count) {
 *         return pm_int(add(pm_to_int(a[0]), pm_to_int(a[1])));
 *     }
 *
 *     int main(int argc, char **argv) {
 *         pm_registry *calc = pm_new();
 *         pm_function(calc, "Calc.add(a: int, b: int) -> int", call_add);
 *         return pm_claims(calc, argc, argv, "claims");
 *     }
 *
 * docs/18-backends.md describes the types a signature may use and how each value crosses. It needs a POSIX system.
 */
#ifndef PROOFMARK_H
#define PROOFMARK_H

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#define PM_NORETURN [[noreturn]]
#else
#define PM_NORETURN _Noreturn
#endif

typedef enum pm_kind {
    PM_NULL,
    PM_BOOL,
    PM_INT,
    PM_UINT,
    PM_DOUBLE,
    PM_STRING,
    PM_BYTES,
    PM_LIST,
    PM_MAP,
    PM_TIMESTAMP,
    PM_DURATION,
    PM_FUNCTION,
    PM_OBJECT,
    /* An optional argument the claim left out. */
    PM_ABSENT
} pm_kind;

typedef struct pm_type pm_type;
typedef struct pm_value pm_value;

/* A value a claim can hold. What it points to lasts until the claim ends, and nothing in it is freed by its user. */
struct pm_value {
    pm_kind kind;
    union {
        bool truth;
        int64_t integer;
        uint64_t natural;
        double number;
        /* PM_STRING, PM_BYTES and PM_FUNCTION; text also ends with a zero byte. */
        struct {
            const char *data;
            size_t length;
        } text;
        /* PM_LIST; and PM_MAP, whose items are each entry's key then its value, so it has 2 * count of them. */
        struct {
            pm_value *items;
            size_t count;
        } list;
        /* PM_TIMESTAMP, since 1970, and PM_DURATION; both parts of a negative duration are negative. */
        struct {
            int64_t seconds;
            int32_t nanos;
        } time;
        struct {
            const pm_type *type;
            void *pointer;
        } object;
    } as;
};

/* A type whose objects stay in this process. Every function may be null. */
struct pm_type {
    /* The name claims call it by. */
    const char *name;
    /* Its fields as an outcome reads them: a pm_map. */
    pm_value (*fields)(const void *object);
    /* Whether two objects are equal; without it, two are when their fields are. */
    bool (*equal)(const void *left, const void *right);
    /* Frees an object when the claim that made it ends. */
    void (*destroy)(void *object);
};

/* Calls a member with its arguments in the signature's order; one left out is PM_ABSENT, a variadic one's come last. */
typedef pm_value (*pm_thunk)(const pm_value *arguments, size_t count);

typedef struct pm_registry pm_registry;

/* Names the members claims may use. A signature is written "Kit.scale(x: double, by?: double) -> double": `?` marks a
 * parameter a claim may leave out, `...` before a last one makes it variadic, and a name given twice has two overloads.
 * "Kit.width(x: int {long|int64_t}) -> string" also says how C writes the type, which tells it from another int's overload.
 * One that can't be read ends the program with a message. */
pm_registry *pm_new(void);
void pm_free(pm_registry *registry);
void pm_function(pm_registry *registry, const char *signature, pm_thunk thunk);

/* The main of a test program: checks the claims under a path, prints each that doesn't hold, and gives the exit code.
 * The engine starts this program again as its backend; PROOFMARK names the engine when it is not on the path. */
int pm_claims(pm_registry *registry, int argc, char **argv, const char *path);

/* Answers the engine on standard input and output until it closes them, for a program that is only a backend. */
int pm_serve(pm_registry *registry);

/* Values for results and for what a claim's function is given. */
pm_value pm_null(void);
pm_value pm_bool(bool value);
pm_value pm_int(int64_t value);
pm_value pm_uint(uint64_t value);
pm_value pm_double(double value);
/* Copies the text; bytes that are not UTF-8 cross as PM_BYTES, and a null pointer as null. */
pm_value pm_string(const char *text);
pm_value pm_string_of(const char *text, size_t length);
pm_value pm_bytes(const void *bytes, size_t length);
pm_value pm_timestamp(int64_t seconds, int32_t nanos);
pm_value pm_duration(int64_t seconds, int32_t nanos);
/* A list or a map of nulls to fill by index: for a map, items[2 * i] is a key and items[2 * i + 1] its value. */
pm_value pm_list(size_t count);
pm_value pm_map(size_t count);
/* Memory, zeroed, that lasts until the claim ends. */
void *pm_allocate(size_t size);
/* Keeps an object until the claim ends, then destroys it; a null pointer is null. */
pm_value pm_object(const pm_type *type, void *object);

/* Arguments as C types. One that does not fit, such as 300 for an int8_t's range, refuses the claim. */
bool pm_to_bool(pm_value value);
int pm_to_int(pm_value value);
int64_t pm_to_int64(pm_value value);
uint64_t pm_to_uint64(pm_value value);
double pm_to_double(pm_value value);
/* Text that ends at its first zero byte; one inside it refuses the claim. Null gives a null pointer. */
const char *pm_to_string(pm_value value);
void *pm_to_object(pm_value value, const pm_type *type);
/* A list's numbers as an array that lasts until the claim ends. */
int64_t *pm_to_int64s(pm_value value);
double *pm_to_doubles(pm_value value);

/* An argument of the call that is running. C's function pointers carry no context, so one that stands for a claim's
 * function finds it here:
 *
 *     static int visit(int item) { pm_value given = pm_int(item); return pm_to_int(pm_invoke(pm_argument(1), &given, 1)); }
 */
pm_value pm_argument(size_t index);

/* Calls a function the claim passed. If it throws, so does the call that is running, and this doesn't return. */
pm_value pm_invoke(pm_value function, const pm_value *arguments, size_t count);

/* Ends the call that is running with an error a claim's `throws` names, or because a value can't cross. What the code
 * under test holds is not released, as with longjmp. */
PM_NORETURN void pm_throw(const char *type, const char *message);
PM_NORETURN void pm_refuse(const char *format, ...);

/* What proofmark.hpp is built on: calls that carry a context, and failures given back rather than jumped with. */
typedef pm_value (*pm_context_thunk)(void *context, const pm_value *arguments, size_t count);
void pm_function_with(pm_registry *registry, const char *signature, pm_context_thunk thunk, void *context, void (*destroy)(void *context));
pm_registry *pm_new_for(const char *language);
/* PM_NULL when it gave *result; PM_LIST when it threw *result, a list of its types then its message; PM_STRING when the
 * claim is refused, with *result saying why. */
pm_kind pm_try_invoke(pm_value function, const pm_value *arguments, size_t count, pm_value *result);
PM_NORETURN void pm_throw_types(const pm_value *thrown);

#ifdef __cplusplus
}
#endif

#endif
