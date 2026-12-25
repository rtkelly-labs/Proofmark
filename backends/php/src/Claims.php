<?php

declare(strict_types=1);

namespace Proofmark;

/** Runs claims from PHP: starts `proofmark run` over the PHP backend, and gives each claim as a data set. */
final class Claims
{
    /**
     * Each claim's result, named by its file, line and text: a PHPUnit data provider returns it, and the test asserts that
     * `outcome` is `passed`. `PROOFMARK` names the engine when it is not on the path.
     *
     * @param list<string> $paths
     * @param list<string> $files the files that load the code under test, such as vendor/autoload.php
     * @return array<string, array{object{file: string, line: int, column: int, member: string, claim: string, outcome: string, code: ?string, message: ?string}}>
     */
    public static function run(array $paths, array $files, ?string $directory = null): array
    {
        $engine = getenv('PROOFMARK') ?: 'proofmark';
        $command = [$engine, 'run', ...$paths, '--format', 'json', '--', PHP_BINARY, dirname(__DIR__) . '/bin/proofmark-php', ...$files];
        $process = proc_open($command, [1 => ['pipe', 'w']], $pipes, $directory);
        if ($process === false) {
            throw new \RuntimeException("$engine did not run; put proofmark on the path, or set PROOFMARK to it");
        }
        $output = stream_get_contents($pipes[1]);
        $status = proc_close($process);
        if (!in_array($status, [0, 1], true)) {
            throw new \RuntimeException("proofmark run failed with exit code $status");
        }
        $results = [];
        foreach (json_decode($output, false, 512, JSON_THROW_ON_ERROR)->claims as $claim) {
            $results["{$claim->file}:{$claim->line} {$claim->claim}"] = [$claim];
        }
        return $results !== [] ? $results : throw new \RuntimeException(implode(', ', $paths) . ' has no claims');
    }
}
