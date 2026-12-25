package shop_test

import (
	"testing"

	proofmark "github.com/rtkelly-labs/proofmark/backends/go"
	shop "github.com/rtkelly-labs/proofmark/backends/go/example"
)

func TestClaims(t *testing.T) {
	proofmark.Test(t, proofmark.New().
		Func("Shop.price", shop.Price).
		Func("Shop.total", shop.Total).
		Func("Shop.receipt", shop.Receipt).
		Error("NotFound", shop.ErrNotFound).
		Func("Cart", shop.NewCart).
		Func("Cart", func(owner string, names []string) shop.Cart { return shop.NewCart(owner, names...) }).
		Type("Cart", shop.Cart{}),
		"../../example/shop.claims", "shop.go")
}
