<?php

declare(strict_types=1);

final class NotFound extends Exception
{
}

final class Shop
{
    private const PRICES = ['tea' => 250, 'mug' => 650];

    /**
     * What one item costs.
     *
     * ```claims
     * Shop.price
     *     "tea" -- price() --> 250
     *     "hat" -- price() --> throws NotFound
     * ```
     */
    public static function price(string $name): int
    {
        return self::PRICES[$name] ?? throw new NotFound($name);
    }

    /** @param list<string> $names */
    public static function total(array $names, callable $discount): int
    {
        return array_sum(array_map(fn (string $name): int => $discount(self::price($name)), $names));
    }

    /** @param list<string> $names */
    public static function receipt(array $names, callable $line): void
    {
        foreach ($names as $name) {
            $line($name, self::price($name));
        }
    }
}

final class Cart
{
    /** @param list<string> $names */
    public function __construct(public readonly string $owner, public readonly array $names = [])
    {
    }

    public function add(string $name): self
    {
        return new self($this->owner, [...$this->names, $name]);
    }

    public function total(): int
    {
        return Shop::total($this->names, fn (int $price): int => $price);
    }
}
