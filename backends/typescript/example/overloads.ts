// One name for two things: which overload a comment's claims are about.

/**
 * The digits it takes.
 *
 * @example
 * 1234 -- width() --> "4 digits"
 *
 * @example
 * A text is the other overload's, whatever would run:
 *
 * ```claims refuses PM1005
 * "tea" -- width() --> "3 letters"
 * ```
 */
export function width(value: number): string;

/**
 * The letters it takes.
 *
 * @example
 * "tea" -- width() --> "3 letters"
 * "tea" -- width("chars") --> "3 chars"
 */
export function width(value: string, unit?: string): string;

/**
 * How wide a value is. What runs for every overload is documented for all of them.
 *
 * @example
 * 1234 -- width() --> "4 digits"
 * "tea" -- width() --> "3 letters"
 */
export function width(value: number | string, unit?: string): string {
  return `${String(value).length} ${unit ?? (typeof value === "number" ? "digits" : "letters")}`;
}
