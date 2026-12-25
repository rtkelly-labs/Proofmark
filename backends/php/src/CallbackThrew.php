<?php

declare(strict_types=1);

namespace Proofmark;

/** What a function the claim passed threw, when it was not thrown by this process. */
final class CallbackThrew extends \Exception
{
    /** @param list<string> $types */
    public function __construct(public readonly array $types, string $message)
    {
        parent::__construct($message);
    }
}
