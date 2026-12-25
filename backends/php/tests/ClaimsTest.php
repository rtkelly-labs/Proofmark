<?php

declare(strict_types=1);

use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\TestCase;
use Proofmark\Claims;

/** The shared example as a PHP project tests it, and what the data provider gives for claims that don't pass. */
final class ClaimsTest extends TestCase
{
    /** @return array<string, array{object}> */
    public static function shop(): array
    {
        return Claims::run(['../example/shop.claims'], ['example/shop.php'], dirname(__DIR__));
    }

    #[DataProvider('shop')]
    public function testClaim(object $claim): void
    {
        self::assertSame('passed', $claim->outcome, "$claim->code $claim->message");
    }

    public function testAClaimThatDoesNotHoldSaysWhy(): void
    {
        $results = self::made("Shop.price\n    \"tea\" -- price() --> 300\n    \"tea\" -- cost() --> 250\n");

        [[$fails], [$refused]] = array_values($results);
        self::assertSame(['failed', 'PM0501'], [$fails->outcome, $fails->code]);
        self::assertStringContainsString('it gave 250', $fails->message);
        self::assertSame(['refused', 'PM1004'], [$refused->outcome, $refused->code]);
    }

    public function testAFileWithNoClaimsIsAnError(): void
    {
        $this->expectExceptionMessage('has no claims');
        self::made("# Nothing yet.\n");
    }

    public function testARunThatCanNotStartIsAnError(): void
    {
        $this->expectExceptionMessage('failed with exit code 2');
        Claims::run(['missing.claims'], ['example/shop.php'], dirname(__DIR__));
    }

    /** @return array<string, array{object}> */
    private static function made(string $text): array
    {
        $file = sys_get_temp_dir() . '/proofmark-' . getmypid() . '.claims';
        file_put_contents($file, $text);
        try {
            return Claims::run([$file], ['example/shop.php'], dirname(__DIR__));
        } finally {
            unlink($file);
        }
    }
}
