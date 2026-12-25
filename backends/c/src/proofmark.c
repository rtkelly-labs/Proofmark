/* The C backend: answers the engine's requests over a registry's members (docs/18-backends.md). */
#define _POSIX_C_SOURCE 200809L
#define _DEFAULT_SOURCE

#include "proofmark.h"

#include <errno.h>
#include <fcntl.h>
#include <inttypes.h>
#include <math.h>
#include <setjmp.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <unistd.h>

#define RECORD "\x1e"
#define VARIABLE "PROOFMARK_BACKEND"

typedef struct buffer {
    char *data;
    size_t length, room;
} buffer;

/* One overload of a member; its parameters and result are kept as the JSON that describes them. */
typedef struct member {
    char *name;
    char *json;
    pm_thunk thunk;
    pm_context_thunk with;
    void *context;
    void (*destroy)(void *context);
} member;

struct pm_registry {
    member *members;
    size_t count;
    const char *language;
};

/* Memory that lasts until the claim ends. */
typedef struct block {
    struct block *next;
    max_align_t data[];
} block;

typedef struct frame {
    jmp_buf back;
    const pm_value *arguments;
    size_t count;
    struct frame *outer;
    pm_value fault;
} frame;

/* The one backend of this process: a function pointer the code under test calls has no other way to find it. */
static struct {
    pm_registry *registry;
    FILE *input;
    int output;
    char *line;
    size_t room;
    block *blocks;
    pm_value *held;
    size_t held_count;
    size_t first;
    frame *running;
} backend;

PM_NORETURN static void fail(const char *format, ...) {
    va_list arguments;
    va_start(arguments, format);
    fputs("proofmark: ", stderr);
    vfprintf(stderr, format, arguments);
    fputc('\n', stderr);
    va_end(arguments);
    exit(2);
}

static void *grow(void *memory, size_t size) {
    void *grown = realloc(memory, size);
    if (grown == NULL) {
        fail("out of memory");
    }
    return grown;
}

static char *copy(const char *text, size_t length) {
    char *made = grow(NULL, length + 1);
    memcpy(made, text, length);
    made[length] = '\0';
    return made;
}

void *pm_allocate(size_t size) {
    block *made = grow(NULL, sizeof(block) + size);
    memset(made, 0, sizeof(block) + size);
    made->next = backend.blocks;
    backend.blocks = made;
    return made->data;
}

/* ---- text out ---- */

static void append(buffer *out, const char *text, size_t length) {
    if (out->length + length + 1 > out->room) {
        out->room = (out->length + length + 1) * 2;
        out->data = grow(out->data, out->room);
    }
    memcpy(out->data + out->length, text, length);
    out->length += length;
    out->data[out->length] = '\0';
}

static void put(buffer *out, const char *text) { append(out, text, strlen(text)); }

static void quote(buffer *out, const char *text, size_t length) {
    put(out, "\"");
    for (size_t i = 0; i < length; i++) {
        unsigned char next = (unsigned char)text[i];
        if (next < ' ') {
            char escape[8];
            snprintf(escape, sizeof escape, "\\u%04x", next);
            put(out, escape);
        } else {
            if (next == '"' || next == '\\') {
                put(out, "\\");
            }
            append(out, text + i, 1);
        }
    }
    put(out, "\"");
}

static const char letters[] = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

static void base64(buffer *out, const char *bytes, size_t length) {
    for (size_t i = 0; i < length; i += 3) {
        size_t left = length - i < 3 ? length - i : 3;
        uint32_t word = 0;
        for (size_t j = 0; j < 3; j++) {
            word = word << 8 | (j < left ? (unsigned char)bytes[i + j] : 0U);
        }
        for (size_t j = 0; j < 4; j++) {
            append(out, j <= left ? &letters[word >> (18 - 6 * j) & 63] : "=", 1);
        }
    }
}

static void tagged(buffer *out, const char *tag, const char *body) {
    put(out, "{\"");
    put(out, tag);
    put(out, "\":\"");
    put(out, body);
    put(out, "\"}");
}

static void encode(buffer *out, pm_value value);

static void encode_object(buffer *out, pm_value value) {
    backend.held = grow(backend.held, (backend.held_count + 1) * sizeof(pm_value));
    backend.held[backend.held_count++] = value;
    char id[32];
    /* Ids go on past a claim, so one kept too long names nothing. */
    snprintf(id, sizeof id, "o%zu", backend.first + backend.held_count - 1);
    put(out, "{\"object\":\"");
    put(out, id);
    put(out, "\",\"type\":");
    quote(out, value.as.object.type->name, strlen(value.as.object.type->name));
    if (value.as.object.type->fields != NULL) {
        pm_value fields = value.as.object.type->fields(value.as.object.pointer);
        if (fields.kind == PM_MAP && fields.as.list.count > 0) {
            put(out, ",\"view\":");
            encode(out, fields);
        }
    }
    put(out, "}");
}

