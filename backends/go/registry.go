// Package proofmark runs Proofmark claims against Go. A Go program has no list of its own functions, so a test names the
// ones its claims are about:
//
//	func TestClaims(t *testing.T) {
//		shop := proofmark.New()
//		shop.Func("Shop.Total", Total)
//		shop.Type("Cart", Cart{})
//		shop.Error("ErrEmpty", ErrEmpty)
//		proofmark.Test(t, shop, "claims")
//	}
//
// docs/18-backends.md describes how each Go value crosses to a claim.
package proofmark

import (
	"context"
	"fmt"
	"go/ast"
	"go/parser"
	"go/token"
	"maps"
	"reflect"
	"runtime"
	"slices"
	"strings"
	"unicode"
	"unicode/utf8"
)

// Registry holds the members claims may name.
type Registry struct {
	funcs  map[string][]overload
	types  map[string]reflect.Type
	names  map[reflect.Type]string
	errors []sentinel
}

type sentinel struct {
	name string
	err  error
}

// overload is one function a member's name calls.
type overload struct {
	// call runs it; nil for a member that is a value.
	call reflect.Value
	// value is what a member that is no function holds.
	value reflect.Value
	// made is the struct a constructor fills field by field.
	made reflect.Type
	// receiver is whether the first parameter is the value a method is called on.
	receiver bool
	params   []string
}

// New makes a registry with nothing in it.
func New() *Registry {
	return &Registry{funcs: map[string][]overload{}, types: map[string]reflect.Type{}, names: map[reflect.Type]string{}}
}

// Func lets claims call f by a name. Parameters take the names f's source gives them, unless params gives others. A name
// given twice has two overloads.
func (r *Registry) Func(name string, f any, params ...string) *Registry {
	call := reflect.ValueOf(f)
	if call.Kind() != reflect.Func || call.IsNil() {
		panic(fmt.Sprintf("proofmark: %s is given %T, which is no function; use Value for a constant", name, f))
	}
	r.funcs[name] = append(r.funcs[name], overload{call: call, params: params})
	for i := range call.Type().NumIn() {
		r.see(call.Type().In(i))
	}
	for i := range call.Type().NumOut() {
		r.see(call.Type().Out(i))
	}
	return r
}

// Value lets claims read a constant or a variable by a name; give a variable's address to read it as it is at each claim.
func (r *Registry) Value(name string, value any) *Registry {
	r.funcs[name] = append(r.funcs[name], overload{value: reflect.ValueOf(value)})
	return r
}

// Type lets claims make a struct from its exported fields, and call its methods. Example is any value of the type. A type
// that only crosses, as a result, needs no call: its methods are found by its package and name, such as shop.Cart.Total.
func (r *Registry) Type(name string, example any) *Registry {
	t := reflect.TypeOf(example)
	for t.Kind() == reflect.Pointer {
		t = t.Elem()
	}
	r.types[name], r.names[t] = t, name
	return r
}

// Error lets a claim name an error value: `throws ErrEmpty` holds for any error that errors.Is matches to it.
func (r *Registry) Error(name string, err error) *Registry {
	r.errors = append(r.errors, sentinel{name, err})
	return r
}

// see keeps a type a signature mentions, so a claim can name its methods.
func (r *Registry) see(t reflect.Type) string {
	for t.Kind() == reflect.Pointer || t.Kind() == reflect.Slice || t.Kind() == reflect.Array {
		t = t.Elem()
	}
	if name, ok := r.names[t]; ok {
		return name
	}
	if t.Name() == "" || t.PkgPath() == "" {
		return t.String()
	}
	r.types[t.String()], r.names[t] = t, t.String()
	return t.String()
}

// find is the overloads of a member: a function given its name, a type's method or field, or a struct type itself.
func (r *Registry) find(name string) []overload {
	if known := r.funcs[name]; known != nil {
		return known
	}
	if t, ok := r.types[name]; ok && t.Kind() == reflect.Struct {
		return []overload{{made: t}}
	}
	dot := strings.LastIndexByte(name, '.')
	if dot < 0 {
		return nil
	}
	t, ok := r.types[name[:dot]]
	if !ok {
		return nil
	}
	own := name[dot+1:]
	for _, spelled := range []string{own, exported(own)} {
		// A method of the value has its own source; the pointer's copy of it is one the compiler wrote.
		for _, receiver := range []reflect.Type{t, reflect.PointerTo(t)} {
			if method, ok := receiver.MethodByName(spelled); ok && t.Kind() != reflect.Interface {
				return []overload{{call: method.Func, receiver: true}}
			}
		}
	}
	return nil
}

// comments says where Go code holds claims: indented by a tab, which gofmt and godoc keep as code, and for which members.
func (r *Registry) comments() object {
	members := slices.Collect(maps.Keys(r.funcs))
	for name, t := range r.types {
		// A type seen in a signature before Type named it has both names.
		if r.names[t] != name {
			continue
		}
		for i := range reflect.PointerTo(t).NumMethod() {
			members = append(members, name+"."+reflect.PointerTo(t).Method(i).Name)
		}
	}
	return object{"files": []string{".go"}, "blocks": []object{{"indent": "\t"}}, "members": members}
}

// exported is a name as Go exports it, so a claim may write translate for Translate.
func exported(name string) string {
	first, size := utf8.DecodeRuneInString(name)
	return string(unicode.ToUpper(first)) + name[size:]
}

var contextType = reflect.TypeFor[context.Context]()

// background is whether a parameter is a context, which no claim gives: the call has the background one.
func (o overload) background(i int) bool {
	return o.call.Type().In(i) == contextType
}

// parameterNames gives a function's parameter names, as its source has them when the source is there to read.
func (o overload) parameterNames() []string {
	names := make([]string, o.call.Type().NumIn())
	for i := range names {
		names[i] = fmt.Sprintf("argument%d", i+1)
	}
	first := 0
	if o.receiver {
		names[0], first = "this", 1
	}
	if len(o.params) > 0 {
		// Contexts are no parameter of a claim's, so the names given skip them.
		given := o.params
		for i := first; i < len(names) && len(given) > 0; i++ {
			if !o.background(i) {
				names[i], given = given[0], given[1:]
			}
		}
		return names
	}
	for i, name := range sourceNames(o.call, len(names)-first) {
		if name != "" && name != "_" {
			names[first+i] = name
		}
	}
	return names
}

// sourceNames reads the names of a function's parameters from the file it was compiled from, or gives none.
func sourceNames(f reflect.Value, count int) []string {
	code := runtime.FuncForPC(f.Pointer())
	if code == nil {
		return nil
	}
	path, line := code.FileLine(code.Entry())
	files := token.NewFileSet()
	file, err := parser.ParseFile(files, path, nil, parser.SkipObjectResolution)
	if err != nil {
		return nil
	}
	var found []string
	ast.Inspect(file, func(node ast.Node) bool {
		var signature *ast.FuncType
		switch node := node.(type) {
		case *ast.FuncDecl:
			signature = node.Type
		case *ast.FuncLit:
			signature = node.Type
		default:
			return true
		}
		if files.Position(signature.Pos()).Line != line {
			return true
		}
		var names []string
		for _, field := range signature.Params.List {
			for _, name := range field.Names {
				names = append(names, name.Name)
			}
		}
		if found == nil && len(names) == count {
			found = names
		}
		return true
	})
	return found
}
