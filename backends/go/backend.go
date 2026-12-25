package proofmark

import (
	"bufio"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"os"
	"reflect"
	"slices"
	"sync"
)

const (
	protocol = 1
	record   = "\x1e"
	// variable is set in a process the engine starts, so a test binary serves claims and runs no test.
	variable = "PROOFMARK_BACKEND"
)

// backend answers the engine's requests over the members of a registry (docs/18-backends.md).
type backend struct {
	registry *Registry
	reader   *bufio.Reader
	writer   io.Writer
	bound    map[string][]overload
	held     map[string]reflect.Value
	made     int
	thrown   any
	frame    *frame
}

// frame is one call in progress. The engine answers one function at a time, so goroutines that call back take turns.
type frame struct {
	sync.Mutex
	outer *frame
	ended bool
}

// callbackThrew is what a function the claim passed threw.
type callbackThrew struct {
	types   []string
	message string
	// cause is the error itself, when it was one of this process's own.
	cause error
}

func (c *callbackThrew) Error() string { return c.message }
func (c *callbackThrew) Unwrap() error { return c.cause }

// Serve answers the engine on standard input and output until it closes them. A program of its own may be a backend:
// proofmark run claims -- ./shop-claims.
func Serve(registry *Registry) error {
	input := os.Stdin
	// The code under test reads an empty input, never the engine's messages.
	if empty, err := os.Open(os.DevNull); err == nil {
		os.Stdin = empty
	}
	return newBackend(registry, input, os.Stdout).serve()
}

func newBackend(registry *Registry, reader io.Reader, writer io.Writer) *backend {
	return &backend{registry: registry, reader: bufio.NewReader(reader), writer: writer, bound: map[string][]overload{}, held: map[string]reflect.Value{}}
}

func (b *backend) serve() error {
	for {
		request, err := b.receive()
		if err == io.EOF {
			return nil
		}
		if err != nil {
			return err
		}
		b.answer(request)
	}
}

func (b *backend) receive() (object, error) {
	line, err := b.reader.ReadBytes('\n')
	if err != nil {
		return nil, err
	}
	var message object
	return message, json.Unmarshal(line, &message)
}

// send writes a message in one piece, after a mark that tells it from anything the code under test prints.
func (b *backend) send(message object) {
	text, err := json.Marshal(message)
	if err != nil {
		panic(err)
	}
	if _, err := b.writer.Write([]byte(record + string(text) + "\n")); err != nil {
		os.Exit(1)
	}
}

func (b *backend) answer(request object) {
	b.send(b.respond(request))
}

func (b *backend) respond(request object) (answer object) {
	defer func() {
		switch fault := recover().(type) {
		case nil:
		case unfit:
			answer = object{"refused": string(fault)}
		default:
			answer = object{"error": fmt.Sprint(fault)}
		}
	}()
	switch request["op"] {
	case "hello":
		return object{"hello": object{"protocol": protocol, "language": "Go", "comments": b.registry.comments()}}
	case "bind":
		signatures := []any{}
		for _, overload := range b.bind(request["member"].(string)) {
			signatures = append(signatures, b.registry.signature(overload))
		}
		return object{"bound": signatures}
	case "call":
		overload := b.bind(request["member"].(string))[int(request["overload"].(float64))]
		return b.call(overload, request["arguments"].([]any))
	case "show":
		return object{"value": b.encode(b.decode(request["object"], anyType), nil)}
	case "equal":
		return object{"value": same(b.decode(request["left"], anyType), b.decode(request["right"], anyType))}
	case "reset":
		clear(b.held)
		b.thrown = nil
		return object{"value": nil}
	}
	return object{"error": fmt.Sprintf("there is no op '%v'", request["op"])}
}

func (b *backend) bind(name string) []overload {
	found, ok := b.bound[name]
	if !ok {
		found = b.registry.find(name)
		b.bound[name] = found
	}
	return found
}