static void encode(buffer *out, pm_value value) {
    char text[64];
    switch (value.kind) {
    case PM_NULL:
    case PM_ABSENT:
        put(out, "null");
        break;
    case PM_BOOL:
        put(out, value.as.truth ? "true" : "false");
        break;
    case PM_INT:
        snprintf(text, sizeof text, "%" PRId64, value.as.integer);
        tagged(out, "int", text);
        break;
    case PM_UINT:
        snprintf(text, sizeof text, "%" PRIu64, value.as.natural);
        tagged(out, "uint", text);
        break;
    case PM_DOUBLE:
        if (isnan(value.as.number)) {
            strcpy(text, "NaN");
        } else if (isinf(value.as.number)) {
            strcpy(text, value.as.number > 0 ? "Infinity" : "-Infinity");
        } else {
            snprintf(text, sizeof text, "%.17g", value.as.number);
        }
        tagged(out, "double", text);
        break;
    case PM_STRING:
        quote(out, value.as.text.data, value.as.text.length);
        break;
    case PM_BYTES:
        put(out, "{\"bytes\":\"");
        base64(out, value.as.text.data, value.as.text.length);
        put(out, "\"}");
        break;
    case PM_LIST:
        put(out, "[");
        for (size_t i = 0; i < value.as.list.count; i++) {
            put(out, i > 0 ? "," : "");
            encode(out, value.as.list.items[i]);
        }
        put(out, "]");
        break;
    case PM_MAP:
        put(out, "{\"map\":[");
        for (size_t i = 0; i < value.as.list.count; i++) {
            put(out, i > 0 ? ",[" : "[");
            encode(out, value.as.list.items[2 * i]);
            put(out, ",");
            encode(out, value.as.list.items[2 * i + 1]);
            put(out, "]");
        }
        put(out, "]}");
        break;
    case PM_TIMESTAMP: {
        time_t seconds = (time_t)value.as.time.seconds;
        struct tm date;
        if (gmtime_r(&seconds, &date) == NULL || date.tm_year < 1 - 1900 || date.tm_year > 9999 - 1900) {
            pm_refuse("a time outside the years 1 to 9999 has no claim value");
        }
        snprintf(text, sizeof text, "%04d-%02d-%02dT%02d:%02d:%02d.%09" PRId32 "Z", date.tm_year + 1900, date.tm_mon + 1, date.tm_mday, date.tm_hour, date.tm_min, date.tm_sec, value.as.time.nanos);
        tagged(out, "timestamp", text);
        break;
    }
    case PM_DURATION: {
        bool negative = value.as.time.seconds < 0 || value.as.time.nanos < 0;
        uint64_t seconds = value.as.time.seconds < 0 ? 0 - (uint64_t)value.as.time.seconds : (uint64_t)value.as.time.seconds;
        snprintf(text, sizeof text, "%s%" PRIu64 ".%09" PRId32 "s", negative ? "-" : "", seconds, value.as.time.nanos < 0 ? -value.as.time.nanos : value.as.time.nanos);
        tagged(out, "duration", text);
        break;
    }
    case PM_FUNCTION:
        pm_refuse("a function has no claim value; claim what it gives");
    case PM_OBJECT:
        encode_object(out, value);
        break;
    }
}

/* ---- text in ---- */

/* JSON is read as a value, an object as a map with text for keys; what the engine tags is then decoded. */
static bool read_json(const char **at, pm_value *value);

static void space(const char **at) { *at += strspn(*at, " \t\r\n"); }

static bool read_unit(const char **at, uint32_t *unit) {
    *unit = 0;
    for (int i = 0; i < 4; i++, (*at)++) {
        const char *digits = "0123456789abcdef0123456789ABCDEF", *found = **at == '\0' ? NULL : strchr(digits, **at);
        if (found == NULL) {
            return false;
        }
        *unit = *unit << 4 | (uint32_t)((found - digits) % 16);
    }
    return true;
}

static char *put_letter(char *out, uint32_t letter) {
    if (letter < 0x80) {
        *out++ = (char)letter;
    } else if (letter < 0x800) {
        *out++ = (char)(0xc0 | letter >> 6);
        *out++ = (char)(0x80 | (letter & 63));
    } else if (letter < 0x10000) {
        *out++ = (char)(0xe0 | letter >> 12);
        *out++ = (char)(0x80 | (letter >> 6 & 63));
        *out++ = (char)(0x80 | (letter & 63));
    } else {
        *out++ = (char)(0xf0 | letter >> 18);
        *out++ = (char)(0x80 | (letter >> 12 & 63));
        *out++ = (char)(0x80 | (letter >> 6 & 63));
        *out++ = (char)(0x80 | (letter & 63));
    }
    return out;
}

