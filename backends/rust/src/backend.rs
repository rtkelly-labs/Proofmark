//! The Rust backend: answers the engine's requests over a registry's members (docs/18-backends.md).

use std::cell::{Cell, RefCell};
use std::collections::HashMap;
use std::io::{self, BufRead, Write};
use std::panic::{self, AssertUnwindSafe};
use std::rc::Rc;
use std::time::Duration;

use crate::json::Json;
use crate::registry::{Member, Registry};
use crate::time;
use crate::value::{Fault, FromValue, Held, Thrown, Value};

const PROTOCOL: i64 = 1;
const RECORD: char = '\x1e';

/// What unwinds through the code under test when a function the claim passed fails; the fault itself waits in the backend.
struct Raised;

struct Backend {
    registry: Registry,
    held: RefCell<HashMap<String, Rc<dyn Held>>>,
    made: Cell<usize>,
    thrown: RefCell<Option<Thrown>>,
    raised: RefCell<Option<Fault>>,
}

thread_local! {
    // A function the claim passed is called deep in the code under test, which knows nothing of the backend.
    static CURRENT: RefCell<Option<Rc<Backend>>> = const { RefCell::new(None) };
}

/// Answers the engine on standard input and output until it closes them: a program of its own may be a backend. The code
/// under test must leave standard input alone, and call a claim's functions on the thread that called it.
pub fn serve(registry: Registry) {
    let backend = Rc::new(Backend { registry, held: RefCell::default(), made: Cell::new(0), thrown: RefCell::new(None), raised: RefCell::new(None) });
    CURRENT.set(Some(Rc::clone(&backend)));
    // A panic is a claim's outcome, which says its message.
    panic::set_hook(Box::new(|_| {}));
    while let Some(request) = receive() {
        backend.answer(&request);
    }
}

fn receive() -> Option<Json> {
    let mut line = String::new();
    match io::stdin().lock().read_line(&mut line) {
        Ok(0) | Err(_) => None,
        Ok(_) => Some(Json::read(&line).unwrap_or(Json::Null)),
    }
}

/// The code under test may have printed without ending its line; a message starts at its own mark.
fn send(message: &Json) {
    let mut line = String::from(RECORD);
    message.write(&mut line);
    line.push('\n');
    let mut out = io::stdout().lock();
    if out.write_all(line.as_bytes()).and_then(|()| out.flush()).is_err() {
        std::process::exit(1);
    }
}

/// Runs the code under test, and gives what it returned, or what it failed with.
pub(crate) fn guard(work: impl FnOnce() -> Result<Value, Fault>) -> Result<Value, Fault> {
    panic::catch_unwind(AssertUnwindSafe(work)).unwrap_or_else(|payload| {
        if payload.is::<Raised>() {
            if let Some(fault) = current().and_then(|backend| backend.raised.take()) {
                return Err(fault);
            }
        }
        let message = payload.downcast_ref::<String>().cloned().or_else(|| payload.downcast_ref::<&str>().map(ToString::to_string)).unwrap_or_default();
        Err(Fault::Threw(Thrown { types: vec!["panic".into()], message, error: None }))
    })
}

fn current() -> Option<Rc<Backend>> {
    CURRENT.with_borrow(Clone::clone)
}

/// Calls a function the claim passed.
pub(crate) fn invoke<R: FromValue>(id: &str, arguments: Vec<Result<Value, Fault>>) -> R {
    let backend = current().expect("a claim's function is called on the thread the claim runs on");
    let given = arguments.into_iter().collect::<Result<Vec<_>, _>>().and_then(|arguments| backend.invoke(id, arguments));
    let fault = match given {
        Ok(value) => match R::from_value(value) {
            Ok(result) => return result,
            Err(fault) => fault,
        },
        Err(Fault::Threw(thrown)) => match R::from_thrown(thrown) {
            Ok(result) => return result,
            Err(thrown) => Fault::Threw(thrown),
        },
        Err(fault) => fault,
    };
    backend.raised.replace(Some(fault));
    panic::resume_unwind(Box::new(Raised))
}

impl Backend {
    fn answer(&self, request: &Json) {
        let answer = match self.respond(request) {
            Ok(answer) => answer,
            Err(Fault::Refused(why)) => Json::object([("refused", Json::Text(why))]),
            Err(Fault::Threw(thrown)) => {
                let threw = Json::object([("threw", Json::object([("types", names(&thrown.types)), ("message", Json::text(&*thrown.message))]))]);
                self.thrown.replace(Some(thrown));
                threw
            }
        };
        send(&answer);
    }

    /// Where Rust code holds claims, in a fence as doctests are, and for which members.
    fn comments(&self) -> Json {
        let members = self.registry.members.keys().map(Json::text).collect();
        Json::object([("files", Json::List(vec![Json::text(".rs")])), ("members", Json::List(members))])
    }

