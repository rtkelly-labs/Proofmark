package proofmark;

import java.io.BufferedReader;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.PrintStream;
import java.lang.reflect.Constructor;
import java.lang.reflect.Executable;
import java.lang.reflect.Field;
import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.lang.reflect.Modifier;
import java.lang.reflect.Parameter;
import java.lang.reflect.Type;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Comparator;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.Objects;
import java.util.concurrent.CompletionStage;

/**
 * The Java backend: binds a claim's member to a method, a constructor or a field on the class path and calls it
 * (docs/18-backends.md). {@code java -cp ... proofmark.Backend} is the process {@code proofmark run} starts.
 */
public final class Backend implements Wire.Session {
    private static final int PROTOCOL = 1;

    /** Where Java code holds claims: in Javadoc's own snippet. */
    private static final Map<String, Object> COMMENTS = Map.of(
            "files", List.of(".java"),
            "blocks", List.of(
                    Map.of("open", "{@snippet lang=\"claims\" :", "close", "}"),
                    Map.of("open", "{@snippet lang=claims :", "close", "}")));
    private static final char RECORD = '\u001e';

    /** One overload: what is called, and whether its first argument is the object it is called on. */
    private record Overload(Object target, boolean receiver, Class<?> owner) {
    }

    private final BufferedReader reader;
    private final PrintStream writer;
    private final Map<String, List<Overload>> members = new HashMap<>();
    private final Map<String, Object> held = new HashMap<>();
    private Throwable thrown;
    private int made;

    Backend(InputStream input, PrintStream writer) {
        this.reader = new BufferedReader(new InputStreamReader(input, StandardCharsets.UTF_8));
        this.writer = writer;
    }

    /** Serves the classes on the class path until the engine closes the stream. */
    public static void main(String[] arguments) throws IOException {
        var input = System.in;
        // The code under test reads an empty input, never the engine's messages.
        System.setIn(InputStream.nullInputStream());
        new Backend(input, System.out).serve();
        System.out.flush();
        Runtime.getRuntime().halt(0);
    }

    void serve() throws IOException {
        for (var line = reader.readLine(); line != null; line = reader.readLine()) {
            answer(message(line));
        }
    }

    @SuppressWarnings("unchecked")
    private static Map<String, Object> message(String line) {
        return (Map<String, Object>) Json.read(line);
    }

    /** The code under test may have printed without ending its line; a message starts at its own mark. */
    private void send(Map<String, Object> message) {
        System.out.flush();
        writer.writeBytes((RECORD + Json.write(message) + "\n").getBytes(StandardCharsets.UTF_8));
        writer.flush();
    }

    private static Map<String, Object> answer(String part, Object value) {
        var answer = new HashMap<String, Object>();
        answer.put(part, value);
        return answer;
    }

    private void answer(Map<String, Object> request) {
        Map<String, Object> answer;
        try {
            answer = respond(request);
        } catch (Unfit unfit) {
            answer = answer("refused", unfit.getMessage());
        } catch (RuntimeException | LinkageError fault) {
            answer = answer("error", fault.toString());
        }
        send(answer);
    }

    private Map<String, Object> respond(Map<String, Object> request) {
        switch ((String) request.get("op")) {
            case "hello":
                return answer("hello", Map.of("protocol", PROTOCOL, "language", "Java", "comments", COMMENTS));
            case "bind":
                return answer("bound", bind((String) request.get("member")).stream().map(Backend::signature).toList());
            case "call":
                return call(bind((String) request.get("member")).get((Integer) request.get("overload")), (List<?>) request.get("arguments"));
            case "show":
                return answer("value", Wire.encode(Wire.decode(request.get("object"), Object.class, this), this));
            case "equal":
                return answer("value", Objects.equals(Wire.decode(request.get("left"), Object.class, this), Wire.decode(request.get("right"), Object.class, this)));
            case "reset":
                held.clear();
                thrown = null;
                return answer("value", null);
            default:
                return answer("error", "there is no op '" + request.get("op") + "'");
        }
    }