static bool read_string(const char **at, pm_value *value) {
    size_t most = 0;
    for (const char *end = ++*at; *end != '"'; end++, most++) {
        if (*end == '\\') {
            end++;
        }
        if (*end == '\0') {
            return false;
        }
    }
    /* `most` counts a unicode escape as five bytes, which is more than its letter takes. */
    char *text = pm_allocate(most + 1), *out = text;
    while (**at != '"') {
        if (**at != '\\') {
            *out++ = *(*at)++;
            continue;
        }
        char escape = (*at)[1];
        *at += 2;
        const char *plain = "bfnrt", *found = strchr(plain, escape);
        if (escape == 'u') {
            uint32_t letter, low;
            if (!read_unit(at, &letter)) {
                return false;
            }
            if (letter >= 0xd800 && letter < 0xdc00 && (*at)[0] == '\\' && (*at)[1] == 'u') {
                *at += 2;
                if (!read_unit(at, &low)) {
                    return false;
                }
                letter = 0x10000 + ((letter - 0xd800) << 10) + (low - 0xdc00);
            }
            out = put_letter(out, letter);
        } else {
            *out++ = found != NULL ? "\b\f\n\r\t"[found - plain] : escape;
        }
    }
    ++*at;
    *value = (pm_value){.kind = PM_STRING, .as.text = {text, (size_t)(out - text)}};
    return true;
}

static bool read_items(const char **at, char close, pm_value *value) {
    size_t count = 0, room = 0;
    pm_value *items = NULL;
    bool object = close == '}';
    ++*at;
    for (space(at); **at != close; space(at)) {
        if (count + 2 > room) {
            room = room * 2 + 8;
            pm_value *more = pm_allocate(room * sizeof(pm_value));
            if (count > 0) {
                memcpy(more, items, count * sizeof(pm_value));
            }
            items = more;
        }
        if (object) {
            if (**at != '"' || !read_string(at, &items[count++])) {
                return false;
            }
            space(at);
            if (*(*at)++ != ':') {
                return false;
            }
        }
        if (!read_json(at, &items[count++])) {
            return false;
        }
        space(at);
        if (**at == ',') {
            ++*at;
        }
    }
    ++*at;
    *value = (pm_value){.kind = object ? PM_MAP : PM_LIST, .as.list = {items, object ? count / 2 : count}};
    return true;
}

static bool read_json(const char **at, pm_value *value) {
    space(at);
    switch (**at) {
    case '{':
        return read_items(at, '}', value);
    case '[':
        return read_items(at, ']', value);
    case '"':
        return read_string(at, value);
    case 't':
    case 'f':
        *value = pm_bool(**at == 't');
        *at += **at == 't' ? 4 : 5;
        return true;
    case 'n':
        *value = pm_null();
        *at += 4;
        return true;
    default: {
        char *end;
        *value = pm_int(strtoll(*at, &end, 10));
        bool read = end != *at;
        *at = end;
        return read;
    }
    }
}

static const pm_value *part(const pm_value *object, const char *name) {
    for (size_t i = 0; object->kind == PM_MAP && i < object->as.list.count; i++) {
        if (strcmp(object->as.list.items[2 * i].as.text.data, name) == 0) {
            return &object->as.list.items[2 * i + 1];
        }
    }
    return NULL;
}

static const char *text_of(const pm_value *value) { return value != NULL && value->kind == PM_STRING ? value->as.text.data : ""; }

static pm_value unbase64(const char *text) {
    char *bytes = pm_allocate(strlen(text) + 1);
    size_t length = 0;
    uint32_t word = 0;
    int bits = 0;
    for (const char *found; *text != '\0' && *text != '=' && (found = strchr(letters, *text)) != NULL; text++) {
        word = word << 6 | (uint32_t)(found - letters);
        bits += 6;
        if (bits >= 8) {
            bits -= 8;
            bytes[length++] = (char)(word >> bits & 255);
        }
    }
    return (pm_value){.kind = PM_BYTES, .as.text = {bytes, length}};
}

/* The digits after a point as billionths, and where they end. */
static int32_t fraction(const char **at) {
    int32_t nanos = 0, digit = 100000000;
    if (**at == '.') {
        for (++*at; **at >= '0' && **at <= '9'; ++*at, digit /= 10) {
            nanos += (**at - '0') * digit;
        }
    }
    return nanos;
}

