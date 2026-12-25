<?php

declare(strict_types=1);

namespace Proofmark;

/** The PHP backend: binds a claim's member to a method, a function or a constant and calls it (docs/18-backends.md). */
final class Backend
{
    private const PROTOCOL = 1;
    private const RECORD = "\x1e";

    /** @var array<string, ?Member> */
    private array $members = [];

    /** @var array<string, object> */
    private array $held = [];

    private ?\Throwable $thrown = null;

    private int $made = 0;

    /**
     * @param resource $reader
     * @param resource $writer
     */
    public function __construct(private $reader, private $writer)
    {
    }

    /** Answers requests until the engine closes the stream. */
    public function serve(): void
    {
        while (($request = $this->receive()) !== null) {
            $this->answer($request);
        }
    }

    private function receive(): ?object
    {
        $line = fgets($this->reader);
        return $line === false ? null : json_decode($line, false, 1024, JSON_THROW_ON_ERROR);
    }

    /** @param array<string, mixed> $message */
    private function send(array $message): void
    {
        // The code under test may have printed without ending its line; a message starts at its own mark.
        while (ob_get_level() > 0) {
            ob_end_flush();
        }
        fwrite($this->writer, self::RECORD . json_encode($message, JSON_THROW_ON_ERROR | JSON_UNESCAPED_SLASHES, 1024) . "\n");
        fflush($this->writer);
    }

    private function answer(object $request): void
    {
        try {
            $answer = $this->respond($request);
        } catch (Unfit $unfit) {
            $answer = ['refused' => $unfit->getMessage()];
        } catch (\Throwable $fault) {
            $answer = ['error' => $fault::class . ': ' . $fault->getMessage()];
        }
        $this->send($answer);
    }

    /** @return array<string, mixed> */
    private function respond(object $request): array
    {
        switch ($request->op) {
            case 'hello':
                return ['hello' => ['protocol' => self::PROTOCOL, 'language' => 'PHP', 'comments' => ['files' => ['.php']]]];
            case 'bind':
                $member = $this->bind($request->member);
                return ['bound' => $member === null ? [] : [$this->signature($member)]];
            case 'call':
                return $this->call($this->bind($request->member), array_map($this->decode(...), $request->arguments));
            case 'show':
                return ['value' => $this->encode($this->decode($request->object))];
            case 'equal':
                return ['value' => $this->decode($request->left) == $this->decode($request->right)];
            case 'reset':
                $this->held = [];
                $this->thrown = null;
                return ['value' => null];
            default:
                return ['error' => "there is no op '{$request->op}'"];
        }
    }

    /**
     * @param list<mixed> $values
     * @return array<string, mixed>
     */
    private function call(Member $member, array $values): array
    {
        $arguments = [];
        $skipped = false;
        $offset = $member->receiver === null ? 0 : 1;
        foreach ($values as $i => $value) {
            if ($value === Wire::absent()) {
                $skipped = true;
            } elseif ($skipped) {
                // Past an argument left out, the rest go by name.
                $arguments[$member->parameters[$i - $offset]->getName()] = $value;
            } else {
                $arguments[] = $value;
            }
        }
        try {
            // A generator runs as it is read, so what it throws is the member's.
            return ['value' => $this->encode(($member->call)(...$arguments))];
        } catch (Unfit $unfit) {
            throw $unfit;
        } catch (\Throwable $thrown) {
            $this->thrown = $thrown;
            return ['threw' => $this->describe($thrown)];
        }
    }

    /** @return array{types: list<string>, message: string} */
    private function describe(\Throwable $thrown): array
    {
        return $thrown instanceof CallbackThrew
            ? ['types' => $thrown->types, 'message' => $thrown->getMessage()]
            : ['types' => array_map(self::name(...), [$thrown::class, ...array_values(class_parents($thrown)), ...array_values(class_implements($thrown))]), 'message' => $thrown->getMessage()];
    }

    /** @param list<mixed> $arguments */
    private function invoke(string $function, array $arguments): mixed
    {
        $this->send(['op' => 'invoke', 'function' => $function, 'arguments' => array_map($this->encode(...), $arguments)]);
        while (($message = $this->receive()) !== null) {
            if (isset($message->op)) {
                $this->answer($message);
            } elseif (isset($message->threw)) {
                $threw = (array) $message->threw;
                // Its own exception, when it was thrown here, so the code under test can catch it.
                throw $this->thrown !== null && $this->describe($this->thrown) === ['types' => $threw['types'], 'message' => $threw['message']]
                    ? $this->thrown
                    : new CallbackThrew($threw['types'], $threw['message']);
            } else {
                return $this->decode($message->value);
            }
        }
        exit(1);
    }

