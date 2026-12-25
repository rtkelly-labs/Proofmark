package proofmark;

import java.lang.reflect.Array;
import java.lang.reflect.GenericArrayType;
import java.lang.reflect.InvocationHandler;
import java.lang.reflect.Method;
import java.lang.reflect.Modifier;
import java.lang.reflect.ParameterizedType;
import java.lang.reflect.Proxy;
import java.lang.reflect.Type;
import java.lang.reflect.TypeVariable;
import java.lang.reflect.WildcardType;
import java.math.BigInteger;
import java.time.Duration;
import java.time.Instant;
import java.util.ArrayList;
import java.util.Base64;
import java.util.Collection;
import java.util.Iterator;
import java.util.LinkedHashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.Set;
import java.util.stream.BaseStream;

/** The values that cross between the engine and Java, as docs/18-backends.md defines them, and the types that hold them. */
final class Wire {
    /** Keeps an object in this process, and calls a function that stays in the engine. */
    interface Session {
        String keep(Object object);

        Object held(String id);

        Object invoke(String function, List<Object> arguments, Type result);
    }

    private static final BigInteger MAX = BigInteger.ONE.shiftLeft(64).subtract(BigInteger.ONE);

    private Wire() {
    }

    static String name(Class<?> type) {
        return type.getName().replace('$', '.');
    }

    static Object encode(Object value, Session session) {
        return encode(value, session, List.of());
    }

    private static Object encode(Object value, Session session, List<Object> within) {
        if (value == null || value instanceof Boolean || value instanceof String) {
            return value;
        }
        if (value instanceof Character letter) {
            return letter.toString();
        }
        if (value instanceof Double || value instanceof Float) {
            return Map.of("double", value.toString());
        }
        if (value instanceof BigInteger number) {
            if (number.bitLength() < 64) {
                return Map.of("int", number.toString());
            }
            if (number.signum() > 0 && number.compareTo(MAX) <= 0) {
                return Map.of("uint", number.toString());
            }
            throw new Unfit(number + " is past 64 bits, so no claim value holds it; claim a part of it");
        }
        if (value instanceof Long || value instanceof Integer || value instanceof Short || value instanceof Byte) {
            return Map.of("int", value.toString());
        }
        if (value instanceof byte[] bytes) {
            return Map.of("bytes", Base64.getEncoder().encodeToString(bytes));
        }
        if (value instanceof Instant time) {
            return Map.of("timestamp", time.toString());
        }
        if (value instanceof Duration time) {
            long nanos = Math.abs(time.toNanos());
            return Map.of("duration", (time.isNegative() ? "-" : "") + nanos / 1_000_000_000 + String.format(".%09ds", nanos % 1_000_000_000));
        }
        if (value instanceof Optional<?> optional) {
            return encode(optional.orElse(null), session, within);
        }
        if (within.stream().anyMatch(outer -> outer == value)) {
            throw new Unfit("a value that holds itself has no claim value; claim a part of it");
        }
        var inner = new ArrayList<>(within);
        inner.add(value);
        if (value instanceof Map<?, ?> map) {
            return Map.of("map", map.entrySet().stream().map(entry -> list(encode(entry.getKey(), session, inner), encode(entry.getValue(), session, inner))).toList());
        }
        Iterator<?> items = value instanceof Collection<?> collection ? collection.iterator()
            : value instanceof Iterator<?> iterator ? iterator
            : value instanceof BaseStream<?, ?> stream ? stream.iterator() : null;
        if (items != null) {
            var list = new ArrayList<Object>();
            items.forEachRemaining(item -> list.add(encode(item, session, inner)));
            return list;
        }
        if (value.getClass().isArray()) {
            var list = new ArrayList<Object>();
            for (int i = 0; i < Array.getLength(value); i++) {
                list.add(encode(Array.get(value, i), session, inner));
            }
            return list;
        }
        return object(value, session, inner);
    }

    private static Object object(Object value, Session session, List<Object> within) {
        var json = new LinkedHashMap<String, Object>();
        json.put("object", session.keep(value));
        json.put("type", name(value instanceof Enum<?> constant ? constant.getDeclaringClass() : value.getClass()));
        try {
            var view = new ArrayList<Object>();
            for (var field : fields(value).entrySet()) {
                view.add(list(field.getKey(), encode(field.getValue(), session, within)));
            }
            if (!view.isEmpty()) {
                json.put("view", Map.of("map", view));
            }
        } catch (Unfit unfit) {
            // It holds itself, or more than a claim can: it still crosses, without its fields.
            json.remove("view");
        }
        return json;
    }