static pm_value read_timestamp(const char *text) {
    struct tm date = {0};
    int used = 0, hours = 0, minutes = 0;
    if (sscanf(text, "%4d-%2d-%2dT%2d:%2d:%2d%n", &date.tm_year, &date.tm_mon, &date.tm_mday, &date.tm_hour, &date.tm_min, &date.tm_sec, &used) != 6) {
        pm_refuse("%s is no timestamp", text);
    }
    date.tm_year -= 1900;
    date.tm_mon -= 1;
    const char *rest = text + used;
    int32_t nanos = fraction(&rest);
    int64_t offset = *rest != 'Z' && sscanf(rest + 1, "%2d:%2d", &hours, &minutes) == 2 ? hours * 3600 + minutes * 60 : 0;
    return pm_timestamp((int64_t)timegm(&date) - (*rest == '-' ? -offset : offset), nanos);
}

static pm_value read_duration(const char *text) {
    char *end;
    int64_t seconds = strtoll(text, &end, 10);
    const char *rest = end;
    int32_t nanos = fraction(&rest);
    return pm_duration(seconds, *text == '-' ? -nanos : nanos);
}

static pm_value decode(const pm_value *json) {
    if (json->kind == PM_LIST) {
        pm_value list = pm_list(json->as.list.count);
        for (size_t i = 0; i < json->as.list.count; i++) {
            list.as.list.items[i] = decode(&json->as.list.items[i]);
        }
        return list;
    }
    if (json->kind != PM_MAP || json->as.list.count == 0) {
        return *json;
    }
    const char *tag = json->as.list.items[0].as.text.data;
    const pm_value *body = &json->as.list.items[1];
    const char *text = text_of(body);
    if (strcmp(tag, "int") == 0) {
        return pm_int(strtoll(text, NULL, 10));
    }
    if (strcmp(tag, "uint") == 0) {
        return pm_uint(strtoull(text, NULL, 10));
    }
    if (strcmp(tag, "double") == 0) {
        return pm_double(strtod(text, NULL));
    }
    if (strcmp(tag, "bytes") == 0) {
        return unbase64(text);
    }
    if (strcmp(tag, "timestamp") == 0) {
        return read_timestamp(text);
    }
    if (strcmp(tag, "duration") == 0) {
        return read_duration(text);
    }
    if (strcmp(tag, "absent") == 0) {
        return (pm_value){.kind = PM_ABSENT};
    }
    if (strcmp(tag, "function") == 0) {
        return (pm_value){.kind = PM_FUNCTION, .as.text = body->as.text};
    }
    if (strcmp(tag, "map") == 0) {
        pm_value map = pm_map(body->as.list.count);
        for (size_t i = 0; i < body->as.list.count; i++) {
            const pm_value *entry = &body->as.list.items[i];
            map.as.list.items[2 * i] = decode(&entry->as.list.items[0]);
            map.as.list.items[2 * i + 1] = decode(&entry->as.list.items[1]);
        }
        return map;
    }
    if (strcmp(tag, "object") == 0) {
        size_t id = strtoull(text + 1, NULL, 10);
        if (id >= backend.first && id - backend.first < backend.held_count) {
            return backend.held[id - backend.first];
        }
    }
    pm_refuse("%s %s can't be read in C", tag, text);
}

/* ---- messages ---- */

static bool receive(pm_value *message) {
    if (getline(&backend.line, &backend.room, backend.input) < 0) {
        return false;
    }
    const char *at = backend.line;
    if (!read_json(&at, message)) {
        *message = pm_null();
    }
    return true;
}

static void send_line(buffer *message) {
    put(message, "\n");
    for (size_t sent = 0; sent < message->length;) {
        ssize_t count = write(backend.output, message->data + sent, message->length - sent);
        if (count < 0 && errno != EINTR) {
            _exit(1);
        }
        sent += count > 0 ? (size_t)count : 0;
    }
    free(message->data);
}

PM_NORETURN static void leave(pm_value fault) {
    if (backend.running == NULL) {
        fail("%s", fault.kind == PM_STRING ? fault.as.text.data : "an error was thrown outside a claim's call");
    }
    backend.running->fault = fault;
    longjmp(backend.running->back, 1);
}

void pm_throw_types(const pm_value *thrown) { leave(*thrown); }

void pm_throw(const char *type, const char *message) {
    pm_value thrown = pm_list(2);
    thrown.as.list.items[0] = pm_list(1);
    thrown.as.list.items[0].as.list.items[0] = pm_string(type);
    thrown.as.list.items[1] = pm_string(message == NULL ? "" : message);
    leave(thrown);
}

void pm_refuse(const char *format, ...) {
    va_list arguments;
    va_start(arguments, format);
    char text[512];
    vsnprintf(text, sizeof text, format, arguments);
    va_end(arguments);
    leave(pm_string(text));
}

