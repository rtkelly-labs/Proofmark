package proofmark

import (
	"encoding/base64"
	"fmt"
	"math"
	"math/big"
	"reflect"
	"strconv"
	"strings"
	"time"
	"unicode/utf8"
)

// unfit is why a value has no claim value, or no Go one.
type unfit string

func (u unfit) Error() string { return string(u) }

func refuse(format string, arguments ...any) { panic(unfit(fmt.Sprintf(format, arguments...))) }

type object = map[string]any

var (
	timeType     = reflect.TypeFor[time.Time]()
	durationType = reflect.TypeFor[time.Duration]()
	bigType      = reflect.TypeFor[big.Int]()
	errorType    = reflect.TypeFor[error]()
	anyType      = reflect.TypeFor[any]()
)

// encode gives the JSON for a value; keep holds an object here and gives its id.
func (b *backend) encode(value reflect.Value, within []uintptr) any {
	if !value.IsValid() {
		return nil
	}
	t := value.Type()
	switch t {
	case timeType:
		return object{"timestamp": value.Interface().(time.Time).UTC().Format(time.RFC3339Nano)}
	case durationType:
		return object{"duration": seconds(value.Interface().(time.Duration))}
	case bigType:
		whole := value.Interface().(big.Int)
		switch {
		case whole.IsInt64():
			return object{"int": whole.String()}
		case whole.IsUint64():
			return object{"uint": whole.String()}
		}
		refuse("%s is past 64 bits, so no claim value holds it; claim a part of it", &whole)
	}
	switch t.Kind() {
	case reflect.Bool:
		return value.Bool()
	case reflect.Int, reflect.Int8, reflect.Int16, reflect.Int32, reflect.Int64:
		return object{"int": strconv.FormatInt(value.Int(), 10)}
	case reflect.Uint, reflect.Uint8, reflect.Uint16, reflect.Uint32, reflect.Uint64, reflect.Uintptr:
		return object{"uint": strconv.FormatUint(value.Uint(), 10)}
	case reflect.Float32:
		return object{"double": double(value.Float(), 32)}
	case reflect.Float64:
		return object{"double": double(value.Float(), 64)}
	case reflect.String:
		if text := value.String(); utf8.ValidString(text) {
			return text
		}
		return object{"bytes": base64.StdEncoding.EncodeToString([]byte(value.String()))}
	case reflect.Interface:
		return b.encode(value.Elem(), within)
	case reflect.Pointer, reflect.Map, reflect.Slice:
		if value.IsNil() && t.Kind() == reflect.Pointer {
			return nil
		}
		for _, outer := range within {
			if outer == value.Pointer() && value.Pointer() != 0 && t.Kind() != reflect.Slice {
				refuse("a value that holds itself has no claim value; claim a part of it")
			}
		}
		within = append(within[:len(within):len(within)], value.Pointer())
	case reflect.Func:
		if t.CanSeq() || t.CanSeq2() {
			return b.sequence(value, within)
		}
		refuse("a %s has no claim value; claim what it gives", t)
	case reflect.Chan, reflect.Complex64, reflect.Complex128, reflect.UnsafePointer:
		refuse("a %s has no claim value; claim a part of it", t)
	}
	switch t.Kind() {
	case reflect.Slice, reflect.Array:
		if t.Elem().Kind() == reflect.Uint8 {
			bytes := make([]byte, value.Len())
			reflect.Copy(reflect.ValueOf(bytes), value)
			return object{"bytes": base64.StdEncoding.EncodeToString(bytes)}
		}
		items := make([]any, value.Len())
		for i := range items {
			items[i] = b.encode(value.Index(i), within)
		}
		return items
	case reflect.Map:
		entries := make([]any, 0, value.Len())
		for _, key := range value.MapKeys() {
			entries = append(entries, []any{b.encode(key, within), b.encode(value.MapIndex(key), within)})
		}
		return object{"map": entries}
	}
	if t.Kind() == reflect.Pointer && t.Elem() != bigType && t.Elem().Kind() != reflect.Struct {
		return b.encode(value.Elem(), within)
	}
	if t.Kind() == reflect.Pointer && t.Elem() == bigType {
		return b.encode(value.Elem(), within)
	}
	return b.object(value, within)
}