    /** An object's parts an outcome can read: a record's components, an enum's name, else its public fields and getters. */
    private static Map<String, Object> fields(Object value) {
        var fields = new LinkedHashMap<String, Object>();
        var type = value.getClass();
        try {
            if (value instanceof Enum<?> constant) {
                fields.put("name", constant.name());
            } else if (type.isRecord()) {
                for (var component : type.getRecordComponents()) {
                    var accessor = component.getAccessor();
                    accessor.setAccessible(true);
                    fields.put(component.getName(), accessor.invoke(value));
                }
            } else {
                for (var field : type.getFields()) {
                    if (!Modifier.isStatic(field.getModifiers())) {
                        field.setAccessible(true);
                        fields.put(field.getName(), field.get(value));
                    }
                }
            }
        } catch (ReflectiveOperationException | RuntimeException hidden) {
            // Java keeps it from being read, or reading it fails: it shows nothing.
            fields.clear();
        }
        return fields;
    }

    static List<Object> list(Object... items) {
        return new ArrayList<>(java.util.Arrays.asList(items));
    }

    /** The value of some JSON, as the Java type that takes it. */
    static Object decode(Object json, Type type, Session session) {
        var raw = raw(type);
        if (raw == Optional.class) {
            return Optional.ofNullable(json == null ? null : decode(json, argument(type, 0), session));
        }
        if (json instanceof String text) {
            return raw == char.class || raw == Character.class ? (Object) text.charAt(0) : text;
        }
        if (json instanceof List<?> items) {
            if (raw.isArray()) {
                var component = type instanceof GenericArrayType generic ? generic.getGenericComponentType() : raw.getComponentType();
                var array = Array.newInstance(raw.getComponentType(), items.size());
                for (int i = 0; i < items.size(); i++) {
                    Array.set(array, i, decode(items.get(i), component, session));
                }
                return array;
            }
            Collection<Object> list = raw.isAssignableFrom(ArrayList.class) || !Set.class.isAssignableFrom(raw) ? new ArrayList<>() : new LinkedHashSet<>();
            items.forEach(item -> list.add(decode(item, argument(type, 0), session)));
            return list;
        }
        if (!(json instanceof Map<?, ?> object)) {
            return json;
        }
        var tag = object.entrySet().iterator().next();
        var body = tag.getValue();
        return switch ((String) tag.getKey()) {
            case "int", "uint" -> whole(new BigInteger((String) body), raw);
            case "double" -> raw == float.class || raw == Float.class ? (Object) Float.valueOf((String) body) : Double.valueOf((String) body);
            case "bytes" -> Base64.getDecoder().decode((String) body);
            case "timestamp" -> Instant.parse((String) body);
            case "duration" -> Duration.parse("PT" + ((String) body).toUpperCase(java.util.Locale.ROOT));
            case "object" -> session.held((String) body);
            case "function" -> function((String) body, type, session);
            case "map" -> {
                var map = new LinkedHashMap<Object, Object>();
                for (var entry : (List<?>) body) {
                    map.put(decode(((List<?>) entry).get(0), argument(type, 0), session), decode(((List<?>) entry).get(1), argument(type, 1), session));
                }
                yield map;
            }
            default -> throw new IllegalArgumentException(Json.write(json) + " is no value of this protocol");
        };
    }

    private static Object whole(BigInteger number, Class<?> type) {
        try {
            if (type == int.class || type == Integer.class) {
                return number.intValueExact();
            }
            if (type == short.class || type == Short.class) {
                return number.shortValueExact();
            }
            if (type == byte.class || type == Byte.class) {
                return number.byteValueExact();
            }
            // With no type to say otherwise a number is a long, or a BigInteger past one, so none loses a digit.
            return type == BigInteger.class || (number.bitLength() > 63 && type != long.class && type != Long.class) ? number : (Object) number.longValueExact();
        } catch (ArithmeticException past) {
            throw new Unfit(number + " does not fit Java's " + type.getSimpleName());
        }
    }

