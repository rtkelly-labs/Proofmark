//! The values that cross between the engine and Rust, as docs/18-backends.md defines them.

use std::any::{type_name, Any};
use std::cell::RefCell;
use std::collections::{BTreeMap, BTreeSet, HashMap, HashSet, VecDeque};
use std::fmt::{Debug, Display};
use std::hash::Hash;
use std::rc::Rc;
use std::time::{Duration, SystemTime};

use crate::backend;

/// Any value a claim can hold. A parameter of this type takes whatever a claim gives.
#[derive(Clone, Debug)]
pub enum Value {
    /// CEL's `null`: Rust's `None` and `()`.
    Null,
    /// A truth.
    Bool(bool),
    /// A signed whole number.
    Int(i64),
    /// An unsigned whole number.
    Uint(u64),
    /// A floating-point number.
    Double(f64),
    /// Text.
    Text(String),
    /// Bytes, which a claim writes `b"..."`.
    Bytes(Vec<u8>),
    /// A list.
    List(Vec<Value>),
    /// A map, in its own order.
    Map(Vec<(Value, Value)>),
    /// A moment.
    Timestamp(SystemTime),
    /// A length of time.
    Duration(Duration),
    /// An object that stays in this process.
    Object(Rc<dyn Held>),
    /// A function that stays in the engine; a parameter of a type such as `Box<dyn Fn(i64) -> i64>` calls it.
    Function(String),
    /// An optional argument the claim left out.
    Absent,
}

/// Why a call gave no value.
#[derive(Debug)]
pub enum Fault {
    /// A value can't cross; the claim is refused, with this reason.
    Refused(String),
    /// The code under test failed.
    Threw(Thrown),
}

/// An error a function returned, or a panic.
#[derive(Debug)]
pub struct Thrown {
    /// The names a claim's `throws` may use, its own first.
    pub types: Vec<String>,
    /// Its text.
    pub message: String,
    /// The error itself, so a function that gets it back from a claim's lambda can match on it.
    pub error: Option<Box<dyn Any>>,
}

/// The arguments not yet taken by a parameter.
pub(crate) type Arguments = std::vec::IntoIter<Value>;

/// A type a parameter may have.
pub trait FromValue: Sized {
    /// Whether a claim may leave the parameter out.
    const OPTIONAL: bool = false;
    /// Whether the parameter takes every further argument.
    const VARIADIC: bool = false;

    /// The type in the protocol's spelling.
    fn spell() -> String;

    /// The value as this type, or why it can't be.
    fn from_value(value: Value) -> Result<Self, Fault>;

    /// Takes what the parameter needs of the arguments left.
    fn take(arguments: &mut std::vec::IntoIter<Value>) -> Result<Self, Fault> {
        Self::from_value(arguments.next().unwrap_or(Value::Absent))
    }

    /// What a function that returns this type gives when it fails; most types can't say, so the failure unwinds.
    fn from_thrown(thrown: Thrown) -> Result<Self, Thrown> {
        Err(thrown)
    }
}

/// A type a result may have.
pub trait IntoValue {
    /// The type in the protocol's spelling.
    fn spell() -> String;

    /// The value a claim reads, or the failure it is.
    fn into_value(self) -> Result<Value, Fault>;
}

/// A type whose values stay in this process, and show a claim their fields; [`object!`](crate::object) writes it.
pub trait Object: PartialEq + 'static {
    /// The name claims call the type by.
    const NAME: &'static str;

    /// The fields an outcome can read.
    fn fields(&self) -> Result<Vec<(&'static str, Value)>, Fault>;
}

/// An object this process keeps for a claim.
pub trait Held: Debug {
    /// The name claims call its type by.
    fn name(&self) -> &'static str;
    /// Its fields as they are now.
    fn fields(&self) -> Result<Vec<(&'static str, Value)>, Fault>;
    /// Whether it equals another, by its type's `==`.
    fn same(&self, other: &dyn Held) -> bool;
    /// The object itself.
    fn any(&self) -> &dyn Any;
}

struct Kept<T>(RefCell<T>);

impl<T: Object> Debug for Kept<T> {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.write_str(T::NAME)
    }
}