    private Map<String, Object> call(Overload overload, List<?> json) {
        var types = types(overload);
        var values = new ArrayList<>();
        if (overload.target() instanceof Executable executable && executable.isVarArgs()) {
            var fixed = types.size() - 1;
            for (int i = 0; i < fixed; i++) {
                values.add(Wire.decode(json.get(i), types.get(i), this));
            }
            values.add(Wire.decode(json.subList(fixed, json.size()), types.get(fixed), this));
        } else {
            for (int i = 0; i < types.size(); i++) {
                values.add(Wire.decode(json.get(i), types.get(i), this));
            }
        }
        try {
            var receiver = overload.receiver() ? values.remove(0) : null;
            var target = overload.target();
            var result = target instanceof Constructor<?> constructor ? constructor.newInstance(values.toArray())
                : target instanceof Method method ? method.invoke(receiver, values.toArray())
                : ((Field) target).get(receiver);
            // A stream runs as it is read, so what it throws is the member's.
            return answer("value", Wire.encode(result instanceof CompletionStage<?> stage ? stage.toCompletableFuture().join() : result, this));
        } catch (Unfit unfit) {
            throw unfit;
        } catch (InvocationTargetException wrapped) {
            return threw(wrapped.getCause());
        } catch (java.util.concurrent.CompletionException wrapped) {
            return threw(wrapped.getCause() == null ? wrapped : wrapped.getCause());
        } catch (IllegalAccessException | InstantiationException | IllegalArgumentException fault) {
            throw new IllegalStateException(fault);
        } catch (RuntimeException | Error late) {
            return threw(late);
        }
    }

    private Map<String, Object> threw(Throwable cause) {
        if (cause instanceof Unfit unfit) {
            throw unfit;
        }
        thrown = cause;
        return answer("threw", describe(cause));
    }

    private static Map<String, Object> describe(Throwable thrown) {
        var message = Objects.requireNonNullElse(thrown.getMessage(), "");
        if (thrown instanceof CallbackThrew callback) {
            return Map.of("types", callback.types(), "message", message);
        }
        var types = new ArrayList<>();
        for (Class<?> type = thrown.getClass(); type != Object.class; type = type.getSuperclass()) {
            types.add(Wire.name(type));
        }
        return Map.of("types", types, "message", message);
    }

    @Override
    public String keep(Object object) {
        var id = "o" + ++made;
        held.put(id, object);
        return id;
    }

    @Override
    public Object held(String id) {
        return held.get(id);
    }

    @Override
    public Object invoke(String function, List<Object> arguments, Type result) {
        var request = answer("op", "invoke");
        request.put("function", function);
        request.put("arguments", arguments.stream().map(argument -> Wire.encode(argument, this)).collect(java.util.stream.Collectors.toCollection(ArrayList::new)));
        send(request);
        try {
            for (var line = reader.readLine(); line != null; line = reader.readLine()) {
                var message = message(line);
                if (message.containsKey("op")) {
                    answer(message);
                } else if (message.get("threw") instanceof Map<?, ?> threw) {
                    // Its own exception, when it was thrown here, so the code under test can catch it.
                    if (thrown instanceof RuntimeException own && describe(own).equals(threw)) {
                        throw own;
                    }
                    if (thrown instanceof Error own && describe(own).equals(threw)) {
                        throw own;
                    }
                    var types = new ArrayList<Object>((List<?>) threw.get("types"));
                    throw new CallbackThrew(types, (String) threw.get("message"));
                } else {
                    return result == void.class ? null : Wire.decode(message.get("value"), result, this);
                }
            }
        } catch (IOException gone) {
            // Handled as the end of its messages is.
        }
        Runtime.getRuntime().halt(1);
        return null;
    }

    private List<Overload> bind(String name) {
        return members.computeIfAbsent(name, Backend::find);
    }

