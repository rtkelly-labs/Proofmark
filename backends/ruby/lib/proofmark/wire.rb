# frozen_string_literal: true

require "set"
require "time"

module Proofmark
  # A value no claim can hold, with why.
  class Unfit < StandardError; end

  # The values that cross between the engine and Ruby, as docs/18-backends.md defines them.
  module Wire
    # An optional argument the claim left out.
    ABSENT = Object.new.freeze

    module_function

    # The JSON for a value; the block keeps an object here and gives its id and its type's name.
    def encode(value, within = [], &handle)
      case value
      when nil, true, false then return value
      when String then return text(value)
      when Symbol then return value.to_s
      when Integer then return integer(value)
      when Float then return { "double" => double(value) }
      when Time then return { "timestamp" => value.getutc.iso8601(9) }
      end
      raise Unfit, "a value that holds itself has no claim value; claim a part of it" if within.any? { |outer| outer.equal?(value) }

      inner = within + [value]
      case value
      when Hash then { "map" => value.map { |key, item| [encode(key, inner, &handle), encode(item, inner, &handle)] } }
      when Array, Set, Enumerator then value.map { |item| encode(item, inner, &handle) }
      when Range
        raise Unfit, "#{value} has no end, so no claim value holds it; claim its first items" unless value.begin && value.end

        value.map { |item| encode(item, inner, &handle) }
      else object(value, inner, &handle)
      end
    end

    # The value of some JSON; `callback` makes a lambda for a handle, and `held` finds an object kept here.
    def decode(json, callback, held)
      return json.map { |item| decode(item, callback, held) } if json.is_a?(Array)
      return json unless json.is_a?(Hash)

      tag, body = json.first
      case tag
      when "int", "uint" then Integer(body, 10)
      when "double" then { "NaN" => Float::NAN, "Infinity" => Float::INFINITY, "-Infinity" => -Float::INFINITY }.fetch(body) { Float(body) }
      when "bytes" then body.unpack1("m0")
      when "map" then body.to_h { |key, value| [decode(key, callback, held), decode(value, callback, held)] }
      when "timestamp" then Time.iso8601(body)
      # Ruby counts time in seconds.
      when "duration" then body.delete_suffix("s").to_r.then { |seconds| seconds.denominator == 1 ? seconds.to_i : seconds.to_f }
      when "function" then callback.call(body)
      when "object" then held.fetch(body)
      when "absent" then ABSENT
      else raise ArgumentError, "#{json} is no value of this protocol"
      end
    end

    # Ruby's text and bytes are one type: a string that is not text crosses as bytes.
    def text(value)
      plain = value.encoding == Encoding::BINARY ? nil : value.encode(Encoding::UTF_8)
      plain&.valid_encoding? ? plain : { "bytes" => [value].pack("m0") }
    rescue EncodingError
      { "bytes" => [value].pack("m0") }
    end

    def integer(value)
      return { "int" => value.to_s } if value.between?(-(2**63), 2**63 - 1)
      return { "uint" => value.to_s } if value.between?(0, 2**64 - 1)

      raise Unfit, "#{value} is past 64 bits, so no claim value holds it; claim a part of it"
    end

    def double(value)
      return "NaN" if value.nan?

      value.infinite? ? "#{"-" if value.negative?}Infinity" : value.to_s
    end

    def object(value, inner, &handle)
      id, type = handle.call(value)
      fields = fields(value).map { |name, field| [name, encode(field, inner, &handle)] }
      { "object" => id, "type" => type, **(fields.empty? ? {} : { "view" => { "map" => fields } }) }
    rescue Unfit
      # It holds itself, or more than a claim can: it still crosses, without its fields.
      { "object" => id, "type" => type }
    end

    # An object's fields, which an outcome can read: a Struct's or Data's members, else its instance variables.
    def fields(value)
      return value.to_h.transform_keys(&:to_s) if value.is_a?(Struct) || value.is_a?(Data)

      value.instance_variables.to_h { |name| [name.to_s.delete_prefix("@"), value.instance_variable_get(name)] }
    end

    private_class_method :text, :integer, :double, :object, :fields
  end
end
