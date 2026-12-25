<?php

declare(strict_types=1);

namespace Proofmark;

/** A member a claim names: how to call it, its parameters, and the type of its receiver or of what it makes. */
final class Member
{
    /** @param list<\ReflectionParameter> $parameters */
    public function __construct(
        public readonly \Closure $call,
        public readonly array $parameters = [],
        public readonly ?string $receiver = null,
        public readonly ?string $result = null,
        public readonly ?\ReflectionType $returns = null,
    ) {
    }
}
