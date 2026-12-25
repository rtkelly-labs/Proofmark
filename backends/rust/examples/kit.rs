//! The conformance kit's library in Rust, as a backend of its own: what backends/conformance claims.

use std::collections::BTreeMap;
use std::io::Write;
use std::thread;
use std::time::Duration;

use proofmark::{object, Registry, Rest, Value};

#[derive(Debug)]
struct DivideByZero(i64);

impl std::fmt::Display for DivideByZero {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        write!(f, "{} / 0", self.0)
    }
}

impl std::error::Error for DivideByZero {}

#[derive(Clone, PartialEq)]
struct Point {
    x: i64,
    y: i64,
}

impl Point {
    fn translate(&self, dx: i64, dy: i64) -> Point {
        Point { x: self.x + dx, y: self.y + dy }
    }
}

#[derive(Clone, PartialEq)]
struct Counter {
    count: i64,
}

impl Counter {
    fn increment(&mut self) -> i64 {
        self.count += 1;
        self.count
    }
}

object!(Point { x, y });
object!(Counter { count });

fn divide(a: i64, b: i64) -> Result<i64, DivideByZero> {
    if b == 0 {
        Err(DivideByZero(a))
    } else {
        Ok(a / b)
    }
}

fn tally(words: &[String]) -> BTreeMap<String, i64> {
    let mut counts = BTreeMap::new();
    for word in words {
        *counts.entry(word.clone()).or_default() += 1;
    }
    counts
}

fn apply(x: i64, f: impl Fn(i64) -> i64) -> i64 {
    f(x)
}

fn combine(x: i64, y: i64, f: impl Fn(i64, i64) -> i64) -> i64 {
    f(x, y)
}

fn shout(text: &str) -> String {
    println!("{text}");
    print!("{text}");
    let _ = std::io::stdout().flush();
    text.to_uppercase()
}

fn main() {
    let mut kit = Registry::new();
    kit.value("Kit.version", "1.0")
        .function("Kit.echo", ["value"], |value: Value| value)
        .function("Kit.add", ["a", "b"], |a: i64, b: i64| a + b)
        .function("Kit.scale", ["x", "by"], |x: f64, by: Option<f64>| x * by.unwrap_or(2.0))
        .function("Kit.join", ["separator", "parts"], |separator: String, parts: Rest<String>| parts.0.join(&separator))
        .function("Kit.describe", ["value"], |_: i64| "int")
        .function("Kit.describe", ["value"], |_: String| "string")
        .function("Kit.divide", ["a", "b"], divide)
        .function("Kit.split", ["text", "separator"], |text: String, separator: Option<String>| {
            text.split(separator.as_deref().unwrap_or(",")).map(String::from).collect::<Vec<_>>()
        })
        .function("Kit.tally", ["words"], |words: Vec<String>| tally(&words))
        .function("Kit.apply", ["x", "f"], |x: i64, f: Box<dyn Fn(i64) -> i64>| apply(x, f))
        .function("Kit.combine", ["x", "y", "f"], |x: i64, y: i64, f: Box<dyn Fn(i64, i64) -> i64>| combine(x, y, f))
        .function("Kit.map", ["items", "f"], |items: Vec<i64>, f: Box<dyn Fn(i64) -> i64>| items.into_iter().map(f).collect::<Vec<_>>())
        .function("Kit.each", ["items", "visit"], |items: Vec<i64>, visit: Box<dyn Fn(i64)>| items.into_iter().for_each(visit))
        .function("Kit.orElse", ["value", "fallback"], |value: Option<i64>, fallback: Box<dyn Fn() -> i64>| value.unwrap_or_else(fallback))
        .function("Kit.shout", ["text"], |text: String| shout(&text))
        .function("Kit.exit", ["code"], |code: i32| -> () { std::process::exit(code) })
        .function("Kit.sleep", ["milliseconds"], |milliseconds: u64| {
            thread::sleep(Duration::from_millis(milliseconds));
            milliseconds
        })
        .function("Point", ["x", "y"], |x: i64, y: i64| Point { x, y })
        .method("Point.translate", ["dx", "dy"], Point::translate)
        .function("Counter", ["count"], |count: i64| Counter { count })
        .method_mut("Counter.increment", [], Counter::increment);
    proofmark::serve(kit);
}
