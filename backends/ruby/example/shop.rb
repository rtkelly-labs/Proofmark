# frozen_string_literal: true

class NotFound < StandardError; end

module Shop
  PRICES = { "tea" => 250, "mug" => 650 }.freeze

  # What one item costs.
  #
  #   ```claims
  #   Shop.price
  #       "tea" -- price() --> 250
  #       "hat" -- price() --> throws NotFound
  #   ```
  def self.price(name)
    PRICES.fetch(name) { raise NotFound, name }
  end

  def self.total(names, &discount)
    names.sum { |name| discount.call(price(name)) }
  end

  def self.receipt(names)
    names.each { |name| yield name, price(name) }
  end
end

Cart = Struct.new(:owner, :names) do
  def initialize(owner, names = []) = super

  def add(name) = Cart.new(owner, names + [name])

  def total = Shop.total(names) { |price| price }
end
