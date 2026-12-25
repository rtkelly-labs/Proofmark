package proofmark;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** The JSON the protocol uses: objects as maps, arrays as lists, text, truths and null; Java's library has none. */
final class Json {
    private final String text;
    private int at;

    private Json(String text) {
        this.text = text;
    }

    static Object read(String text) {
        return new Json(text).value();
    }

    static String write(Object value) {
        var out = new StringBuilder();
        write(value, out);
        return out.toString();
    }

    private Object value() {
        space();
        char next = text.charAt(at);
        switch (next) {
            case '{' -> {
                var object = new LinkedHashMap<String, Object>();
                for (at++; !closes('}'); ) {
                    String name = string();
                    space();
                    at++;
                    object.put(name, value());
                }
                return object;
            }
            case '[' -> {
                var array = new ArrayList<Object>();
                for (at++; !closes(']'); ) {
                    array.add(value());
                }
                return array;
            }
            case '"' -> {
                return string();
            }
            case 't' -> {
                at += 4;
                return true;
            }
            case 'f' -> {
                at += 5;
                return false;
            }
            case 'n' -> {
                at += 4;
                return null;
            }
            default -> {
                int start = at;
                while (at < text.length() && "+-.eE0123456789".indexOf(text.charAt(at)) >= 0) {
                    at++;
                }
                return Integer.valueOf(text.substring(start, at));
            }
        }
    }

    /** Whether the list closes here; else past the comma, at its next item. */
    private boolean closes(char close) {
        space();
        if (text.charAt(at) == ',') {
            at++;
            space();
        }
        if (text.charAt(at) != close) {
            return false;
        }
        at++;
        return true;
    }

    private void space() {
        while (text.charAt(at) == ' ') {
            at++;
        }
    }

    private String string() {
        var out = new StringBuilder();
        for (at++; text.charAt(at) != '"'; at++) {
            char next = text.charAt(at);
            if (next != '\\') {
                out.append(next);
                continue;
            }
            at++;
            switch (text.charAt(at)) {
                case 'b' -> out.append('\b');
                case 'f' -> out.append('\f');
                case 'n' -> out.append('\n');
                case 'r' -> out.append('\r');
                case 't' -> out.append('\t');
                case 'u' -> {
                    out.append((char) Integer.parseInt(text.substring(at + 1, at + 5), 16));
                    at += 4;
                }
                default -> out.append(text.charAt(at));
            }
        }
        at++;
        return out.toString();
    }

    private static void write(Object value, StringBuilder out) {
        if (value instanceof Map<?, ?> object) {
            String before = "{";
            for (var entry : object.entrySet()) {
                out.append(before);
                write(entry.getKey(), out);
                out.append(':');
                write(entry.getValue(), out);
                before = ",";
            }
            out.append(object.isEmpty() ? "{}" : "}");
        } else if (value instanceof List<?> array) {
            String before = "[";
            for (var item : array) {
                out.append(before);
                write(item, out);
                before = ",";
            }
            out.append(array.isEmpty() ? "[]" : "]");
        } else if (value instanceof String string) {
            out.append('"');
            for (int i = 0; i < string.length(); i++) {
                char next = string.charAt(i);
                if (next == '"' || next == '\\') {
                    out.append('\\').append(next);
                } else if (next < ' ' || Character.isSurrogate(next)) {
                    out.append(String.format("\\u%04x", (int) next));
                } else {
                    out.append(next);
                }
            }
            out.append('"');
        } else {
            out.append(value);
        }
    }
}
