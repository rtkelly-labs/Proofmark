// Package shop is the code the claims in ../../example are about.
package shop

import (
	"errors"
	"fmt"
)

// ErrNotFound says a shop has no such item.
var ErrNotFound = errors.New("not found")

var prices = map[string]int{"tea": 250, "mug": 650}

// Price is what one item costs.
//
//	```claims
//	Shop.price
//	    "tea" -- price() --> 250
//	    "hat" -- price() --> throws NotFound
//	```
func Price(name string) (int, error) {
	price, ok := prices[name]
	if !ok {
		return 0, fmt.Errorf("%s: %w", name, ErrNotFound)
	}
	return price, nil
}

// Total is what the items cost, each after its discount.
func Total(names []string, discount func(price int) int) (int, error) {
	total := 0
	for _, name := range names {
		price, err := Price(name)
		if err != nil {
			return 0, err
		}
		total += discount(price)
	}
	return total, nil
}

// Receipt gives each item and its price to line.
func Receipt(names []string, line func(name string, price int)) error {
	for _, name := range names {
		price, err := Price(name)
		if err != nil {
			return err
		}
		line(name, price)
	}
	return nil
}

// Cart is what somebody is buying.
type Cart struct {
	Owner string   `json:"owner"`
	Names []string `json:"names"`
}

// NewCart is a cart holding names.
func NewCart(owner string, names ...string) Cart { return Cart{owner, names} }

// Add gives the cart with one item more.
func (c Cart) Add(name string) Cart {
	return NewCart(c.Owner, append(c.Names[:len(c.Names):len(c.Names)], name)...)
}

// Total is what the cart costs.
func (c Cart) Total() (int, error) { return Total(c.Names, func(price int) int { return price }) }
