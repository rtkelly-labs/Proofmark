//! Runs claims from a Rust test target: the target is its own backend.

use std::env;
use std::io;
use std::process::{exit, Command, Stdio};

use crate::json::Json;
use crate::{serve, Registry};

const VARIABLE: &str = "PROOFMARK_BACKEND";

/// One claim's result.
#[derive(Clone, Debug)]
pub struct ClaimResult {
    /// The claims file.
    pub file: String,
    /// The claim's line.
    pub line: i64,
    /// The column its result is about.
    pub column: i64,
    /// The claim as written.
    pub claim: String,
    /// Whether it holds.
    pub passed: bool,
    /// Why it doesn't: a code and a message.
    pub reason: String,
}

/// The `main` of a test target with `harness = false`: checks every claim under some paths over a registry's members, and
/// exits with a failure if one doesn't hold. The engine starts this target again as its backend; `PROOFMARK` names the
/// engine when it is not on the path. An argument, as `cargo test <text>` passes, keeps only the claims that contain it.
pub fn claims(registry: Registry, paths: &[&str]) {
    if env::var_os(VARIABLE).is_some() {
        serve(registry);
        exit(0);
    }
    let filters: Vec<String> = env::args().skip(1).filter(|argument| !argument.starts_with('-')).collect();
    let backend = env::current_exe().map(|own| own.display().to_string()).unwrap_or_default();
    let results = match run(paths, &[&backend]) {
        Ok(results) => results,
        Err(why) => {
            eprintln!("error: {why}");
            exit(101);
        }
    };
    let (mut passed, mut failed) = (0, 0);
    for result in &results {
        let name = format!("{}:{} {}", result.file, result.line, result.claim);
        if !filters.is_empty() && !filters.iter().any(|filter| name.contains(filter)) {
            continue;
        }
        println!("test {name} ... {}", if result.passed { "ok" } else { "FAILED" });
        if result.passed {
            passed += 1;
        } else {
            failed += 1;
            println!("    {}:{}:{} {}", result.file, result.line, result.column, result.reason);
        }
    }
    println!(
        "\ntest result: {}. {passed} passed; {failed} failed; {} filtered out\n",
        if failed == 0 { "ok" } else { "FAILED" },
        results.len() - passed - failed
    );
    exit(if failed == 0 { 0 } else { 101 });
}

/// The result of every claim under some paths, over any backend's command.
pub fn run(paths: &[&str], backend: &[&str]) -> io::Result<Vec<ClaimResult>> {
    let engine = env::var("PROOFMARK").unwrap_or_else(|_| "proofmark".into());
    let output = Command::new(&engine)
        .arg("run")
        .args(paths)
        .args(["--format", "json", "--"])
        .args(backend)
        .stderr(Stdio::inherit())
        .output()
        .map_err(|error| io::Error::new(error.kind(), format!("'{engine}' did not run; put proofmark on the path, or set PROOFMARK to it: {error}")))?;
    let claims = Json::read(&String::from_utf8_lossy(&output.stdout)).and_then(|report| report.get("claims").and_then(Json::list).map(<[Json]>::to_vec));
    let results: Vec<ClaimResult> = claims
        .filter(|_| matches!(output.status.code(), Some(0 | 1)))
        .ok_or_else(|| io::Error::other(format!("proofmark run failed with {}", output.status)))?
        .iter()
        .map(|claim| {
            let text = |name: &str| claim.get(name).and_then(Json::str).unwrap_or_default().to_string();
            let number = |name: &str| claim.get(name).and_then(Json::number).unwrap_or_default();
            ClaimResult {
                file: text("file"),
                line: number("line"),
                column: number("column"),
                claim: text("claim"),
                passed: text("outcome") == "passed",
                reason: format!("{} {}", text("code"), text("message")),
            }
        })
        .collect();
    if results.is_empty() {
        Err(io::Error::other(format!("{} has no claims", paths.join(", "))))
    } else {
        Ok(results)
    }
}