    fn respond(&self, request: &Json) -> Result<Json, Fault> {
        let value = |value: Value| Ok(Json::object([("value", self.encode(value)?)]));
        let part = |name: &str| request.get(name).map_or(Ok(Value::Null), |json| self.decode(json));
        let member = || request.get("member").and_then(Json::str).and_then(|name| self.registry.members.get(name)).map_or(&[] as &[Member], Vec::as_slice);
        match request.get("op").and_then(Json::str).unwrap_or_default() {
            "hello" => Ok(Json::object([(
                "hello",
                Json::object([("protocol", Json::Number(PROTOCOL)), ("language", Json::text("Rust")), ("comments", self.comments())]),
            )])),
            "bind" => Ok(Json::object([("bound", Json::List(member().iter().map(signature).collect()))])),
            "call" => {
                let arguments = request.get("arguments").and_then(Json::list).unwrap_or_default();
                let overload = request.get("overload").and_then(Json::number).and_then(|index| member().get(usize::try_from(index).ok()?));
                let arguments = arguments.iter().map(|argument| self.decode(argument)).collect::<Result<_, _>>()?;
                overload.map_or_else(|| Ok(Json::object([("error", Json::text("there is no such overload"))])), |overload| value((overload.call)(arguments)?))
            }
            "show" => value(part("object")?),
            "equal" => value(Value::Bool(same(&part("left")?, &part("right")?))),
            "reset" => {
                self.held.borrow_mut().clear();
                self.thrown.take();
                value(Value::Null)
            }
            op => Ok(Json::object([("error", Json::Text(format!("there is no op '{op}'")))])),
        }
    }

    fn invoke(&self, id: &str, arguments: Vec<Value>) -> Result<Value, Fault> {
        let arguments = arguments.into_iter().map(|argument| self.encode(argument)).collect::<Result<_, _>>()?;
        send(&Json::object([("op", Json::text("invoke")), ("function", Json::text(id)), ("arguments", Json::List(arguments))]));
        while let Some(message) = receive() {
            if message.get("op").is_some() {
                self.answer(&message);
            } else if let Some(threw) = message.get("threw") {
                let types: Vec<String> =
                    threw.get("types").and_then(Json::list).unwrap_or_default().iter().filter_map(Json::str).map(ToString::to_string).collect();
                let text = threw.get("message").and_then(Json::str).unwrap_or_default().to_string();
                // Its own error, when it failed here, so the code under test can match on it.
                let own = self.thrown.take().filter(|own| own.types == types && own.message == text);
                return Err(Fault::Threw(own.unwrap_or(Thrown { types, message: text, error: None })));
            } else {
                return message.get("value").map_or(Ok(Value::Null), |value| self.decode(value));
            }
        }
        std::process::exit(1)
    }

    fn encode(&self, value: Value) -> Result<Json, Fault> {
        let tagged = |tag: &str, body: String| Json::object([(tag, Json::Text(body))]);
        Ok(match value {
            Value::Null | Value::Absent => Json::Null,
            Value::Bool(truth) => Json::Bool(truth),
            Value::Int(number) => tagged("int", number.to_string()),
            Value::Uint(number) => tagged("uint", number.to_string()),
            Value::Double(number) if number.is_infinite() => tagged("double", if number > 0.0 { "Infinity" } else { "-Infinity" }.into()),
            Value::Double(number) => tagged("double", format!("{number:?}")),
            Value::Text(text) => Json::Text(text),
            Value::Bytes(bytes) => tagged("bytes", base64(&bytes)),
            Value::List(items) => Json::List(items.into_iter().map(|item| self.encode(item)).collect::<Result<_, _>>()?),
            Value::Map(entries) => {
                let entries = entries.into_iter().map(|(key, value)| Ok(Json::List(vec![self.encode(key)?, self.encode(value)?]))).collect::<Result<_, _>>()?;
                Json::object([("map", Json::List(entries))])
            }
            Value::Timestamp(when) => {
                tagged("timestamp", time::write(when).ok_or_else(|| Fault::Refused("a time past the year 9999 has no claim value".into()))?)
            }
            Value::Duration(length) => tagged("duration", format!("{}.{:09}s", length.as_secs(), length.subsec_nanos())),
            Value::Function(_) => return Err(Fault::Refused("a function has no claim value; claim what it gives".into())),
            Value::Object(object) => {
                self.made.set(self.made.get() + 1);
                let id = format!("o{}", self.made.get());
                let mut parts = vec![("object".to_string(), Json::text(&*id)), ("type".to_string(), Json::text(object.name()))];
                // One whose fields can't cross still does, without them.
                if let Ok(fields) = object.fields().and_then(|fields| {
                    fields.into_iter().map(|(name, field)| Ok(Json::List(vec![Json::text(name), self.encode(field)?]))).collect::<Result<Vec<_>, _>>()
                }) {
                    if !fields.is_empty() {
                        parts.push(("view".into(), Json::object([("map", Json::List(fields))])));
                    }
                }
                self.held.borrow_mut().insert(id, object);
                Json::Object(parts)
            }
        })
    }

