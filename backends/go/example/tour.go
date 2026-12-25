package shop

import (
	"errors"
	"regexp"
	"strings"
)

// A tour of claims in Go: every claim in these comments is run, and so is ExampleSlug beside them.

var words = regexp.MustCompile("[a-z0-9]+")

// Slug is a title as a link has it. An indented block with no arrow is an ordinary example:
//
//	link := "/posts/" + shop.Slug(title)
//
// ExampleSlug shows its use in Go; claims are the cases around it.
//
//	"Hello, World" -- slug() --> "hello-world"
//	"  two   words  " -- slug() --> "two-words"
//	"" -- slug() --> ""
func Slug(title string) string {
	return strings.Join(words.FindAllString(strings.ToLower(title), -1), "-")
}

// ErrNoShares says an amount can't be shared out.
var ErrNoShares = errors.New("no shares")

// Share shares an amount out; the first shares take what is left over.
//
//	(bill = 100)
//	bill, 4 -- share() --> [25, 25, 25, 25]
//	bill, 3 -- share() --> [34, _, 33]
//	bill, 3 -- share().size() --> 3
//	bill, 0 -- share() --> throws NoShares
//	cents: 11, ways: 4 -- share() -->
//	    [3, 3, 3, 2]
func Share(cents, ways int) ([]int, error) {
	if ways < 1 {
		return nil, ErrNoShares
	}
	shares := make([]int, ways)
	for i := range shares {
		shares[i] = cents / ways
		if i < cents%ways {
			shares[i]++
		}
	}
	return shares, nil
}

// ErrGaveUp says no attempt worked.
var ErrGaveUp = errors.New("gave up")

// Retry sends until it works, and gives the attempt that did.
//
//	3 -- retry(attempt => true) --> 1
//	3 -- retry(attempt => attempt == 2) --> 2
//	3 -- retry(attempt => false) --> throws GaveUp
func Retry(times int, send func(attempt int) bool) (int, error) {
	for attempt := 1; attempt <= times; attempt++ {
		if send(attempt) {
			return attempt, nil
		}
	}
	return 0, ErrGaveUp
}

// Notify sends to each name. The claims define send nowhere, so it stands in and records its calls.
//
//	["ada", "bob"] -- notify(send) --> send("bob") runs
//	[] -- notify(send) --> runs    (send not called)
func Notify(names []string, send func(name string)) {
	for _, name := range names {
		send(name)
	}
}

// ErrOverdrawn says an account holds too little.
var ErrOverdrawn = errors.New("overdrawn")

// Account is what somebody holds.
type Account struct {
	Owner   string `json:"owner"`
	Balance int    `json:"balance"`
}

// Withdraw gives the account with less in it.
//
//	(ada = Account("ada", 100))
//	ada -- withdraw(30) --> Account("ada", 70)
//	ada -- withdraw(30).withdraw(70).balance --> 0
//	ada -- withdraw(101) --> throws Overdrawn
//
// It gives a new account, so this does not hold:
//
//	```claims fails
//	(ada = Account("ada", 100))
//	ada -- withdraw(30) --> ada
//	```
func (a Account) Withdraw(amount int) (Account, error) {
	if amount > a.Balance {
		return a, ErrOverdrawn
	}
	return Account{a.Owner, a.Balance - amount}, nil
}
