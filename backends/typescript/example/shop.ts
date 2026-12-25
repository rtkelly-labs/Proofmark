const prices: Record<string, number> = { tea: 250, mug: 650 };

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
  static price(name: string): number {
    if (!(name in prices)) throw new NotFound(name);
    return prices[name];
  }

  static total(names: string[], discount: (price: number) => number): number {
    return names.reduce((sum, name) => sum + discount(Shop.price(name)), 0);
  }

  static receipt(names: string[], line: (name: string, price: number) => void): void {
    for (const name of names) line(name, Shop.price(name));
  }
}

export class Cart {
  readonly owner: string;
  readonly names: string[];

  constructor(owner: string, names: string[] = []) {
    this.owner = owner;
    this.names = names;
  }

  add(name: string): Cart {
    return new Cart(this.owner, [...this.names, name]);
  }

  total(): number {
    return Shop.total(this.names, (price) => price);
  }
}
