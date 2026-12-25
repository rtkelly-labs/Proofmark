//! A tour of claims in Rust: every claim in these comments is run.

use std::fmt;

use proofmark::{object, Registry};

#[derive(Debug)]
enum TourError {
    NoShares,
    GaveUp,
    Overdrawn,
}

impl std::error::Error for TourError {}

impl fmt::Display for TourError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "{self:?}")
    }
}

/// A title as a link has it.
///
/// ```claims
/// "Hello, World" -- slug() --> "hello-world"
/// "  two   words  " -- slug() --> "two-words"
/// "" -- slug() --> ""
/// ```
fn slug(title: String) -> String {
    let lower = title.to_lowercase();
    lower.split(|c: char| !c.is_ascii_alphanumeric()).filter(|word| !word.is_empty()).collect::<Vec<_>>().join("-")
}

/// Shares an amount out; the first shares take what is left over.
///
/// ```claims
/// (bill = 100)
/// bill, 4 -- share() --> [25, 25, 25, 25]
/// bill, 3 -- share() --> [34, _, 33]
/// bill, 3 -- share().size() --> 3
/// bill, 0 -- share() --> throws NoShares
/// cents: 11, ways: 4 -- share() -->
///     [3, 3, 3, 2]
/// ```
fn share(cents: i64, ways: i64) -> Result<Vec<i64>, TourError> {
    if ways < 1 {
        return Err(TourError::NoShares);
    }
    Ok((0..ways).map(|i| cents / ways + i64::from(i < cents % ways)).collect())
}

/// Sends until it works, and gives the attempt that did.
///
/// ```claims
/// 3 -- retry(attempt => true) --> 1
/// 3 -- retry(attempt => attempt == 2) --> 2
/// 3 -- retry(attempt => false) --> throws GaveUp
/// ```
fn retry(times: i64, send: Box<dyn Fn(i64) -> bool>) -> Result<i64, TourError> {
    (1..=times).find(|attempt| send(*attempt)).ok_or(TourError::GaveUp)
}

/// Sends to each name. The claims define `send` nowhere, so it stands in and records its calls.
///
/// ```claims
/// ["ada", "bob"] -- notify(send) --> send("bob") runs
/// [] -- notify(send) --> runs    (send not called)
/// ```
fn notify(names: Vec<String>, send: Box<dyn Fn(String)>) {
    names.into_iter().for_each(send);
}

#[derive(Clone, PartialEq)]
struct Account {
    owner: String,
    balance: i64,
}

impl Account {
    /// The account with less in it.
    ///
    /// ```claims
    /// (ada = Account("ada", 100))
    /// ada -- withdraw(30) --> Account("ada", 70)
    /// ada -- withdraw(30).withdraw(70).balance --> 0
    /// ada -- withdraw(101) --> throws Overdrawn
    /// ```
    ///
    /// It gives a new account, so this does not hold:
    ///
    /// ```claims fails
    /// (ada = Account("ada", 100))
    /// ada -- withdraw(30) --> ada
    /// ```
    fn withdraw(&self, amount: i64) -> Result<Account, TourError> {
        if amount > self.balance {
            return Err(TourError::Overdrawn);
        }
        Ok(Account { owner: self.owner.clone(), balance: self.balance - amount })
    }
}

object!(Account { owner, balance });

fn main() {
    let mut tour = Registry::new();
    tour.function("slug", ["title"], slug)
        .function("share", ["cents", "ways"], share)
        .function("retry", ["times", "send"], retry)
        .function("notify", ["names", "send"], notify)
        .function("Account", ["owner", "balance"], |owner: String, balance: i64| Account { owner, balance })
        .method("Account.withdraw", ["amount"], Account::withdraw);
    proofmark::claims(tour, &["example/tour.rs"]);
}
