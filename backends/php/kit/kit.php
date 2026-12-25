<?php

// The conformance kit's library in PHP: what backends/conformance claims.

declare(strict_types=1);

final class DivideByZero extends Exception
{
}

final class Point
{
    public function __construct(public readonly int $x, public readonly int $y)
    {
    }

    public function translate(int $dx, int $dy): self
    {
        return new self($this->x + $dx, $this->y + $dy);
    }
}

final class Counter
{
    public function __construct(public int $count)
    {
    }

    public function increment(): int
    {
        return ++$this->count;
    }
}

final class Kit
{
    public const version = '1.0';

    public static function echo(mixed $value): mixed
    {
        return $value;
    }

    public static function add(int $a, int $b): int
    {
        return $a + $b;
    }

    public static function scale(float $x, float $by = 2.0): float
    {
        return $x * $by;
    }

    public static function join(string $separator, string ...$parts): string
    {
        return implode($separator, $parts);
    }

    public static function describe(int|string $value): string
    {
        return is_int($value) ? 'int' : 'string';
    }

    public static function divide(int $a, int $b): int
    {
        return $b === 0 ? throw new DivideByZero("$a / 0") : intdiv($a, $b);
    }

    /** @return list<string> */
    public static function split(string $text, string $separator = ','): array
    {
        return explode($separator, $text);
    }

    /**
     * @param list<string> $words
     * @return array<string, int>
     */
    public static function tally(array $words): array
    {
        return array_count_values($words);
    }

    /** @param callable(int): int $f */
    public static function apply(int $x, callable $f): int
    {
        return $f($x);
    }

    /** @param callable(int, int): int $f */
    public static function combine(int $x, int $y, callable $f): int
    {
        return $f($x, $y);
    }

    /**
     * @param list<int> $items
     * @param callable(int): int $f
     * @return list<int>
     */
    public static function map(array $items, callable $f): array
    {
        return array_map($f, $items);
    }

    /**
     * @param list<int> $items
     * @param callable(int): void $visit
     */
    public static function each(array $items, callable $visit): void
    {
        foreach ($items as $item) {
            $visit($item);
        }
    }

    public static function orElse(?int $value, callable $fallback): int
    {
        return $value ?? $fallback();
    }

    public static function shout(string $text): string
    {
        echo $text, "\n", $text;
        return strtoupper($text);
    }

    public static function exit(int $code): never
    {
        exit($code);
    }

    public static function sleep(int $milliseconds): int
    {
        usleep($milliseconds * 1000);
        return $milliseconds;
    }
}