static const member *overload(const char *name, int64_t index) {
    for (size_t i = 0; i < backend.registry->count; i++) {
        if (strcmp(backend.registry->members[i].name, name) == 0 && index-- == 0) {
            return &backend.registry->members[i];
        }
    }
    return NULL;
}

static bool same(pm_value left, pm_value right) {
    if (left.kind != right.kind) {
        return false;
    }
    switch (left.kind) {
    case PM_BOOL:
        return left.as.truth == right.as.truth;
    case PM_INT:
    case PM_UINT:
        return left.as.natural == right.as.natural;
    case PM_DOUBLE:
        return left.as.number == right.as.number;
    case PM_STRING:
    case PM_BYTES:
        return left.as.text.length == right.as.text.length && memcmp(left.as.text.data, right.as.text.data, left.as.text.length) == 0;
    case PM_TIMESTAMP:
    case PM_DURATION:
        return left.as.time.seconds == right.as.time.seconds && left.as.time.nanos == right.as.time.nanos;
    case PM_LIST:
    case PM_MAP:
        if (left.as.list.count != right.as.list.count) {
            return false;
        }
        for (size_t i = 0; i < left.as.list.count * (left.kind == PM_MAP ? 2 : 1); i++) {
            if (!same(left.as.list.items[i], right.as.list.items[i])) {
                return false;
            }
        }
        return true;
    case PM_OBJECT:
        return left.as.object.pointer == right.as.object.pointer || (left.as.object.type == right.as.object.type && left.as.object.type->equal != NULL && left.as.object.type->equal(left.as.object.pointer, right.as.object.pointer));
    default:
        return left.kind != PM_FUNCTION;
    }
}

static void forget(void) {
    for (size_t i = backend.held_count; i-- > 0;) {
        pm_value object = backend.held[i];
        bool first = true;
        for (size_t j = 0; j < i; j++) {
            first = first && backend.held[j].as.object.pointer != object.as.object.pointer;
        }
        /* An object sent twice is held twice, and destroyed once. */
        if (first && object.as.object.type->destroy != NULL) {
            object.as.object.type->destroy(object.as.object.pointer);
        }
    }
    backend.first += backend.held_count;
    backend.held_count = 0;
    while (backend.blocks != NULL) {
        block *next = backend.blocks->next;
        free(backend.blocks);
        backend.blocks = next;
    }
}

static void respond(const pm_value *request, buffer *out) {
    const char *op = text_of(part(request, "op"));
    if (strcmp(op, "hello") == 0) {
        put(out, "{\"hello\":{\"protocol\":1,\"language\":");
        quote(out, backend.registry->language, strlen(backend.registry->language));
        /* Doxygen reads a fence in both, or its own command; the names are the registry's. */
        put(out, ",\"comments\":{\"files\":[\".c\",\".h\",\".cc\",\".cpp\",\".cxx\",\".hh\",\".hpp\",\".hxx\"],\"blocks\":["
                 "{\"open\":\"@code{.claims}\",\"close\":\"@endcode\"},{\"open\":\"\\\\code{.claims}\",\"close\":\"\\\\endcode\"}],\"members\":[");
        for (size_t i = 0; i < backend.registry->count; i++) {
            put(out, i > 0 ? "," : "");
            quote(out, backend.registry->members[i].name, strlen(backend.registry->members[i].name));
        }
        put(out, "]}}}");
    } else if (strcmp(op, "bind") == 0) {
        const char *name = text_of(part(request, "member"));
        const member *found;
        put(out, "{\"bound\":[");
        for (int64_t i = 0; (found = overload(name, i)) != NULL; i++) {
            put(out, i > 0 ? "," : "");
            put(out, found->json);
        }
        put(out, "]}");
    } else if (strcmp(op, "call") == 0) {
        const pm_value *index = part(request, "overload"), *given = part(request, "arguments");
        const member *found = overload(text_of(part(request, "member")), index == NULL ? 0 : index->as.integer);
        if (found == NULL || given == NULL || given->kind != PM_LIST) {
            put(out, "{\"error\":\"a call names a member, its overload and its arguments\"}");
            return;
        }
        pm_value arguments = decode(given);
        backend.running->arguments = arguments.as.list.items;
        backend.running->count = arguments.as.list.count;
        pm_value value = found->with != NULL ? found->with(found->context, arguments.as.list.items, arguments.as.list.count) : found->thunk(arguments.as.list.items, arguments.as.list.count);
        put(out, "{\"value\":");
        encode(out, value);
        put(out, "}");
    } else if (strcmp(op, "show") == 0) {
        put(out, "{\"value\":");
        encode(out, decode(part(request, "object")));
        put(out, "}");
    } else if (strcmp(op, "equal") == 0) {
        put(out, same(decode(part(request, "left")), decode(part(request, "right"))) ? "{\"value\":true}" : "{\"value\":false}");
    } else if (strcmp(op, "reset") == 0) {
        put(out, "{\"value\":null}");
    } else {
        put(out, "{\"error\":\"there is no such op\"}");
    }
}