impl<T: Object> Held for Kept<T> {
    fn name(&self) -> &'static str {
        T::NAME
    }

    fn fields(&self) -> Result<Vec<(&'static str, Value)>, Fault> {
        self.0.try_borrow().map_err(|_| busy::<T>())?.fields()
    }

    fn same(&self, other: &dyn Held) -> bool {
        other.any().downcast_ref::<Self>().is_some_and(|other| std::ptr::eq(self, other) || *self.0.borrow() == *other.0.borrow())
    }

    fn any(&self) -> &dyn Any {
        self
    }
}

fn busy<T: Object>() -> Fault {
    Fault::Refused(format!("this {} is borrowed by the call that is running, so a lambda can't use it", T::NAME))
}

/// Keeps an object for a claim.
#[doc(hidden)]
pub fn keep<T: Object>(object: T) -> Value {
    Value::Object(Rc::new(Kept(RefCell::new(object))))
}

fn kept<T: Object, R>(value: &Value, with: impl FnOnce(&RefCell<T>) -> R) -> Result<R, Fault> {
    match value {
        Value::Object(held) => held.any().downcast_ref::<Kept<T>>().map(|kept| with(&kept.0)),
        _ => None,
    }
    .ok_or_else(|| misfit(value, T::NAME))
}

/// Lends an object to a method.
pub(crate) fn lend<T: Object, R>(value: &Value, with: impl FnOnce(&T) -> R) -> Result<R, Fault> {
    kept(value, |cell| Ok(with(&*cell.try_borrow().map_err(|_| busy::<T>())?)))?
}

/// Lends an object to a method that may change it.
pub(crate) fn lend_mut<T: Object, R>(value: &Value, with: impl FnOnce(&mut T) -> R) -> Result<R, Fault> {
    kept(value, |cell| Ok(with(&mut *cell.try_borrow_mut().map_err(|_| busy::<T>())?)))?
}

/// A copy of an object, for a parameter that takes it by value.
#[doc(hidden)]
pub fn copy<T: Object + Clone>(value: &Value) -> Result<T, Fault> {
    lend(value, T::clone)
}

/// Lets a type cross to claims, with the fields named shown to them. It needs `Clone`, `PartialEq` and fields that are
/// `Clone`.
///
/// ```
/// #[derive(Clone, PartialEq)]
/// struct Point { x: i64, y: i64 }
/// proofmark::object!(Point { x, y });
/// ```
#[macro_export]
macro_rules! object {
    ($type:ident { $($field:ident),* $(,)? }) => {
        impl $crate::Object for $type {
            const NAME: &'static str = stringify!($type);

            fn fields(&self) -> ::std::result::Result<::std::vec::Vec<(&'static str, $crate::Value)>, $crate::Fault> {
                Ok(vec![$((stringify!($field), $crate::IntoValue::into_value(self.$field.clone())?)),*])
            }
        }

        impl $crate::IntoValue for $type {
            fn spell() -> ::std::string::String {
                stringify!($type).to_string()
            }

            fn into_value(self) -> ::std::result::Result<$crate::Value, $crate::Fault> {
                Ok($crate::__private::keep(self))
            }
        }

        impl $crate::FromValue for $type {
            fn spell() -> ::std::string::String {
                stringify!($type).to_string()
            }

            fn from_value(value: $crate::Value) -> ::std::result::Result<Self, $crate::Fault> {
                $crate::__private::copy(&value)
            }
        }
    };
}

/// What [`object!`](crate::object) uses.
#[doc(hidden)]
pub mod private {
    pub use super::{copy, keep};
}

fn misfit(value: &Value, rust: &str) -> Fault {
    Fault::Refused(format!("Rust's {rust} can't hold {value:?}"))
}

impl FromValue for Value {
    fn spell() -> String {
        "dyn".into()
    }

