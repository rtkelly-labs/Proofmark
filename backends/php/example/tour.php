<?php

declare(strict_types=1);

// A tour of claims in PHP: every claim in these comments is run.

final class NoShares extends Exception
{
}

final class GaveUp extends Exception
{
}

final class Overdrawn extends Exception
{
}

/**
 * A title as a link has it.
 *
 * ```claims
 * "Hello, World" -- slug() --> "hello-world"
 * "  two   words  " -- slug() --> "two-words"
 * "" -- slug() --> ""
 * ```
 */
function slug(string $title): string
{
    return implode('-', preg_split('/[^a-z0-9]+/', strtolower($title), -1, PREG_SPLIT_NO_EMPTY));
}

/**
 * Shares an amount out; the first shares take what is left over.
 *
 * ```claims
 * (bill = 100)
 * bill, 4 -- share() --> [25, 25, 25, 25]
 * bill, 3 -- share() --> [34, _, 33]
 * bill, 3 -- share().size() --> 3
 * bill, 0 -- share() --> throws NoShares
 * cents: 11, ways: 4 -- share() -->
 *     [3, 3, 3, 2]
 * ```
 *
 * @return list<int>
 */
function share(int $cents, int $ways): array
{
    if ($ways < 1) {
        throw new NoShares();
    }

    return array_map(fn (int $i): int => intdiv($cents, $ways) + ($i < $cents % $ways ? 1 : 0), range(0, $ways - 1));
}

/**
 * Sends until it works, and gives the attempt that did.
 *
 * ```claims
 * 3 -- retry(attempt => true) --> 1
 * 3 -- retry(attempt => attempt == 2) --> 2
 * 3 -- retry(attempt => false) --> throws GaveUp
 * ```
 */
function retry(int $times, callable $send): int
{
    for ($attempt = 1; $attempt <= $times; $attempt++) {
        if ($send($attempt)) {
            return $attempt;
        }
    }

    throw new GaveUp();
}

/**
 * Sends to each name. The claims define `send` nowhere, so it stands in and records its calls.
 *
 * ```claims
 * ["ada", "bob"] -- notify(send) --> send("bob") runs
 * [] -- notify(send) --> runs    (send not called)
 * ```
 *
 * @param list<string> $names
 */
function notify(array $names, callable $send): void
{
    foreach ($names as $name) {
        $send($name);
    }
}

final class Account
{
    public function __construct(public readonly string $owner, public readonly int $balance = 0)
    {
    }

    /**
     * The account with less in it.
     *
     * ```claims
     * (ada = Account("ada", 100))
     * ada -- withdraw(30) --> Account("ada", 70)
     * ada -- withdraw(30).withdraw(70).balance --> 0
     * ada -- withdraw(101) --> throws Overdrawn
     * ```
     *
     * It gives a new account, so this does not hold:
     *
     * ```claims fails
     * (ada = Account("ada", 100))
     * ada -- withdraw(30) --> ada
     * ```
     */
    public function withdraw(int $amount): self
    {
        return $amount > $this->balance ? throw new Overdrawn() : new self($this->owner, $this->balance - $amount);
    }
}