/* Answers one request; whatever it calls comes back here when it throws. */
static void answer(const pm_value *request) {
    frame here = {.outer = backend.running};
    /* The buffer outlives a jump, so what was written before one is dropped here. */
    buffer *out = pm_allocate(sizeof(buffer));
    backend.running = &here;
    put(out, RECORD);
    if (setjmp(here.back) == 0) {
        respond(request, out);
    } else {
        out->length = strlen(RECORD);
        if (here.fault.kind == PM_LIST) {
            put(out, "{\"threw\":{\"types\":");
            encode(out, here.fault.as.list.items[0]);
            put(out, ",\"message\":");
            encode(out, here.fault.as.list.items[1]);
            put(out, "}}");
        } else {
            put(out, "{\"refused\":");
            encode(out, here.fault);
            put(out, "}");
        }
    }
    backend.running = here.outer;
    fflush(stdout);
    send_line(out);
}

pm_kind pm_try_invoke(pm_value function, const pm_value *arguments, size_t count, pm_value *result) {
    if (function.kind != PM_FUNCTION) {
        *result = pm_string("the claim passed no function here");
        return PM_STRING;
    }
    buffer *out = pm_allocate(sizeof(buffer));
    put(out, RECORD "{\"op\":\"invoke\",\"function\":");
    quote(out, function.as.text.data, function.as.text.length);
    put(out, ",\"arguments\":");
    encode(out, (pm_value){.kind = PM_LIST, .as.list = {(pm_value *)(uintptr_t)arguments, count}});
    put(out, "}");
    fflush(stdout);
    send_line(out);
    pm_value message;
    while (receive(&message)) {
        const pm_value *threw = part(&message, "threw"), *value = part(&message, "value");
        if (part(&message, "op") != NULL) {
            answer(&message);
        } else if (threw != NULL) {
            *result = pm_list(2);
            result->as.list.items[0] = *part(threw, "types");
            result->as.list.items[1] = *part(threw, "message");
            return PM_LIST;
        } else {
            *result = value == NULL ? pm_null() : decode(value);
            return PM_NULL;
        }
    }
    _exit(1);
}

pm_value pm_invoke(pm_value function, const pm_value *arguments, size_t count) {
    pm_value result;
    if (pm_try_invoke(function, arguments, count, &result) != PM_NULL) {
        leave(result);
    }
    return result;
}

pm_value pm_argument(size_t index) {
    if (backend.running == NULL || index >= backend.running->count) {
        pm_refuse("the call that is running has no argument %zu", index);
    }
    return backend.running->arguments[index];
}

int pm_serve(pm_registry *registry) {
    backend.registry = registry;
    /* The code under test reads an empty input, and prints where it can't be taken for a message. */
    int input = dup(STDIN_FILENO), empty = open("/dev/null", O_RDONLY);
    backend.output = dup(STDOUT_FILENO);
    if (input < 0 || empty < 0 || backend.output < 0 || dup2(empty, STDIN_FILENO) < 0 || dup2(STDERR_FILENO, STDOUT_FILENO) < 0) {
        fail("the backend's streams did not open: %s", strerror(errno));
    }
    close(empty);
    backend.input = fdopen(input, "r");
    pm_value request;
    while (receive(&request)) {
        bool reset = strcmp(text_of(part(&request, "op")), "reset") == 0;
        answer(&request);
        if (reset) {
            forget();
        }
    }
    forget();
    free(backend.held);
    free(backend.line);
    fclose(backend.input);
    backend.held = NULL;
    backend.line = NULL;
    pm_free(registry);
    return 0;
}

int pm_claims(pm_registry *registry, int argc, char **argv, const char *path) {
    if (getenv(VARIABLE) != NULL) {
        return pm_serve(registry);
    }
    (void)argc;
    pm_free(registry);
    const char *engine = getenv("PROOFMARK");
    engine = engine == NULL ? "proofmark" : engine;
    fflush(NULL);
    execlp(engine, engine, "run", path, "--", argv[0], (char *)NULL);
    fail("'%s' did not run; put proofmark on the path, or set PROOFMARK to it: %s", engine, strerror(errno));
}

/* ---- the registry ---- */

pm_registry *pm_new_for(const char *language) {
    pm_registry *made = grow(NULL, sizeof *made);
    *made = (pm_registry){.language = language};
    return made;
}

pm_registry *pm_new(void) { return pm_new_for("C"); }

