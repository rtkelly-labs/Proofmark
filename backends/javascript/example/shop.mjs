const prices = { tea: 250, mug: 650 };

export class NotFound extends Error {}

export class Shop {
  /**
   * What one item costs.
   *
   * ```claims
   * Shop.price
   *     "tea" -- price() --> 250
   *     "hat" -- price() --> throws NotFound
   * ```
   */
  static price(name) {
    if (!(name in prices)) throw new NotFound(name);
    return prices[name];
  }

  static total(names, discount) {
    return names.reduce((sum, name) => sum + discount(Shop.price(name)), 0);
  }

  static receipt(names, line) {
    for (const name of names) line(name, Shop.price(name));
  }
}

export class Cart {
  constructor(owner, names = []) {
    this.owner = owner;
    this.names = names;
  }

  add(name) {
    return new Cart(this.owner, [...this.names, name]);
  }

  total() {
    return Shop.total(this.names, (price) => price);
  }
}