    fn decode(&self, json: &Json) -> Result<Value, Fault> {
        let parts = match json {
            Json::Null => return Ok(Value::Null),
            Json::Bool(truth) => return Ok(Value::Bool(*truth)),
            Json::Text(text) => return Ok(Value::Text(text.clone())),
            Json::Number(number) => return Ok(Value::Int(*number)),
            Json::List(items) => return items.iter().map(|item| self.decode(item)).collect::<Result<_, _>>().map(Value::List),
            Json::Object(parts) => parts,
        };
        let (tag, body) = parts.first().map_or(("", &Json::Null), |(tag, body)| (tag.as_str(), body));
        let text = body.str().unwrap_or_default();
        let unread = || Fault::Refused(format!("{tag} {text} can't be read in Rust"));
        Ok(match tag {
            "int" => Value::Int(text.parse().map_err(|_| unread())?),
            "uint" => Value::Uint(text.parse().map_err(|_| unread())?),
            "double" => Value::Double(text.parse().map_err(|_| unread())?),
            "bytes" => Value::Bytes(unbase64(text)),
            "map" => Value::Map(
                body.list()
                    .unwrap_or_default()
                    .iter()
                    .filter_map(Json::list)
                    .filter_map(|entry| entry.first().zip(entry.get(1)))
                    .map(|(key, value)| Ok((self.decode(key)?, self.decode(value)?)))
                    .collect::<Result<_, _>>()?,
            ),
            "timestamp" => Value::Timestamp(time::read(text).ok_or_else(unread)?),
            "duration" => {
                let (seconds, nanos) = text.trim_end_matches('s').split_once('.').unwrap_or((text.trim_end_matches('s'), "0"));
                Value::Duration(Duration::new(seconds.parse().map_err(|_| unread())?, format!("{nanos:0<9}").parse().map_err(|_| unread())?))
            }
            "function" => Value::Function(text.to_string()),
            "object" => Value::Object(self.held.borrow().get(text).map(Rc::clone).ok_or_else(unread)?),
            "absent" => Value::Absent,
            _ => return Err(unread()),
        })
    }
}

fn names(types: &[String]) -> Json {
    Json::List(types.iter().map(|name| Json::text(&**name)).collect())
}

fn signature(member: &Member) -> Json {
    let parameters = member.parameters.iter().map(|parameter| {
        Json::object([
            ("name", Json::text(parameter.name)),
            ("type", Json::text(&*parameter.spelled)),
            ("spelled", Json::List(parameter.written.iter().map(|written| Json::text(&**written)).collect())),
            ("optional", Json::Bool(parameter.optional)),
            ("variadic", Json::Bool(parameter.variadic)),
        ])
    });
    Json::object([("parameters", Json::List(parameters.collect())), ("result", Json::text(&*member.result))])
}

/// Whether two values are equal, objects by their type's own `==`.
fn same(left: &Value, right: &Value) -> bool {
    match (left, right) {
        (Value::Null, Value::Null) => true,
        (Value::Bool(left), Value::Bool(right)) => left == right,
        (Value::Int(left), Value::Int(right)) => left == right,
        (Value::Uint(left), Value::Uint(right)) => left == right,
        (Value::Double(left), Value::Double(right)) => left == right,
        (Value::Text(left), Value::Text(right)) => left == right,
        (Value::Bytes(left), Value::Bytes(right)) => left == right,
        (Value::Timestamp(left), Value::Timestamp(right)) => left == right,
        (Value::Duration(left), Value::Duration(right)) => left == right,
        (Value::Object(left), Value::Object(right)) => left.same(&**right),
        (Value::List(left), Value::List(right)) => left.len() == right.len() && left.iter().zip(right).all(|(left, right)| same(left, right)),
        (Value::Map(left), Value::Map(right)) => {
            left.len() == right.len() && left.iter().all(|(key, value)| right.iter().any(|(other, given)| same(key, other) && same(value, given)))
        }
        _ => false,
    }
}

const LETTERS: &[u8; 64] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

fn base64(bytes: &[u8]) -> String {
    let mut out = String::new();
    for chunk in bytes.chunks(3) {
        let word = chunk.iter().fold(0u32, |word, byte| word << 8 | u32::from(*byte)) << (8 * (3 - chunk.len()));
        for i in 0..4 {
            out.push(if i <= chunk.len() { char::from(LETTERS[(word >> (18 - 6 * i) & 63) as usize]) } else { '=' });
        }
    }
    out
}

fn unbase64(text: &str) -> Vec<u8> {
    let mut bytes = Vec::new();
    let (mut word, mut bits) = (0u32, 0);
    for sextet in text.bytes().filter_map(|letter| LETTERS.iter().position(|known| *known == letter)) {
        word = word << 6 | sextet as u32;
        bits += 6;
        if bits >= 8 {
            bits -= 8;
            bytes.push((word >> bits & 255) as u8);
        }
    }
    bytes
}

#[cfg(test)]
mod tests {
    use super::{base64, unbase64};

    #[test]
    fn writes_bytes_as_text() {
        for (bytes, text) in [(&b""[..], ""), (b"f", "Zg=="), (b"fo", "Zm8="), (b"foo", "Zm9v"), (b"\x00\xff\xfe\xfd", "AP/+/Q==")] {
            assert_eq!(base64(bytes), text);
            assert_eq!(unbase64(text), bytes);
        }
    }
}