// object keeps a struct here, and shows its exported fields.
func (b *backend) object(value reflect.Value, within []uintptr) (json object) {
	fields := value
	if value.Kind() == reflect.Pointer {
		fields = value.Elem()
	}
	b.made++
	id := fmt.Sprintf("o%d", b.made)
	b.held[id] = value
	json = object{"object": id, "type": b.registry.see(fields.Type())}
	defer func() {
		// It holds itself, or more than a claim can: it still crosses, without its fields.
		if fault := recover(); fault != nil {
			if _, ok := fault.(unfit); !ok {
				panic(fault)
			}
		}
	}()
	var view []any
	for _, field := range shown(fields.Type()) {
		view = append(view, []any{field.name, b.encode(fields.FieldByIndex(field.index), within)})
	}
	if view != nil {
		json["view"] = object{"map": view}
	}
	return json
}

func (b *backend) sequence(value reflect.Value, within []uintptr) any {
	items := []any{}
	if value.Type().CanSeq() {
		for item := range value.Seq() {
			items = append(items, b.encode(item, within))
		}
		return items
	}
	for key, item := range value.Seq2() {
		items = append(items, []any{b.encode(key, within), b.encode(item, within)})
	}
	return items
}

type shownField struct {
	name  string
	index []int
	t     reflect.Type
}

// shown is a struct's exported fields, by the names its JSON has when a tag gives them.
func shown(t reflect.Type) []shownField {
	var fields []shownField
	for i := range t.NumField() {
		field := t.Field(i)
		if !field.IsExported() {
			continue
		}
		name, _, _ := strings.Cut(field.Tag.Get("json"), ",")
		if name == "" || name == "-" {
			name = field.Name
		}
		fields = append(fields, shownField{name, field.Index, field.Type})
	}
	return fields
}

func double(value float64, bits int) string {
	switch {
	case math.IsNaN(value):
		return "NaN"
	case math.IsInf(value, 0):
		return strings.TrimPrefix(strconv.FormatFloat(value, 'g', -1, bits)+"inity", "+")
	}
	return strconv.FormatFloat(value, 'g', -1, bits)
}

func seconds(value time.Duration) string {
	sign, nanos := "", uint64(value)
	if value < 0 {
		sign, nanos = "-", -nanos
	}
	return fmt.Sprintf("%s%d.%09ds", sign, nanos/1e9, nanos%1e9)
}

// decode gives some JSON's value as the Go type that takes it.
func (b *backend) decode(json any, t reflect.Type) reflect.Value {
	if t.Kind() == reflect.Interface && json != nil {
		return b.boxed(json, t)
	}
	if t.Kind() == reflect.Pointer && json != nil && !kept(json) {
		pointer := reflect.New(t.Elem())
		pointer.Elem().Set(b.decode(json, t.Elem()))
		return pointer
	}
	value := reflect.New(t).Elem()
	switch json := json.(type) {
	case nil:
		return value
	case bool:
		check(t, reflect.Bool, "a bool")
		value.SetBool(json)
	case string:
		check(t, reflect.String, "text")
		value.SetString(json)
	case []any:
		if t.Kind() == reflect.Array && t.Len() != len(json) {
			refuse("%s holds %d, not %d", t, t.Len(), len(json))
		}
		if t.Kind() == reflect.Slice {
			value.Set(reflect.MakeSlice(t, len(json), len(json)))
		} else {
			check(t, reflect.Array, "a list")
		}
		for i, item := range json {
			value.Index(i).Set(b.decode(item, t.Elem()))
		}
	case object:
		tag, body := tagged(json)
		b.tagged(tag, body, value)
	}
	return value
}

func kept(json any) bool {
	value, ok := json.(object)
	return ok && value["object"] != nil
}

