// A tour of claims in JavaScript: every claim in these comments is run.

/**
 * A title as a link has it.
 *
 * @example <caption>With no arrow, an ordinary example</caption>
 * const link = `/posts/${slug(title)}`;
 *
 * @example
 * "Hello, World" -- slug() --> "hello-world"
 * "  two   words  " -- slug() --> "two-words"
 * "" -- slug() --> ""
 */
export function slug(title) {
  return (title.toLowerCase().match(/[a-z0-9]+/g) ?? []).join("-");
}

export class NoShares extends Error {}

/**
 * Shares an amount out; the first shares take what is left over.
 *
 * @example
 * (bill = 100)
 * bill, 4 -- share() --> [25, 25, 25, 25]
 * bill, 3 -- share() --> [34, _, 33]
 * bill, 3 -- share().size() --> 3
 * bill, 0 -- share() --> throws NoShares
 * cents: 11, ways: 4 -- share() -->
 *   [3, 3, 3, 2]
 */
export function share(cents, ways) {
  if (ways < 1) throw new NoShares(`${ways}`);
  return Array.from({ length: ways }, (_, i) => Math.floor(cents / ways) + (i < cents % ways ? 1 : 0));
}

export class GaveUp extends Error {}

/**
 * Sends until it works, and gives the attempt that did.
 *
 * @example
 * 3 -- retry(attempt => true) --> 1
 * 3 -- retry(attempt => attempt == 2) --> 2
 * 3 -- retry(attempt => false) --> throws GaveUp
 */
export function retry(times, send) {
  for (let attempt = 1; attempt <= times; attempt++) if (send(attempt)) return attempt;
  throw new GaveUp(`${times}`);
}

/**
 * Sends to each name. The claims define `send` nowhere, so it stands in and records its calls.
 *
 * @example
 * ["ada", "bob"] -- notify(send) --> send("bob") runs
 * [] -- notify(send) --> runs    (send not called)
 */
export function notify(names, send) {
  for (const name of names) send(name);
}

export class Overdrawn extends Error {}

export class Account {
  constructor(owner, balance = 0) {
    this.owner = owner;
    this.balance = balance;
  }

  /**
   * The account with less in it.
   *
   * @example
   * (ada = Account("ada", 100))
   * ada -- withdraw(30) --> Account("ada", 70)
   * ada -- withdraw(30).withdraw(70).balance --> 0
   * ada -- withdraw(101) --> throws Overdrawn
   *
   * @example <caption>It gives a new account, so this does not hold</caption>
   * ```claims fails
   * (ada = Account("ada", 100))
   * ada -- withdraw(30) --> ada
   * ```
   */
  withdraw(amount) {
    if (amount > this.balance) throw new Overdrawn(this.owner);
    return new Account(this.owner, this.balance - amount);
  }
}
