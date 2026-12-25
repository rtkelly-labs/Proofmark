// The conformance kit's library in Go, as a backend of its own: what backends/conformance claims.
package main

import (
	"errors"
	"fmt"
	"log"
	"os"
	"strings"
	"time"

	proofmark "github.com/rtkelly-labs/proofmark/backends/go"
)

var errDivideByZero = errors.New("divided by zero")

// Point is a value with methods of its own.
type Point struct {
	X int `json:"x"`
	Y int `json:"y"`
}

// Translate gives a new point.
func (p Point) Translate(dx, dy int) Point { return Point{p.X + dx, p.Y + dy} }

// Counter changes as it is used.
type Counter struct {
	Count int `json:"count"`
}

// Increment changes the counter.
func (c *Counter) Increment() int {
	c.Count++
	return c.Count
}

func echo(value any) any { return value }

func add(a, b int) int { return a + b }

func scale(x, by float64) float64 { return x * by }

func join(separator string, parts ...string) string { return strings.Join(parts, separator) }

func describeInt(value int) string { return "int" }

func describeString(value string) string { return "string" }

func divide(a, b int) (int, error) {
	if b == 0 {
		return 0, fmt.Errorf("%d / 0: %w", a, errDivideByZero)
	}
	return a / b, nil
}

func split(text, separator string) []string { return strings.Split(text, separator) }

func tally(words []string) map[string]int {
	counts := map[string]int{}
	for _, word := range words {
		counts[word]++
	}
	return counts
}

func apply(x int, f func(int) int) int { return f(x) }

func combine(x, y int, f func(int, int) int) int { return f(x, y) }

func mapped(items []int, f func(int) int) []int {
	made := make([]int, 0, len(items))
	for _, item := range items {
		made = append(made, f(item))
	}
	return made
}

func each(items []int, visit func(int)) {
	for _, item := range items {
		visit(item)
	}
}

func orElse(value *int, fallback func() int) int {
	if value == nil {
		return fallback()
	}
	return *value
}

func shout(text string) string {
	fmt.Println(text)
	fmt.Print(text)
	return strings.ToUpper(text)
}

func sleep(milliseconds int) int {
	time.Sleep(time.Duration(milliseconds) * time.Millisecond)
	return milliseconds
}

func main() {
	kit := proofmark.New().
		Type("Point", Point{}).
		Type("Counter", Counter{}).
		Error("DivideByZero", errDivideByZero).
		Value("Kit.version", "1.0").
		Func("Kit.echo", echo).
		Func("Kit.add", add).
		Func("Kit.scale", func(x float64) float64 { return scale(x, 2) }).
		Func("Kit.scale", scale).
		Func("Kit.join", join).
		Func("Kit.describe", describeInt).
		Func("Kit.describe", describeString).
		Func("Kit.divide", divide).
		Func("Kit.split", func(text string) []string { return split(text, ",") }).
		Func("Kit.split", split).
		Func("Kit.tally", tally).
		Func("Kit.apply", apply).
		Func("Kit.combine", combine).
		Func("Kit.map", mapped).
		Func("Kit.each", each).
		Func("Kit.orElse", orElse).
		Func("Kit.shout", shout).
		Func("Kit.exit", os.Exit).
		Func("Kit.sleep", sleep)
	if err := proofmark.Serve(kit); err != nil {
		log.Fatal(err)
	}
}
