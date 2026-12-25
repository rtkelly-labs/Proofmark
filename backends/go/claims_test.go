package proofmark_test

import (
	"context"
	"errors"
	"fmt"
	"iter"
	"slices"
	"strings"
	"sync"
	"testing"

	proofmark "github.com/rtkelly-labs/proofmark/backends/go"
)

var errMissing = errors.New("missing")

type LookupError struct{ Name string }

func (e *LookupError) Error() string { return "no " + e.Name }
func (e *LookupError) Unwrap() error { return errMissing }

type Cart struct {
	Owner string `json:"owner"`
	Items map[string]int
}

func (c *Cart) Add(item string, count int) int {
	if c.Items == nil {
		c.Items = map[string]int{}
	}
	c.Items[item] += count
	return c.Items[item]
}

func newCart(owner string) *Cart { return &Cart{Owner: owner} }

func lookup(ctx context.Context, name string) (int, error) {
	if name != "tea" {
		return 0, fmt.Errorf("lookup: %w", &LookupError{name})
	}
	return 250, ctx.Err()
}

func count(to int) iter.Seq[int] {
	return func(yield func(int) bool) {
		for i := 0; i < to && yield(i); i++ {
		}
	}
}

func parallel(items []int, f func(int) int) int {
	var (
		group sync.WaitGroup
		lock  sync.Mutex
		total int
	)
	for _, item := range items {
		group.Add(1)
		go func() {
			defer group.Done()
			given := f(item)
			lock.Lock()
			defer lock.Unlock()
			total += given
		}()
	}
	group.Wait()
	return total
}

func try(find func() (int, error)) string {
	found, err := find()
	if errors.Is(err, errMissing) {
		return "missing"
	}
	return fmt.Sprint("found ", found)
}

func shop() *proofmark.Registry {
	return proofmark.New().
		Type("Cart", Cart{}).
		Error("ErrMissing", errMissing).
		Func("Shop.Lookup", lookup).
		Func("Shop.Count", count).
		Func("Shop.Pairs", slices.All[[]string]).
		Func("Shop.Cut", strings.Cut).
		Func("Shop.Crash", func(items []int, at int) int { return items[at] }).
		Func("Shop.Parallel", parallel).
		Func("Shop.Try", try).
		Func("Shop.New", newCart).
		Func("Shop.Small", func(n int8) int8 { return n + 1 }).
		Func("Shop.Width", func(value int32) int { return 32 }).
		Func("Shop.Width", func(value int64) int { return 64 }).
		Func("Shop.Width", func(value string) int { return len(value) })
}

func TestClaims(t *testing.T) {
	proofmark.Test(t, shop(), "claims")
}