func (b *backend) call(o overload, arguments []any) object {
	switch {
	case o.value.IsValid():
		return object{"value": b.encode(o.value, nil)}
	case o.made != nil:
		made := reflect.New(o.made).Elem()
		for i, field := range shown(o.made) {
			if !absent(arguments[i]) {
				made.FieldByIndex(field.index).Set(b.decode(arguments[i], field.t))
			}
		}
		return object{"value": b.encode(made, nil)}
	}
	b.frame = &frame{outer: b.frame}
	defer func() {
		b.frame.Lock()
		b.frame.ended = true
		b.frame.Unlock()
		b.frame = b.frame.outer
	}()
	t := o.call.Type()
	var values []reflect.Value
	for i, at := 0, 0; i < t.NumIn(); i++ {
		switch {
		case o.background(i):
			values = append(values, reflect.ValueOf(context.Background()))
		case t.IsVariadic() && i == t.NumIn()-1:
			for ; at < len(arguments); at++ {
				values = append(values, b.decode(arguments[at], t.In(i).Elem()))
			}
		default:
			values = append(values, b.decode(arguments[at], t.In(i)))
			at++
		}
	}
	given, thrown, panicked := run(func() any {
		outs := o.call.Call(values)
		count := results(t)
		if count < len(outs) && !outs[count].IsNil() {
			return failed{outs[count].Interface().(error)}
		}
		// A sequence runs as it is read, so what it panics with is the function's.
		if count == 1 {
			return b.encode(outs[0], nil)
		}
		if count == 0 {
			return nil
		}
		items := make([]any, count)
		for i := range items {
			items[i] = b.encode(outs[i], nil)
		}
		return items
	})
	if refused, ok := thrown.(unfit); ok {
		panic(refused)
	}
	if failure, ok := given.(failed); ok {
		return b.threw(failure.error, false)
	}
	if panicked {
		return b.threw(thrown, true)
	}
	return object{"value": given}
}

type failed struct{ error }

// run calls the code under test, and gives what it panicked with apart from what it gave.
func run(work func() any) (given, thrown any, panicked bool) {
	defer func() {
		if panicked {
			thrown = recover()
		}
	}()
	panicked = true
	given = work()
	panicked = false
	return given, nil, false
}

func absent(json any) bool {
	value, ok := json.(object)
	return ok && value["absent"] != nil
}

func (b *backend) threw(thrown any, panicked bool) object {
	b.thrown = thrown
	types, message := b.registry.describe(thrown, panicked)
	return object{"threw": object{"types": types, "message": message}}
}

// describe gives the names `throws` may use for an error: the values it matches, then the type of each error it wraps; and
// `panic` for one that was not returned.
func (r *Registry) describe(thrown any, panicked bool) ([]string, string) {
	var types []string
	message := fmt.Sprint(thrown)
	if err, ok := thrown.(error); ok {
		message = err.Error()
		for _, known := range r.errors {
			if errors.Is(err, known.err) {
				types = append(types, known.name)
			}
		}
		types = r.chain(err, types)
	}
	if panicked && !slices.Contains(types, "proofmark.Refused") {
		types = append(types, "panic")
	}
	return types, message
}

func (r *Registry) chain(err error, types []string) []string {
	if own, ok := err.(*callbackThrew); ok && own.cause == nil {
		return append(types, own.types...)
	} else if !ok {
		t := reflect.TypeOf(err)
		for t.Kind() == reflect.Pointer {
			t = t.Elem()
		}
		types = append(types, r.see(t))
	}
	switch wrapper := err.(type) {
	case interface{ Unwrap() error }:
		if inner := wrapper.Unwrap(); inner != nil {
			return r.chain(inner, types)
		}
	case interface{ Unwrap() []error }:
		for _, inner := range wrapper.Unwrap() {
			types = r.chain(inner, types)
		}
	}
	return types
}

// function makes a Go function that calls the one the claim passed.
func (b *backend) function(id string, t reflect.Type) reflect.Value {
	turn := b.frame
	return reflect.MakeFunc(t, func(arguments []reflect.Value) []reflect.Value {
		turn.Lock()
		defer turn.Unlock()
		if turn.ended {
			panic("proofmark: a function the claim passed was called after the call it was passed to had returned; wait for the goroutine that calls it")
		}
		given := []any{}
		for i, argument := range arguments {
			if t.IsVariadic() && i == len(arguments)-1 {
				for at := range argument.Len() {
					given = append(given, b.encode(argument.Index(at), nil))
				}
			} else if t.In(i) != contextType {
				given = append(given, b.encode(argument, nil))
			}
		}
		b.send(object{"op": "invoke", "function": id, "arguments": given})
		return b.answered(t)
	})
}