// tagged is the part of a value that says what it is: a function has its arity beside its name.
func tagged(json object) (string, any) {
	for tag, body := range json {
		if tag != "arity" {
			return tag, body
		}
	}
	return "", nil
}

func check(t reflect.Type, kind reflect.Kind, what string) {
	if t.Kind() != kind {
		refuse("Go's %s can't hold %s", t, what)
	}
}

// boxed gives a value at an interface, as the Go type its literal has.
func (b *backend) boxed(json any, t reflect.Type) reflect.Value {
	natural := map[string]reflect.Type{
		"int": reflect.TypeFor[int](), "uint": reflect.TypeFor[uint](), "double": reflect.TypeFor[float64](), "bytes": reflect.TypeFor[[]byte](),
		"timestamp": timeType, "duration": durationType, "function": reflect.TypeFor[func(...any) any](),
	}
	var held reflect.Value
	switch json := json.(type) {
	case bool:
		held = reflect.ValueOf(json)
	case string:
		held = reflect.ValueOf(json)
	case []any:
		held = b.decode(json, reflect.TypeFor[[]any]())
	case object:
		switch tag, body := tagged(json); tag {
		case "object":
			held = b.held[body.(string)]
		case "map":
			held = b.decode(json, reflect.TypeFor[map[any]any]())
			if named := b.named(held); named.IsValid() {
				held = named
			}
		default:
			held = b.decode(json, natural[tag])
		}
	}
	if !held.Type().AssignableTo(t) {
		refuse("%s is no %s", held.Type(), t)
	}
	value := reflect.New(t).Elem()
	value.Set(held)
	return value
}

// named is a map whose every key is text, as Go's own JSON makes it: a map[string]any.
func (b *backend) named(held reflect.Value) reflect.Value {
	named := make(map[string]any, held.Len())
	for key, item := range held.Interface().(map[any]any) {
		text, ok := key.(string)
		if !ok {
			return reflect.Value{}
		}
		named[text] = item
	}
	return reflect.ValueOf(named)
}

func (b *backend) tagged(tag string, body any, value reflect.Value) {
	t := value.Type()
	switch tag {
	case "int", "uint":
		whole(body.(string), value)
	case "double":
		number, _ := strconv.ParseFloat(strings.TrimSuffix(body.(string), "inity"), 64)
		if !value.CanFloat() {
			refuse("Go's %s can't hold a double", t)
		}
		value.SetFloat(number)
	case "bytes":
		bytes, err := base64.StdEncoding.DecodeString(body.(string))
		if err != nil {
			panic(err)
		}
		switch {
		case t.Kind() == reflect.Slice && t.Elem().Kind() == reflect.Uint8:
			value.SetBytes(bytes)
		case t.Kind() == reflect.Array && t.Elem().Kind() == reflect.Uint8 && t.Len() == len(bytes):
			reflect.Copy(value, reflect.ValueOf(bytes))
		default:
			refuse("Go's %s can't hold these %d bytes", t, len(bytes))
		}
	case "timestamp":
		when, err := time.Parse(time.RFC3339Nano, body.(string))
		if err != nil {
			panic(err)
		}
		assign(value, reflect.ValueOf(when))
	case "duration":
		length, err := time.ParseDuration(body.(string))
		if err != nil {
			refuse("Go's time.Duration can't hold %s", body)
		}
		assign(value, reflect.ValueOf(length))
	case "map":
		b.fill(body.([]any), value)
	case "function":
		check(t, reflect.Func, "a function")
		value.Set(b.function(body.(string), t))
	case "object":
		held := b.held[body.(string)]
		switch {
		case held.Kind() == reflect.Pointer && t.Kind() != reflect.Pointer:
			held = held.Elem()
		case held.Kind() != reflect.Pointer && t.Kind() == reflect.Pointer:
			// A method on a variable's address changes the variable, so the object kept is now what the pointer is to.
			pointer := reflect.New(held.Type())
			pointer.Elem().Set(held)
			b.held[body.(string)], held = pointer, pointer
		}
		assign(value, held)
	default:
		panic(fmt.Sprintf("'%s' is no value of this protocol", tag))
	}
}