void pm_free(pm_registry *registry) {
    for (size_t i = 0; i < registry->count; i++) {
        member *each = &registry->members[i];
        if (each->destroy != NULL) {
            each->destroy(each->context);
        }
        free(each->name);
        free(each->json);
    }
    free(registry->members);
    free(registry);
}

static const char *past(const char *at) { return at + strspn(at, " "); }

/* A type ends at a comma or bracket outside its own brackets, or before the braces of its spellings. */
static const char *type_end(const char *at) {
    int depth = 0;
    for (; *at != '\0'; at++) {
        depth += (*at == '(') - (*at == ')');
        if (depth < 0 || (depth == 0 && *at == ',')) {
            return at;
        }
        if (*at == '{') {
            while (at[-1] == ' ') {
                at--;
            }
            return at;
        }
    }
    return at;
}

/* A signature's parameters and result as JSON; null when it is not written as one. */
static char *describe(const char *at) {
    buffer out = {0};
    put(&out, "{\"parameters\":[");
    if (*at == '(') {
        at = past(at + 1);
        for (bool first = true; *at != ')'; first = false) {
            bool variadic = strncmp(at, "...", 3) == 0;
            at += variadic ? 3 : 0;
            size_t length = strcspn(at, "?: ,()");
            bool optional = at[length] == '?';
            const char *type = past(at + length + optional);
            if (length == 0 || *type != ':') {
                free(out.data);
                return NULL;
            }
            type = past(type + 1);
            const char *end = type_end(type);
            put(&out, first ? "{\"name\":" : ",{\"name\":");
            quote(&out, at, length);
            put(&out, ",\"type\":");
            quote(&out, type, (size_t)(end - type));
            if (*past(end) == '{') {
                end = past(end) + 1;
                if (*end == '}') {
                    free(out.data);
                    return NULL;
                }
                for (const char *spelled = ",\"spelled\":["; *end != '}'; spelled = ",") {
                    size_t size = strcspn(end, "|}");
                    if (size == 0 || end[size] == '\0') {
                        free(out.data);
                        return NULL;
                    }
                    put(&out, spelled);
                    quote(&out, end, size);
                    end += size + (end[size] == '|');
                }
                put(&out, "]");
                end = past(end + 1);
            }
            put(&out, optional ? ",\"optional\":true" : "");
            put(&out, variadic ? ",\"variadic\":true}" : "}");
            at = past(*end == ',' ? end + 1 : end);
            if (*at == '\0') {
                free(out.data);
                return NULL;
            }
        }
        at = past(at + 1);
    }
    put(&out, "],\"result\":");
    if (strncmp(at, "->", 2) == 0) {
        at = past(at + 2);
        quote(&out, at, strlen(at));
    } else if (*at == '\0') {
        put(&out, "\"null\"");
    } else {
        free(out.data);
        return NULL;
    }
    put(&out, "}");
    return out.data;
}

void pm_function_with(pm_registry *registry, const char *signature, pm_context_thunk thunk, void *context, void (*destroy)(void *context)) {
    size_t length = strcspn(signature, "( ");
    char *json = length == 0 ? NULL : describe(past(signature + length));
    if (json == NULL) {
        fail("'%s' is no signature; write one as Kit.scale(x: double, by?: double) -> double", signature);
    }
    registry->members = grow(registry->members, (registry->count + 1) * sizeof(member));
    registry->members[registry->count++] = (member){.name = copy(signature, length), .json = json, .with = thunk, .context = context, .destroy = destroy};
}

void pm_function(pm_registry *registry, const char *signature, pm_thunk thunk) {
    pm_function_with(registry, signature, NULL, NULL, NULL);
    registry->members[registry->count - 1].thunk = thunk;
}

/* ---- values ---- */

pm_value pm_null(void) { return (pm_value){.kind = PM_NULL}; }
pm_value pm_bool(bool value) { return (pm_value){.kind = PM_BOOL, .as.truth = value}; }
pm_value pm_int(int64_t value) { return (pm_value){.kind = PM_INT, .as.integer = value}; }
pm_value pm_uint(uint64_t value) { return (pm_value){.kind = PM_UINT, .as.natural = value}; }
pm_value pm_double(double value) { return (pm_value){.kind = PM_DOUBLE, .as.number = value}; }
pm_value pm_timestamp(int64_t seconds, int32_t nanos) { return (pm_value){.kind = PM_TIMESTAMP, .as.time = {seconds, nanos}}; }
pm_value pm_duration(int64_t seconds, int32_t nanos) { return (pm_value){.kind = PM_DURATION, .as.time = {seconds, nanos}}; }