    /** {@code shop.Cart.total} is a member of the class shop.Cart, or the constructors of shop.Cart.total. */
    private static List<Overload> find(String name) {
        var found = new ArrayList<Overload>();
        int dot = name.lastIndexOf('.');
        var owner = dot < 0 ? null : type(name.substring(0, dot));
        if (owner != null) {
            var own = name.substring(dot + 1);
            Arrays.stream(owner.getMethods())
                .filter(method -> method.getName().equals(own) && !method.isBridge())
                .forEach(method -> found.add(new Overload(method, !Modifier.isStatic(method.getModifiers()), owner)));
            Arrays.stream(owner.getDeclaredMethods())
                .filter(method -> method.getName().equals(own) && !method.isSynthetic() && (method.getModifiers() & (Modifier.PUBLIC | Modifier.PRIVATE)) == 0)
                .forEach(method -> found.add(new Overload(method, !Modifier.isStatic(method.getModifiers()), owner)));
            if (found.isEmpty()) {
                Arrays.stream(owner.getFields()).filter(field -> field.getName().equals(own))
                    .forEach(field -> found.add(new Overload(field, !Modifier.isStatic(field.getModifiers()), owner)));
            }
        }
        var made = found.isEmpty() ? type(name) : null;
        if (made != null && !Modifier.isAbstract(made.getModifiers())) {
            Arrays.stream(made.getDeclaredConstructors()).filter(constructor -> !Modifier.isPrivate(constructor.getModifiers()) && !constructor.isSynthetic())
                .forEach(constructor -> found.add(new Overload(constructor, false, made)));
        }
        // Reflection gives overloads in no order; a claim's messages list them in one.
        found.sort(Comparator.comparing(overload -> overload.target().toString()));
        for (var overload : found) {
            ((java.lang.reflect.AccessibleObject) overload.target()).trySetAccessible();
        }
        return found;
    }

    /** A class by its dotted name, a nested one included: {@code shop.Cart.Line} is {@code shop.Cart$Line}. */
    private static Class<?> type(String name) {
        for (var path = name; ; path = path.substring(0, path.lastIndexOf('.')) + "$" + path.substring(path.lastIndexOf('.') + 1)) {
            try {
                return Class.forName(path);
            } catch (ClassNotFoundException | LinkageError missing) {
                if (path.lastIndexOf('.') < 0) {
                    return null;
                }
            }
        }
    }

    /** What each argument is decoded as, the receiver first. */
    private static List<Type> types(Overload overload) {
        var types = new ArrayList<Type>();
        if (overload.receiver()) {
            types.add(overload.owner());
        }
        if (overload.target() instanceof Executable executable) {
            types.addAll(Arrays.asList(executable.getGenericParameterTypes()));
        }
        return types;
    }

    /** A type as Java writes it, by its own name and in full: an int and a long are both an int to a claim. */
    private static List<String> spelled(Type type) {
        var full = type.getTypeName().replace('$', '.');
        return List.of(full.replaceAll("\\w+\\.(?=\\w)", ""), full);
    }

    private static Map<String, Object> signature(Overload overload) {
        var parameters = new ArrayList<Object>();
        if (overload.receiver()) {
            parameters.add(Map.of("name", "this", "type", Wire.name(overload.owner())));
        }
        if (overload.target() instanceof Executable executable) {
            var types = executable.getGenericParameterTypes();
            Parameter[] named = executable.getParameters();
            for (int i = 0; i < types.length; i++) {
                boolean variadic = executable.isVarArgs() && i == types.length - 1;
                var type = variadic && types[i] instanceof Class<?> array ? array.getComponentType() : types[i];
                parameters.add(Map.of("name", named[i].getName(), "type", variadic && type == types[i] ? "dyn" : Wire.spell(type), "variadic", variadic, "spelled", spelled(type)));
            }
        }
        var target = overload.target();
        var result = target instanceof Method method ? method.getGenericReturnType() : target instanceof Field field ? field.getGenericType() : overload.owner();
        return Map.of("parameters", parameters, "result", target instanceof Constructor<?> ? Wire.name(overload.owner())
            : CompletionStage.class.isAssignableFrom(Wire.raw(result)) ? Wire.spell(Wire.argument(result, 0)) : Wire.spell(result));
    }
}