    fn from_value(value: Value) -> Result<Self, Fault> {
        Ok(value)
    }
}

impl IntoValue for Value {
    fn spell() -> String {
        "dyn".into()
    }

    fn into_value(self) -> Result<Value, Fault> {
        Ok(self)
    }
}

macro_rules! whole {
    ($spelled:literal: $($type:ty)*) => {$(
        impl FromValue for $type {
            fn spell() -> String {
                $spelled.into()
            }

            fn from_value(value: Value) -> Result<Self, Fault> {
                match value {
                    Value::Int(number) => number.try_into().map_err(|_| misfit(&value, stringify!($type))),
                    Value::Uint(number) => number.try_into().map_err(|_| misfit(&value, stringify!($type))),
                    _ => Err(misfit(&value, stringify!($type))),
                }
            }
        }

        impl IntoValue for $type {
            fn spell() -> String {
                $spelled.into()
            }

            fn into_value(self) -> Result<Value, Fault> {
                let signed = if $spelled == "int" { i64::try_from(self).ok().map(Value::Int) } else { None };
                signed
                    .or_else(|| u64::try_from(self).ok().map(Value::Uint))
                    .ok_or_else(|| Fault::Refused(format!("{self} is past 64 bits, so no claim value holds it; claim a part of it")))
            }
        }
    )*};
}

whole!("int": i8 i16 i32 i64 i128 isize);
whole!("uint": u8 u16 u32 u64 u128 usize);

macro_rules! plain {
    ($($type:ty, $spelled:literal, $pattern:pat => $from:expr, $own:ident => $into:expr;)*) => {$(
        impl FromValue for $type {
            fn spell() -> String {
                $spelled.into()
            }

            fn from_value(value: Value) -> Result<Self, Fault> {
                match value {
                    $pattern => Ok($from),
                    other => Err(misfit(&other, stringify!($type))),
                }
            }
        }

        impl IntoValue for $type {
            fn spell() -> String {
                $spelled.into()
            }

            fn into_value(self) -> Result<Value, Fault> {
                let $own = self;
                Ok($into)
            }
        }
    )*};
}

/// Bytes, which a claim writes `b"..."`; a `Vec<u8>` is a list of numbers.
#[derive(Clone, Debug, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct Bytes(pub Vec<u8>);

plain! {
    bool, "bool", Value::Bool(truth) => truth, truth => Value::Bool(truth);
    f64, "double", Value::Double(number) => number, number => Value::Double(number);
    f32, "double", Value::Double(number) => number as f32, number => Value::Double(number.to_string().parse().unwrap_or(f64::from(number)));
    String, "string", Value::Text(text) => text, text => Value::Text(text);
    Bytes, "bytes", Value::Bytes(bytes) => Bytes(bytes), bytes => Value::Bytes(bytes.0);
    SystemTime, "timestamp", Value::Timestamp(time) => time, time => Value::Timestamp(time);
    Duration, "duration", Value::Duration(time) => time, time => Value::Duration(time);
}

impl FromValue for char {
    fn spell() -> String {
        "string".into()
    }

    fn from_value(value: Value) -> Result<Self, Fault> {
        match &value {
            Value::Text(text) if text.chars().count() == 1 => Ok(text.chars().next().unwrap_or_default()),
            _ => Err(misfit(&value, "char")),
        }
    }
}

impl IntoValue for char {
    fn spell() -> String {
        "string".into()
    }

    fn into_value(self) -> Result<Value, Fault> {
        Ok(Value::Text(self.to_string()))
    }
}

impl IntoValue for &str {
    fn spell() -> String {
        "string".into()
    }

    fn into_value(self) -> Result<Value, Fault> {
        Ok(Value::Text(self.to_string()))
    }
}

impl FromValue for () {
    fn spell() -> String {
        "null".into()
    }

    fn from_value(_: Value) -> Result<Self, Fault> {
        Ok(())
    }
}