pm_value pm_bytes(const void *bytes, size_t length) {
    char *kept = pm_allocate(length + 1);
    if (length > 0) {
        memcpy(kept, bytes, length);
    }
    return (pm_value){.kind = PM_BYTES, .as.text = {kept, length}};
}

static bool utf8(const unsigned char *text, size_t length) {
    for (size_t i = 0; i < length;) {
        size_t more = text[i] < 0x80 ? 0 : text[i] >= 0xc2 && text[i] < 0xe0 ? 1 : text[i] >= 0xe0 && text[i] < 0xf0 ? 2 : text[i] >= 0xf0 && text[i] < 0xf5 ? 3 : 4;
        if (more == 4 || i + more >= length) {
            return false;
        }
        for (size_t j = 1; j <= more; j++) {
            if ((text[i + j] & 0xc0) != 0x80) {
                return false;
            }
        }
        /* Overlong forms, surrogates and letters past Unicode's last. */
        if ((text[i] == 0xe0 && text[i + 1] < 0xa0) || (text[i] == 0xed && text[i + 1] >= 0xa0) || (text[i] == 0xf0 && text[i + 1] < 0x90) || (text[i] == 0xf4 && text[i + 1] >= 0x90)) {
            return false;
        }
        i += more + 1;
    }
    return true;
}

pm_value pm_string_of(const char *text, size_t length) {
    pm_value value = pm_bytes(text, length);
    value.kind = utf8((const unsigned char *)value.as.text.data, length) ? PM_STRING : PM_BYTES;
    return value;
}

pm_value pm_string(const char *text) { return text == NULL ? pm_null() : pm_string_of(text, strlen(text)); }

pm_value pm_list(size_t count) { return (pm_value){.kind = PM_LIST, .as.list = {pm_allocate(count * sizeof(pm_value)), count}}; }
pm_value pm_map(size_t count) { return (pm_value){.kind = PM_MAP, .as.list = {pm_allocate(2 * count * sizeof(pm_value)), count}}; }
pm_value pm_object(const pm_type *type, void *object) { return object == NULL ? pm_null() : (pm_value){.kind = PM_OBJECT, .as.object = {type, object}}; }

bool pm_to_bool(pm_value value) {
    if (value.kind != PM_BOOL) {
        pm_refuse("the argument is no bool");
    }
    return value.as.truth;
}

int64_t pm_to_int64(pm_value value) {
    if (value.kind == PM_UINT && value.as.natural <= INT64_MAX) {
        return (int64_t)value.as.natural;
    }
    if (value.kind != PM_INT) {
        pm_refuse("the argument is no int64_t");
    }
    return value.as.integer;
}

int pm_to_int(pm_value value) {
    int64_t whole = pm_to_int64(value);
    if ((int64_t)(int)whole != whole) {
        pm_refuse("%" PRId64 " does not fit C's int", whole);
    }
    return (int)whole;
}

uint64_t pm_to_uint64(pm_value value) {
    if (value.kind != PM_UINT && !(value.kind == PM_INT && value.as.integer >= 0)) {
        pm_refuse("the argument is no uint64_t");
    }
    return value.as.natural;
}

double pm_to_double(pm_value value) {
    if (value.kind != PM_DOUBLE) {
        pm_refuse("the argument is no double");
    }
    return value.as.number;
}

const char *pm_to_string(pm_value value) {
    if (value.kind == PM_NULL || value.kind == PM_ABSENT) {
        return NULL;
    }
    if (value.kind != PM_STRING || strlen(value.as.text.data) != value.as.text.length) {
        pm_refuse(value.kind == PM_STRING ? "the text has a zero byte in it, where a C string ends" : "the argument is no string");
    }
    return value.as.text.data;
}

void *pm_to_object(pm_value value, const pm_type *type) {
    if (value.kind == PM_NULL || value.kind == PM_ABSENT) {
        return NULL;
    }
    if (value.kind != PM_OBJECT || value.as.object.type != type) {
        pm_refuse("the argument is no %s", type->name);
    }
    return value.as.object.pointer;
}

int64_t *pm_to_int64s(pm_value value) {
    if (value.kind != PM_LIST) {
        pm_refuse("the argument is no list");
    }
    int64_t *items = pm_allocate(value.as.list.count * sizeof(int64_t));
    for (size_t i = 0; i < value.as.list.count; i++) {
        items[i] = pm_to_int64(value.as.list.items[i]);
    }
    return items;
}

double *pm_to_doubles(pm_value value) {
    if (value.kind != PM_LIST) {
        pm_refuse("the argument is no list");
    }
    double *items = pm_allocate(value.as.list.count * sizeof(double));
    for (size_t i = 0; i < value.as.list.count; i++) {
        items[i] = pm_to_double(value.as.list.items[i]);
    }
    return items;
}
