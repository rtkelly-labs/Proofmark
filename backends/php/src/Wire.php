<?php

declare(strict_types=1);

namespace Proofmark;

/** The values that cross between the engine and PHP, as docs/18-backends.md defines them. */
final class Wire
{
    /** What an optional argument the claim left out decodes to. */
    public static function absent(): object
    {
        static $absent = new \stdClass();
        return $absent;
    }

    /**
     * The JSON for a value. A PHP array is a list when its keys count from 0, so an empty map crosses as an empty list,
     * and a string that is not UTF-8 crosses as bytes.
     *
     * @param \Closure(object): array{string, string} $handle keeps an object here and gives its id and its type's name
     * @param list<object> $within the objects this value is a field of
     */
    public static function encode(mixed $value, \Closure $handle, array $within = []): mixed
    {
        $inner = static fn (mixed $item): mixed => self::encode($item, $handle, $within);
        return match (true) {
            $value === null, is_bool($value) => $value,
            is_int($value) => ['int' => (string) $value],
            is_float($value) => ['double' => self::double($value)],
            is_string($value) => preg_match('//u', $value) === 1 ? $value : ['bytes' => base64_encode($value)],
            is_array($value) && array_is_list($value) => array_map($inner, $value),
            is_array($value) => ['map' => array_map(static fn (mixed $key, mixed $item): array => [$inner($key), $inner($item)], array_keys($value), $value)],
            $value instanceof \DateTimeInterface => ['timestamp' => \DateTimeImmutable::createFromInterface($value)->setTimezone(new \DateTimeZone('UTC'))->format('Y-m-d\TH:i:s.u\Z')],
            $value instanceof \Traversable => array_map($inner, iterator_to_array($value, false)),
            is_object($value) => self::object($value, $handle, $within),
            default => throw new Unfit(get_debug_type($value) . ' has no claim value; claim a part of it'),
        };
    }

    /**
     * The value of some JSON.
     *
     * @param \Closure(string): \Closure $callback makes a function for a handle
     * @param array<string, object> $held the objects kept here
     */
    public static function decode(mixed $json, \Closure $callback, array $held): mixed
    {
        $inner = static fn (mixed $item): mixed => self::decode($item, $callback, $held);
        if (is_array($json)) {
            return array_map($inner, $json);
        }
        if (!is_object($json)) {
            return $json;
        }
        $body = current((array) $json);
        return match (key((array) $json)) {
            'int' => (int) $body,
            'uint' => (string) (int) $body === $body ? (int) $body : throw new Unfit("$body is past PHP's 64-bit int"),
            'double' => match ($body) {
                'NaN' => NAN,
                'Infinity' => INF,
                '-Infinity' => -INF,
                default => (float) $body,
            },
            'bytes' => base64_decode($body),
            'map' => array_combine(array_map(self::key(...), array_map($inner, array_column($body, 0))), array_map($inner, array_column($body, 1))),
            'timestamp' => new \DateTimeImmutable($body),
            // PHP counts time in seconds.
            'duration' => (float) rtrim($body, 's'),
            'function' => $callback($body),
            'object' => $held[$body],
            'absent' => self::absent(),
            default => throw new \UnexpectedValueException(json_encode($json) . ' is no value of this protocol'),
        };
    }

    private static function key(mixed $key): int|string
    {
        return is_int($key) || is_string($key) ? $key : throw new Unfit('a PHP array has no ' . get_debug_type($key) . ' key');
    }

    private static function double(float $value): string
    {
        return match (true) {
            is_nan($value) => 'NaN',
            is_infinite($value) => $value > 0 ? 'Infinity' : '-Infinity',
            default => var_export($value, true),
        };
    }

    /**
     * @param \Closure(object): array{string, string} $handle
     * @param list<object> $within
     * @return array<string, mixed>
     */
    private static function object(object $value, \Closure $handle, array $within): array
    {
        if (in_array($value, $within, true)) {
            throw new Unfit('a value that holds itself has no claim value; claim a part of it');
        }
        [$id, $type] = $handle($value);
        $json = ['object' => $id, 'type' => $type];
        try {
            // Its public properties, which an outcome can read.
            $fields = (static fn (object $of): array => get_object_vars($of))->bindTo(null, null)($value);
            $view = array_map(static fn (string $name, mixed $field): array => [$name, self::encode($field, $handle, [...$within, $value])], array_map(strval(...), array_keys($fields)), $fields);
            return $view === [] ? $json : [...$json, 'view' => ['map' => $view]];
        } catch (Unfit) {
            // It holds itself, or more than a claim can: it still crosses, without its fields.
            return $json;
        }
    }
}
