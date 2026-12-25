//! The shared example in Rust: what ../example claims.

use std::fmt;

use proofmark::{object, Registry};

#[derive(Debug)]
struct NotFound;

impl std::error::Error for NotFound {}

impl fmt::Display for NotFound {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str("not found")
    }
}

/// What one item costs.
///
/// ```claims
/// Shop.price
///     "tea" -- price() --> 250
///     "hat" -- price() --> throws NotFound
/// ```
fn price(name: String) -> Result<i64, NotFound> {
    match name.as_str() {
        "tea" => Ok(250),
        "mug" => Ok(650),
        _ => Err(NotFound),
    }
}

fn total(names: Vec<String>, discount: Box<dyn Fn(i64) -> i64>) -> Result<i64, NotFound> {
    names.into_iter().map(|name| price(name).map(&discount)).sum()
}

fn receipt(names: Vec<String>, line: Box<dyn Fn(String, i64)>) -> Result<(), NotFound> {
    names.into_iter().try_for_each(|name| price(name.clone()).map(|price| line(name, price)))
}

#[derive(Clone, PartialEq)]
struct Cart {
    owner: String,
    names: Vec<String>,
}

impl Cart {
    fn add(&self, name: String) -> Cart {
        Cart { owner: self.owner.clone(), names: [self.names.as_slice(), &[name]].concat() }
    }

    fn total(&self) -> Result<i64, NotFound> {
        total(self.names.clone(), Box::new(|price| price))
    }
}

object!(Cart { owner, names });

fn main() {
    let mut shop = Registry::new();
    shop.function("Shop.price", ["name"], price)
        .function("Shop.total", ["names", "discount"], total)
        .function("Shop.receipt", ["names", "line"], receipt)
        .function("Cart", ["owner", "names"], |owner: String, names: Option<Vec<String>>| Cart { owner, names: names.unwrap_or_default() })
        .method("Cart.add", ["name"], Cart::add)
        .method("Cart.total", [], Cart::total);
    proofmark::claims(shop, &["../example/shop.claims", "example/shop.rs"]);
}
