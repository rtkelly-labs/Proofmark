//! The members claims may name, and how each kind of Rust function is one.

use std::any::type_name;
use std::collections::HashMap;

use crate::backend::guard;
use crate::value::{lend, lend_mut, Arguments, Fault, FromValue, IntoValue, Object, Value};

/// One parameter of a member.
pub(crate) struct Parameter {
    pub name: &'static str,
    pub spelled: String,
    /// The type as Rust writes it, without its paths; none for a receiver.
    pub written: Option<String>,
    pub optional: bool,
    pub variadic: bool,
}

fn parameter<T: FromValue>(name: &'static str) -> Parameter {
    Parameter { name, spelled: T::spell(), written: Some(written(type_name::<T>())), optional: T::OPTIONAL, variadic: T::VARIADIC }
}

/// A type's name without its paths: `Option<String>` for `core::option::Option<alloc::string::String>`.
fn written(full: &str) -> String {
    let mut short = String::new();
    let mut word = 0;
    for letter in full.chars() {
        short.push(letter);
        if short.ends_with("::") {
            short.truncate(word);
        } else if !letter.is_alphanumeric() && letter != '_' && letter != ':' {
            word = short.len();
        }
    }
    short
}

type Call = Box<dyn Fn(Vec<Value>) -> Result<Value, Fault>>;

/// One overload of a member.
pub(crate) struct Member {
    pub parameters: Vec<Parameter>,
    pub result: String,
    pub call: Call,
}

/// The members claims may name.
#[derive(Default)]
pub struct Registry {
    pub(crate) members: HashMap<String, Vec<Member>>,
}

impl Registry {
    /// A registry with nothing in it.
    pub fn new() -> Self {
        Self::default()
    }

    /// Lets claims call `f` by a name, such as `Shop.total`; `names` are its parameters', for a claim's labels and
    /// messages. A name given twice has two overloads, and an `Option` parameter may be left out.
    pub fn function<A, F: Function<A> + 'static>(&mut self, name: &str, names: F::Names, f: F) -> &mut Self {
        self.add(name, Member { parameters: F::parameters(names), result: F::result(), call: Box::new(move |values| f.call(&mut values.into_iter())) })
    }

    /// Lets claims call a method that borrows its object: `method("Cart.total", [], Cart::total)`.
    pub fn method<T: Object, A, F: Method<T, A> + 'static>(&mut self, name: &str, names: F::Names, f: F) -> &mut Self {
        self.add(
            name,
            Member { parameters: receiver::<T>(F::parameters(names)), result: F::result(), call: Box::new(move |values| f.call(&mut values.into_iter())) },
        )
    }

    /// Lets claims call a method that may change its object.
    pub fn method_mut<T: Object, A, F: MethodMut<T, A> + 'static>(&mut self, name: &str, names: F::Names, f: F) -> &mut Self {
        self.add(
            name,
            Member { parameters: receiver::<T>(F::parameters(names)), result: F::result(), call: Box::new(move |values| f.call(&mut values.into_iter())) },
        )
    }

    /// Lets claims read a constant.
    pub fn value<T: IntoValue + Clone + 'static>(&mut self, name: &str, value: T) -> &mut Self {
        self.add(name, Member { parameters: Vec::new(), result: T::spell(), call: Box::new(move |_| value.clone().into_value()) })
    }

    fn add(&mut self, name: &str, member: Member) -> &mut Self {
        self.members.entry(name.to_string()).or_default().push(member);
        self
    }
}

fn receiver<T: Object>(mut parameters: Vec<Parameter>) -> Vec<Parameter> {
    parameters.insert(0, Parameter { name: "self", spelled: T::NAME.to_string(), written: None, optional: false, variadic: false });
    parameters
}

macro_rules! kinds {
    ($($(#[$doc:meta])* $kind:ident $(<$object:ident>)?;)*) => {$(
        $(#[$doc])*
        pub trait $kind<$($object,)? A> {
            /// One name for each parameter.
            type Names;

            #[doc(hidden)]
            #[allow(private_interfaces)]
            fn parameters(names: Self::Names) -> Vec<Parameter>;

            #[doc(hidden)]
            fn result() -> String;

            #[doc(hidden)]
            fn call(&self, arguments: &mut std::vec::IntoIter<Value>) -> Result<Value, Fault>;
        }
    )*};
}

kinds! {
    /// A function or closure whose parameters and result can cross to a claim.
    Function;
    /// A method that borrows its object.
    Method<T>;
    /// A method that borrows its object to change it.
    MethodMut<T>;
}

macro_rules! callables {
    ($($count:literal $($type:ident $name:ident)*;)*) => {$(
        impl<F: Fn($($type),*) -> R, R: IntoValue, $($type: FromValue),*> Function<($($type,)*)> for F {
            type Names = [&'static str; $count];

            #[allow(private_interfaces)]
            fn parameters([$($name),*]: Self::Names) -> Vec<Parameter> {
                vec![$(parameter::<$type>($name)),*]
            }

            fn result() -> String {
                R::spell()
            }

            #[allow(unused_variables)]
            fn call(&self, arguments: &mut Arguments) -> Result<Value, Fault> {
                $(let $name = $type::take(arguments)?;)*
                guard(|| self($($name),*).into_value())
            }
        }

        impl<T: Object, F: Fn(&T, $($type),*) -> R, R: IntoValue, $($type: FromValue),*> Method<T, ($($type,)*)> for F {
            type Names = [&'static str; $count];

            #[allow(private_interfaces)]
            fn parameters([$($name),*]: Self::Names) -> Vec<Parameter> {
                vec![$(parameter::<$type>($name)),*]
            }

            fn result() -> String {
                R::spell()
            }

            fn call(&self, arguments: &mut Arguments) -> Result<Value, Fault> {
                let object = Value::take(arguments)?;
                $(let $name = $type::take(arguments)?;)*
                guard(|| lend(&object, |object| self(object, $($name),*).into_value())?)
            }
        }

        impl<T: Object, F: Fn(&mut T, $($type),*) -> R, R: IntoValue, $($type: FromValue),*> MethodMut<T, ($($type,)*)> for F {
            type Names = [&'static str; $count];

            #[allow(private_interfaces)]
            fn parameters([$($name),*]: Self::Names) -> Vec<Parameter> {
                vec![$(parameter::<$type>($name)),*]
            }

            fn result() -> String {
                R::spell()
            }

            fn call(&self, arguments: &mut Arguments) -> Result<Value, Fault> {
                let object = Value::take(arguments)?;
                $(let $name = $type::take(arguments)?;)*
                guard(|| lend_mut(&object, |object| self(object, $($name),*).into_value())?)
            }
        }
    )*};
}

callables! {
    0;
    1 A a;
    2 A a B b;
    3 A a B b C c;
    4 A a B b C c D d;
    5 A a B b C c D d E e;
    6 A a B b C c D d E e G g;
}