    /** An implementation of a functional interface whose one method calls the engine's function. */
    private static Object function(String id, Type type, Session session) {
        var raw = raw(type);
        var method = single(raw);
        if (method == null) {
            throw new Unfit("Java's " + raw.getSimpleName() + " is no functional interface, so a function can't be passed at it");
        }
        InvocationHandler handler = (proxy, called, arguments) -> {
            if (called.equals(method)) {
                return session.invoke(id, arguments == null ? List.of() : list(arguments), resolve(method.getGenericReturnType(), type));
            }
            if (called.isDefault()) {
                return InvocationHandler.invokeDefault(proxy, called, arguments);
            }
            return switch (called.getName()) {
                case "equals" -> proxy == arguments[0];
                case "hashCode" -> System.identityHashCode(proxy);
                default -> "function " + id;
            };
        };
        return Proxy.newProxyInstance(raw.getClassLoader() == null ? Wire.class.getClassLoader() : raw.getClassLoader(), new Class<?>[] {raw}, handler);
    }

    /** The one abstract method of a functional interface, or null. */
    static Method single(Class<?> type) {
        if (!type.isInterface()) {
            return null;
        }
        var methods = java.util.Arrays.stream(type.getMethods())
            .filter(method -> Modifier.isAbstract(method.getModifiers()))
            .filter(method -> java.util.Arrays.stream(Object.class.getMethods()).noneMatch(own -> own.getName().equals(method.getName()) && own.getParameterCount() == method.getParameterCount()))
            .toList();
        return methods.size() == 1 ? methods.get(0) : null;
    }

    static Class<?> raw(Type type) {
        if (type instanceof Class<?> plain) {
            return plain;
        }
        if (type instanceof ParameterizedType generic) {
            return raw(generic.getRawType());
        }
        if (type instanceof GenericArrayType array) {
            return raw(array.getGenericComponentType()).arrayType();
        }
        return type instanceof WildcardType wildcard ? raw(wildcard.getLowerBounds().length > 0 ? wildcard.getLowerBounds()[0] : wildcard.getUpperBounds()[0])
            : type instanceof TypeVariable<?> variable ? raw(variable.getBounds()[0]) : Object.class;
    }

    static Type argument(Type type, int index) {
        return type instanceof ParameterizedType generic && index < generic.getActualTypeArguments().length ? generic.getActualTypeArguments()[index] : Object.class;
    }

    /** A type inside a generic interface as one use of it has it: the {@code R} of {@code Function<T, R>}. */
    static Type resolve(Type inner, Type use) {
        if (inner instanceof TypeVariable<?> variable && use instanceof ParameterizedType generic) {
            var variables = raw(use).getTypeParameters();
            for (int i = 0; i < variables.length; i++) {
                if (variables[i].equals(variable)) {
                    return generic.getActualTypeArguments()[i];
                }
            }
        }
        return inner;
    }

    /** A Java type in the protocol's spelling. */
    static String spell(Type type) {
        var raw = raw(type);
        if (type instanceof TypeVariable<?> || raw == Object.class) {
            return "dyn";
        }
        if (raw == void.class || raw == Void.class) {
            return "null";
        }
        if (raw.isPrimitive()) {
            return raw == boolean.class ? "bool" : raw == char.class ? "string" : raw == double.class || raw == float.class ? "double" : "int";
        }
        if (raw == String.class || raw == Character.class) {
            return "string?";
        }
        if (raw == Boolean.class) {
            return "bool?";
        }
        if (raw == Double.class || raw == Float.class) {
            return "double?";
        }
        if (raw == BigInteger.class || (Number.class.isAssignableFrom(raw) && raw.getPackageName().equals("java.lang") && raw != Number.class)) {
            return "int?";
        }
        if (raw == byte[].class) {
            return "bytes?";
        }
        if (raw == Instant.class) {
            return "timestamp?";
        }
        if (raw == Duration.class) {
            return "duration?";
        }
        if (raw == Optional.class) {
            var held = spell(argument(type, 0));
            return held.endsWith("?") || held.equals("dyn") ? held : held + "?";
        }
        if (raw.isArray()) {
            return "list(" + spell(type instanceof GenericArrayType generic ? generic.getGenericComponentType() : raw.getComponentType()) + ")?";
        }
        if (Map.class.isAssignableFrom(raw)) {
            return "map(" + spell(argument(type, 0)) + ", " + spell(argument(type, 1)) + ")?";
        }
        if (Iterable.class.isAssignableFrom(raw) || BaseStream.class.isAssignableFrom(raw)) {
            return "list(" + spell(argument(type, 0)) + ")?";
        }
        var method = single(raw);
        if (method != null && raw != Comparable.class) {
            var taken = java.util.Arrays.stream(method.getGenericParameterTypes()).map(parameter -> spell(resolve(parameter, type))).toList();
            return "function(" + String.join(", ", taken) + ") -> " + spell(resolve(method.getGenericReturnType(), type));
        }
        return raw.isInterface() ? "dyn" : name(raw) + "?";
    }
}