    private function encode(mixed $value): mixed
    {
        return Wire::encode($value, function (object $object): array {
            $id = 'o' . ++$this->made;
            $this->held[$id] = $object;
            return [$id, self::name($object::class)];
        });
    }

    private function decode(mixed $json): mixed
    {
        return Wire::decode($json, fn (string $id): \Closure => fn (mixed ...$arguments): mixed => $this->invoke($id, array_values($arguments)), $this->held);
    }

    /** A class as a claim names it: `Shop\Cart` is `Shop.Cart`. */
    private static function name(string $class): string
    {
        return str_replace('\\', '.', $class);
    }

    private function bind(string $name): ?Member
    {
        return array_key_exists($name, $this->members) ? $this->members[$name] : $this->members[$name] = $this->member($name);
    }

    /** `Shop.Cart.total` is a member of the class Shop\Cart, the class or function Shop\Cart\total, or a constant. */
    private function member(string $name): ?Member
    {
        $path = str_replace('.', '\\', $name);
        $at = strrpos($path, '\\');
        $owner = $at === false ? '' : substr($path, 0, $at);
        $own = $at === false ? $path : substr($path, $at + 1);
        if ($owner !== '' && (class_exists($owner) || interface_exists($owner) || enum_exists($owner))) {
            $class = new \ReflectionClass($owner);
            if ($class->hasMethod($own) && $class->getMethod($own)->isPublic()) {
                $method = $class->getMethod($own);
                return $method->isStatic()
                    ? new Member($method->getClosure(), $method->getParameters(), returns: $method->getReturnType())
                    : new Member(static fn (object $receiver, mixed ...$arguments): mixed => $receiver->$own(...$arguments), $method->getParameters(), $class->getName(), returns: $method->getReturnType());
            }
            if ($class->hasConstant($own)) {
                return new Member(static fn (): mixed => $class->getConstant($own));
            }
            if ($class->hasProperty($own) && $class->getProperty($own)->isStatic() && $class->getProperty($own)->isPublic()) {
                return new Member(static fn (): mixed => $class->getStaticPropertyValue($own));
            }
        }
        if (class_exists($path) && (new \ReflectionClass($path))->isInstantiable()) {
            $class = new \ReflectionClass($path);
            return new Member(static fn (mixed ...$arguments): object => new $path(...$arguments), $class->getConstructor()?->getParameters() ?? [], result: $class->getName());
        }
        if (function_exists($path)) {
            $function = new \ReflectionFunction($path);
            return new Member($path(...), $function->getParameters(), returns: $function->getReturnType());
        }
        return defined($path) ? new Member(static fn (): mixed => constant($path)) : null;
    }

    /** @return array<string, mixed> */
    private function signature(Member $member): array
    {
        $receiver = $member->receiver === null ? [] : [['name' => 'this', 'type' => self::name($member->receiver)]];
        $parameters = array_map(fn (\ReflectionParameter $parameter): array => [
            'name' => $parameter->getName(),
            'type' => $this->type($parameter->getType(), $parameter->getDeclaringClass()),
            'optional' => $parameter->isOptional() && !$parameter->isVariadic(),
            'variadic' => $parameter->isVariadic(),
        ], $member->parameters);
        return [
            'parameters' => [...$receiver, ...$parameters],
            'result' => $member->result === null ? $this->type($member->returns, null) : self::name($member->result),
        ];
    }

    private function type(?\ReflectionType $type, ?\ReflectionClass $within): string
    {
        if (!$type instanceof \ReflectionNamedType) {
            return 'dyn';
        }
        $spelled = match ($type->getName()) {
            'int' => 'int',
            'float' => 'double',
            'bool', 'true', 'false' => 'bool',
            // PHP's strings are bytes too, so a parameter may take either.
            'string' => $within === null && !$type->allowsNull() ? 'dyn' : 'string',
            'void', 'null' => 'null',
            'callable', \Closure::class => 'function',
            default => 'dyn',
        };
        if ($spelled === 'dyn' && !$type->isBuiltin() && class_exists($type->getName()) && !is_a($type->getName(), \DateTimeInterface::class, true)) {
            $spelled = self::name($type->getName());
        }
        return $type->allowsNull() && !in_array($spelled, ['dyn', 'null'], true) ? "$spelled?" : $spelled;
    }
}
