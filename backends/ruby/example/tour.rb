# frozen_string_literal: true

# A tour of claims in Ruby: every claim in these comments is run.
module Tour
  class NoShares < StandardError; end
  class GaveUp < StandardError; end
  class Overdrawn < StandardError; end

  # A title as a link has it.
  #
  # @example With no arrow, an ordinary example
  #   Tour.slug("Hello, World") #=> "hello-world"
  #
  # @example
  #   "Hello, World" -- slug() --> "hello-world"
  #   "  two   words  " -- slug() --> "two-words"
  #   "" -- slug() --> ""
  def self.slug(title) = title.downcase.scan(/[a-z0-9]+/).join("-")

  # Shares an amount out; the first shares take what is left over.
  #
  # @example
  #   (bill = 100)
  #   bill, 4 -- share() --> [25, 25, 25, 25]
  #   bill, 3 -- share() --> [34, _, 33]
  #   bill, 3 -- share().size() --> 3
  #   bill, 0 -- share() --> throws NoShares
  #   cents: 11, ways: 4 -- share() -->
  #     [3, 3, 3, 2]
  def self.share(cents, ways)
    raise NoShares if ways < 1

    Array.new(ways) { |i| cents / ways + (i < cents % ways ? 1 : 0) }
  end

  # Sends until it works, and gives the attempt that did.
  #
  # @example
  #   3 -- retry(attempt => true) --> 1
  #   3 -- retry(attempt => attempt == 2) --> 2
  #   3 -- retry(attempt => false) --> throws GaveUp
  def self.retry(times, &send) = (1..times).find(&send) || raise(GaveUp)

  # Sends to each name. The claims define send nowhere, so it stands in and records its calls.
  #
  # @example
  #   ["ada", "bob"] -- notify(send) --> send("bob") runs
  #   [] -- notify(send) --> runs    (send not called)
  def self.notify(names, &send) = names.each(&send)

  Account = Struct.new(:owner, :balance) do
    # The account with less in it.
    #
    # @example
    #   (ada = Account("ada", 100))
    #   ada -- withdraw(30) --> Account("ada", 70)
    #   ada -- withdraw(30).withdraw(70).balance --> 0
    #   ada -- withdraw(101) --> throws Overdrawn
    #
    # @example It gives a new account, so this does not hold
    #   ```claims fails
    #   (ada = Account("ada", 100))
    #   ada -- withdraw(30) --> ada
    #   ```
    def withdraw(amount)
      raise Overdrawn, owner if amount > balance

      Account.new(owner, balance - amount)
    end
  end
end
