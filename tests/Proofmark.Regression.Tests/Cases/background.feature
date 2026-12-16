# guards: Background and Rule steps join each scenario's claim and survive the round trip
# expect: nothing
Feature: Checkout
  Background:
    Given _payments.Charge(card, amount) == Ok(1)

  Rule: Paying
    Scenario: pays
      When cart, card ── _orders.Place(cart, card)
      Then Ok(201)
      And _audit.Log not called