impl IntoValue for () {
    fn spell() -> String {
        "null".into()
    }

    fn into_value(self) -> Result<Value, Fault> {
        Ok(Value::Null)
    }
}

fn nullable(spelled: String) -> String {
    if spelled.ends_with('?') || spelled == "dyn" || spelled == "null" {
        spelled
    } else {
        spelled + "?"
    }
}

impl<T: FromValue> FromValue for Option<T> {
    const OPTIONAL: bool = true;

    fn spell() -> String {
        nullable(T::spell())
    }

    fn from_value(value: Value) -> Result<Self, Fault> {
        match value {
            Value::Null | Value::Absent => Ok(None),
            other => T::from_value(other).map(Some),
        }
    }
}

impl<T: IntoValue> IntoValue for Option<T> {
    fn spell() -> String {
        nullable(T::spell())
    }

    fn into_value(self) -> Result<Value, Fault> {
        self.map_or(Ok(Value::Null), T::into_value)
    }
}

impl<T: IntoValue> IntoValue for Box<T> {
    fn spell() -> String {
        T::spell()
    }

    fn into_value(self) -> Result<Value, Fault> {
        (*self).into_value()
    }
}

/// Every further argument of a call, as a last parameter: Rust has no variadic functions, so a closure takes this and
/// calls one that takes a slice.
#[derive(Clone, Debug)]
pub struct Rest<T>(pub Vec<T>);

impl<T: FromValue> FromValue for Rest<T> {
    const VARIADIC: bool = true;

    fn spell() -> String {
        T::spell()
    }

    fn from_value(value: Value) -> Result<Self, Fault> {
        Vec::from_value(value).map(Rest)
    }

    fn take(arguments: &mut std::vec::IntoIter<Value>) -> Result<Self, Fault> {
        arguments.map(T::from_value).collect::<Result<_, _>>().map(Rest)
    }
}

macro_rules! lists {
    ($($list:ident [$($bound:path),*])*) => {$(
        impl<T: FromValue $(+ $bound)*> FromValue for $list<T> {
            fn spell() -> String {
                format!("list({})", T::spell())
            }

            fn from_value(value: Value) -> Result<Self, Fault> {
                match value {
                    Value::List(items) => items.into_iter().map(T::from_value).collect(),
                    other => Err(misfit(&other, stringify!($list))),
                }
            }
        }

        impl<T: IntoValue> IntoValue for $list<T> {
            fn spell() -> String {
                format!("list({})", T::spell())
            }

            fn into_value(self) -> Result<Value, Fault> {
                self.into_iter().map(T::into_value).collect::<Result<_, _>>().map(Value::List)
            }
        }
    )*};
}

lists!(Vec[] VecDeque[] HashSet[Eq, Hash] BTreeSet[Ord]);

impl<T: FromValue, const N: usize> FromValue for [T; N] {
    fn spell() -> String {
        format!("list({})", T::spell())
    }

    fn from_value(value: Value) -> Result<Self, Fault> {
        let items = Vec::<T>::from_value(value)?;
        let count = items.len();
        items.try_into().map_err(|_| Fault::Refused(format!("an array of {N} can't hold {count}")))
    }
}

impl<T: IntoValue, const N: usize> IntoValue for [T; N] {
    fn spell() -> String {
        format!("list({})", T::spell())
    }

    fn into_value(self) -> Result<Value, Fault> {
        self.into_iter().map(T::into_value).collect::<Result<_, _>>().map(Value::List)
    }
}

macro_rules! maps {
    ($($map:ident [$($bound:path),*])*) => {$(
        impl<K: FromValue $(+ $bound)*, V: FromValue> FromValue for $map<K, V> {
            fn spell() -> String {
                format!("map({}, {})", K::spell(), V::spell())
            }

            fn from_value(value: Value) -> Result<Self, Fault> {
                match value {
                    Value::Map(entries) => entries.into_iter().map(|(key, value)| Ok((K::from_value(key)?, V::from_value(value)?))).collect(),
                    other => Err(misfit(&other, stringify!($map))),
                }
            }
        }

        impl<K: IntoValue, V: IntoValue> IntoValue for $map<K, V> {
            fn spell() -> String {
                format!("map({}, {})", K::spell(), V::spell())
            }

            fn into_value(self) -> Result<Value, Fault> {
                self.into_iter().map(|(key, value)| Ok((key.into_value()?, value.into_value()?))).collect::<Result<_, _>>().map(Value::Map)
            }
        }
    )*};
}