func assign(value, held reflect.Value) {
	if !held.Type().AssignableTo(value.Type()) {
		refuse("%s is no %s", held.Type(), value.Type())
	}
	value.Set(held)
}

func whole(digits string, value reflect.Value) {
	number, _ := new(big.Int).SetString(digits, 10)
	switch {
	case value.Type() == bigType:
		value.Set(reflect.ValueOf(*number))
	case value.CanInt() && number.IsInt64() && !value.OverflowInt(number.Int64()):
		value.SetInt(number.Int64())
	case value.CanUint() && number.IsUint64() && !value.OverflowUint(number.Uint64()):
		value.SetUint(number.Uint64())
	case value.CanFloat():
		near, _ := new(big.Float).SetInt(number).Float64()
		value.SetFloat(near)
	default:
		refuse("%s does not fit Go's %s", digits, value.Type())
	}
}

// fill sets a map from its entries, or a struct's fields from a map that names them.
func (b *backend) fill(entries []any, value reflect.Value) {
	t := value.Type()
	if t.Kind() == reflect.Struct {
		for _, entry := range entries {
			pair, set := entry.([]any), false
			for _, field := range shown(t) {
				if field.name == pair[0] || t.FieldByIndex(field.index).Name == pair[0] {
					value.FieldByIndex(field.index).Set(b.decode(pair[1], field.t))
					set = true
				}
			}
			if !set {
				refuse("%s has no field %v", t, pair[0])
			}
		}
		return
	}
	check(t, reflect.Map, "a map")
	value.Set(reflect.MakeMapWithSize(t, len(entries)))
	for _, entry := range entries {
		pair := entry.([]any)
		value.SetMapIndex(b.decode(pair[0], t.Key()), b.decode(pair[1], t.Elem()))
	}
}

// spell is a Go type in the protocol's spelling.
func (r *Registry) spell(t reflect.Type) string {
	switch t {
	case timeType:
		return "timestamp"
	case durationType:
		return "duration"
	case bigType:
		return "int"
	}
	switch t.Kind() {
	case reflect.Bool:
		return "bool"
	case reflect.Int, reflect.Int8, reflect.Int16, reflect.Int32, reflect.Int64:
		return "int"
	case reflect.Uint, reflect.Uint8, reflect.Uint16, reflect.Uint32, reflect.Uint64, reflect.Uintptr:
		return "uint"
	case reflect.Float32, reflect.Float64:
		return "double"
	case reflect.String:
		return "string"
	case reflect.Pointer:
		return strings.TrimSuffix(r.spell(t.Elem()), "?") + "?"
	case reflect.Slice, reflect.Array:
		nil := ""
		if t.Kind() == reflect.Slice {
			nil = "?"
		}
		if t.Elem().Kind() == reflect.Uint8 {
			return "bytes" + nil
		}
		return "list(" + r.spell(t.Elem()) + ")" + nil
	case reflect.Map:
		return "map(" + r.spell(t.Key()) + ", " + r.spell(t.Elem()) + ")?"
	case reflect.Struct:
		return r.see(t)
	case reflect.Func:
		if t.CanSeq() || t.CanSeq2() {
			return "list"
		}
		if t.IsVariadic() {
			return "function"
		}
		taken := make([]string, t.NumIn())
		for i := range taken {
			taken[i] = r.spell(t.In(i))
		}
		return "function(" + strings.Join(taken, ", ") + ") -> " + r.result(t)
	}
	return "dyn"
}

// result is what a function gives a claim: its results less a last error, which is thrown.
func (r *Registry) result(t reflect.Type) string {
	switch outs := results(t); outs {
	case 0:
		return "null"
	case 1:
		return r.spell(t.Out(0))
	default:
		return "list"
	}
}

func results(t reflect.Type) int {
	if count := t.NumOut(); count == 0 || t.Out(count-1) != errorType {
		return count
	}
	return t.NumOut() - 1
}