// answered waits for what a function the claim passed gives, and serves the calls it makes meanwhile.
func (b *backend) answered(t reflect.Type) []reflect.Value {
	for {
		message, err := b.receive()
		if err != nil {
			os.Exit(1)
		}
		if message["op"] != nil {
			b.answer(message)
			continue
		}
		outs := make([]reflect.Value, t.NumOut())
		for i := range outs {
			outs[i] = reflect.Zero(t.Out(i))
		}
		count := results(t)
		if threw, ok := message["threw"].(object); ok {
			failure := b.again(threw)
			if count == len(outs) {
				panic(failure)
			}
			outs[count] = reflect.ValueOf(&failure).Elem()
			return outs
		}
		switch count {
		case 0:
		case 1:
			outs[0] = b.decode(message["value"], t.Out(0))
		default:
			items, ok := message["value"].([]any)
			if !ok || len(items) != count {
				refuse("a %s gives %d values, so the claim's function gives a list of them", t, count)
			}
			for i, item := range items {
				outs[i] = b.decode(item, t.Out(i))
			}
		}
		return outs
	}
}

// again is the error a function the claim passed failed with; it wraps the original when that was raised here.
func (b *backend) again(threw object) error {
	failure := &callbackThrew{message: threw["message"].(string)}
	for _, name := range threw["types"].([]any) {
		failure.types = append(failure.types, name.(string))
	}
	for _, panicked := range []bool{false, true} {
		if types, message := b.registry.describe(b.thrown, panicked); b.thrown != nil && message == failure.message && slices.Equal(types, failure.types) {
			failure.cause, _ = b.thrown.(error)
		}
	}
	return failure
}

// signature is an overload as a claim's arguments fit it.
func (r *Registry) signature(o overload) object {
	switch {
	case o.value.IsValid():
		return object{"parameters": []any{}, "result": r.spell(o.value.Type())}
	case o.made != nil:
		parameters := []any{}
		for _, field := range shown(o.made) {
			parameters = append(parameters, object{"name": field.name, "type": r.spell(field.t), "optional": true})
		}
		return object{"parameters": parameters, "result": r.see(o.made)}
	}
	t, names, parameters := o.call.Type(), o.parameterNames(), []any{}
	for i, name := range names {
		if o.background(i) {
			continue
		}
		taken, variadic := t.In(i), t.IsVariadic() && i == t.NumIn()-1
		if variadic {
			taken = taken.Elem()
		}
		spelled := r.spell(taken)
		if o.receiver && i == 0 {
			for taken.Kind() == reflect.Pointer {
				taken = taken.Elem()
			}
			spelled = r.see(taken)
		}
		parameters = append(parameters, object{"name": name, "type": spelled, "variadic": variadic})
		if !o.receiver || i > 0 {
			// As Go writes it: an int32 and an int64 are both an int to a claim.
			parameters[len(parameters)-1].(object)["spelled"] = []any{taken.String()}
		}
	}
	return object{"parameters": parameters, "result": r.result(t)}
}

// same is whether Go calls two values equal: by the type's own Equal method, or else deeply.
func same(left, right reflect.Value) bool {
	left, right = left.Elem(), right.Elem()
	if !left.IsValid() || !right.IsValid() {
		return left.IsValid() == right.IsValid()
	}
	if left.Kind() == reflect.Pointer && right.Kind() != reflect.Pointer {
		left = left.Elem()
	}
	if right.Kind() == reflect.Pointer && left.Kind() != reflect.Pointer {
		right = right.Elem()
	}
	if equal := left.MethodByName("Equal"); equal.IsValid() && equal.Type().NumIn() == 1 && right.Type().AssignableTo(equal.Type().In(0)) && equal.Type().NumOut() == 1 && equal.Type().Out(0).Kind() == reflect.Bool {
		return equal.Call([]reflect.Value{right})[0].Bool()
	}
	return reflect.DeepEqual(left.Interface(), right.Interface())
}