maps!(HashMap[Eq, Hash] BTreeMap[Ord]);

macro_rules! tuples {
    ($($($type:ident $name:ident)*;)*) => {$(
        impl<$($type: FromValue),*> FromValue for ($($type,)*) {
            fn spell() -> String {
                "list".into()
            }

            fn from_value(value: Value) -> Result<Self, Fault> {
                match value {
                    Value::List(items) if items.len() == [$(stringify!($name)),*].len() => {
                        let mut items = items.into_iter();
                        Ok(($($type::take(&mut items)?,)*))
                    }
                    other => Err(misfit(&other, "tuple")),
                }
            }
        }

        impl<$($type: IntoValue),*> IntoValue for ($($type,)*) {
            fn spell() -> String {
                "list".into()
            }

            fn into_value(self) -> Result<Value, Fault> {
                let ($($name,)*) = self;
                Ok(Value::List(vec![$($name.into_value()?),*]))
            }
        }
    )*};
}

tuples! {
    A a B b;
    A a B b C c;
    A a B b C c D d;
}

impl<T: FromValue, E: 'static> FromValue for Result<T, E> {
    fn spell() -> String {
        T::spell()
    }

    fn from_value(value: Value) -> Result<Self, Fault> {
        T::from_value(value).map(Ok)
    }

    fn from_thrown(mut thrown: Thrown) -> Result<Self, Thrown> {
        match thrown.error.take().map(|error| error.downcast::<E>()) {
            Some(Ok(error)) => Ok(Err(*error)),
            Some(Err(other)) => Err(Thrown { error: Some(other), ..thrown }),
            None => Err(thrown),
        }
    }
}

/// An `Err` is what `throws` claims: by its type's name, by its variant's for an enum, and by the name a boxed error shows.
impl<T: IntoValue, E: Debug + Display + 'static> IntoValue for Result<T, E> {
    fn spell() -> String {
        T::spell()
    }

    fn into_value(self) -> Result<Value, Fault> {
        self.map_or_else(|error| Err(Fault::Threw(describe(error))), T::into_value)
    }
}

fn describe<E: Debug + Display + 'static>(error: E) -> Thrown {
    let full = type_name::<E>().split('<').next().unwrap_or_default().replace("::", ".");
    let shown = format!("{error:?}");
    let variant: String = shown.chars().take_while(|letter| letter.is_alphanumeric() || *letter == '_').collect();
    let mut types = vec![full.clone()];
    if !variant.is_empty() && !full.ends_with(&variant) {
        types.insert(0, format!("{full}.{variant}"));
    }
    Thrown { types, message: error.to_string(), error: Some(Box::new(error)) }
}

macro_rules! functions {
    ($($($type:ident $name:ident)*;)*) => {$(
        impl<R: FromValue + 'static, $($type: IntoValue + 'static),*> FromValue for Box<dyn Fn($($type),*) -> R> {
            fn spell() -> String {
                let taken: Vec<String> = vec![$($type::spell()),*];
                format!("function({}) -> {}", taken.join(", "), R::spell())
            }

            fn from_value(value: Value) -> Result<Self, Fault> {
                match value {
                    Value::Function(id) => Ok(Box::new(move |$($name: $type),*| backend::invoke(&id, vec![$($name.into_value()),*]))),
                    other => Err(misfit(&other, "Fn")),
                }
            }
        }
    )*};
}

functions! {
    ;
    A a;
    A a B b;
    A a B b C c;
    A a B b C c D d;
}
