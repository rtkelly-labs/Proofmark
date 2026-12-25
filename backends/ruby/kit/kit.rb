# frozen_string_literal: true

# The conformance kit's library in Ruby: what backends/conformance claims.

class DivideByZero < StandardError; end

Point = Data.define(:x, :y) do
  def translate(dx, dy) = Point.new(x + dx, y + dy)
end

class Counter
  attr_reader :count

  def initialize(count)
    @count = count
  end

  def increment
    @count += 1
  end
end

module Kit
  module_function

  def version = "1.0"

  def echo(value) = value

  def add(a, b) = a + b

  def scale(x, by = 2.0) = x * by

  def join(separator, *parts) = parts.join(separator)

  def describe(value) = value.is_a?(Integer) ? "int" : "string"

  def divide(a, b)
    raise DivideByZero, "#{a} / 0" if b.zero?

    a / b
  end

  def split(text, separator = ",") = text.split(separator)

  def tally(words) = words.tally

  def apply(x, f) = f.call(x)

  def combine(x, y, f) = f.call(x, y)

  def map(items, &) = items.map(&)

  def each(items) = items.each { |item| yield item }.then { nil }

  def orElse(value, fallback) = value.nil? ? fallback.call : value # rubocop:disable Naming/MethodName -- the kit's name for it

  def shout(text)
    puts text
    print text
    text.upcase
  end

  def exit(code) = Process.exit!(code)

  def sleep(milliseconds)
    Kernel.sleep(milliseconds / 1000.0)
    milliseconds
  end
end
