package shop_test

import (
	"fmt"
	"testing"

	proofmark "github.com/rtkelly-labs/proofmark/backends/go"
	shop "github.com/rtkelly-labs/proofmark/backends/go/example"
)

func ExampleSlug() {
	fmt.Println(shop.Slug("Hello, World"))
	// Output: hello-world
}

func TestTour(t *testing.T) {
	proofmark.Test(t, proofmark.New().
		Func("slug", shop.Slug).
		Func("share", shop.Share).
		Func("retry", shop.Retry).
		Func("notify", shop.Notify).
		Func("Account", func(owner string, balance int) shop.Account { return shop.Account{Owner: owner, Balance: balance} }).
		Type("Account", shop.Account{}).
		Error("NoShares", shop.ErrNoShares).
		Error("GaveUp", shop.ErrGaveUp).
		Error("Overdrawn", shop.ErrOverdrawn),
		"tour.go")
}
