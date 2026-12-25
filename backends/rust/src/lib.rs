//! Runs [Proofmark](https://github.com/rtkelly-labs/Proofmark) claims against Rust. A Rust program has no list of its own
//! functions, so a test target names the ones its claims are about:
//!
//! ```no_run
//! // tests/claims.rs, with `harness = false` for it in Cargo.toml
//! # fn total(prices: &[i64]) -> i64 { prices.iter().sum() }
//! fn main() {
//!     let mut shop = proofmark::Registry::new();
//!     shop.function("Shop.total", ["prices"], |prices: Vec<i64>| total(&prices));
//!     proofmark::claims(shop, &["claims"]);
//! }
//! ```
//!
//! `docs/18-backends.md` describes how each Rust value crosses to a claim.

mod backend;
mod json;
mod registry;
mod runner;
mod time;
mod value;

pub use backend::serve;
pub use registry::{Function, Method, MethodMut, Registry};
pub use runner::{claims, run, ClaimResult};
pub use value::{Bytes, Fault, FromValue, Held, IntoValue, Object, Rest, Thrown, Value};

#[doc(hidden)]
pub use value::private as __private;
