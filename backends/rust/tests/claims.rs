//! The crate's own claims, run as a user's test target runs theirs.

use std::collections::BTreeMap;
use std::fmt;
use std::time::{Duration, SystemTime};

use proofmark::{object, Bytes, Registry};

#[derive(Debug)]
enum ShopError {
    NotFound(String),
    Empty,
}

impl fmt::Display for ShopError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            ShopError::NotFound(name) => write!(f, "no {name}"),
            ShopError::Empty => f.write_str("no name"),
        }
    }
}

#[derive(Clone, PartialEq)]
struct Cart {
    owner: String,
    items: BTreeMap<String, i64>,
}

impl Cart {
    fn add(&mut self, item: String, count: i64) -> i64 {
        let held = self.items.entry(item).or_default();
        *held += count;
        *held
    }

    fn each(&self, visit: Box<dyn Fn(String)>) {
        self.items.keys().cloned().for_each(visit);
    }
}

object!(Cart { owner, items });

fn price(name: String) -> Result<i64, ShopError> {
    match name.as_str() {
        "" => Err(ShopError::Empty),
        "tea" => Ok(250),
        _ => Err(ShopError::NotFound(name)),
    }
}

fn fallback(find: Box<dyn Fn() -> Result<i64, ShopError>>) -> String {
    match find() {
        Ok(price) => price.to_string(),
        Err(ShopError::NotFound(_)) => "NotFound".into(),
        Err(ShopError::Empty) => "Empty".into(),
    }
}

fn main() {
    let mut shop = Registry::new();
    shop.function("Shop.price", ["name"], price)
        .function("Shop.parse", ["text"], |text: String| text.parse::<i64>().map_err(Box::<dyn std::error::Error>::from))
        .function("Shop.fallback", ["find"], fallback)
        .function("Shop.at", ["items", "index"], |items: Vec<i64>, index: usize| items[index])
        .function("Shop.pair", ["n"], |n: i64| (n, n.to_string()))
        .function("Shop.small", ["n"], |n: i8| n.checked_add(1).expect("no room"))
        .function("Shop.later", ["time", "by"], |time: SystemTime, by: Duration| time + by)
        .function("Shop.bytes", ["bytes"], |bytes: Bytes| bytes.0.len())
        .function("Shop.width", ["value"], |_: i32| 32)
        .function("Shop.width", ["value"], |_: i64| 64)
        .function("Shop.width", ["value"], |value: Option<String>| value.map_or(0, |text| text.len()))
        .function("Cart", ["owner"], |owner: String| Cart { owner, items: BTreeMap::new() })
        .method_mut("Cart.add", ["item", "count"], Cart::add)
        .method("Cart.each", ["visit"], Cart::each);
    proofmark::claims(shop, &["claims"]);
}
