# frozen_string_literal: true

require "json"
require_relative "wire"

module Proofmark
  # The Ruby backend: binds a claim's member to a method or a constant and calls it (docs/18-backends.md).
  class Backend
    PROTOCOL = 1

    # Where Ruby code holds claims: after YARD's @example, or indented, which RDoc keeps as code.
    COMMENTS = { "files" => [".rb"], "blocks" => [{ "open" => "@example" }, { "indent" => "   " }] }.freeze
    RECORD = "\x1e"
    BLOCK = %i[block block].freeze

    # What a function the claim passed threw, when it was not thrown by this process.
    class CallbackThrew < StandardError
      attr_reader :types

      def initialize(types, message)
        super(message)
        @types = types
      end
    end

    # A member a claim names: how to call it, its parameters as Ruby lists them, its receiver's type and what it makes.
    Member = Struct.new(:target, :parameters, :receiver, :result)

    def initialize(reader, writer)
      @reader = reader
      @writer = writer
      @members = {}
      @held = {}
      @made = 0
      @thrown = nil
    end

    # Answers requests until the engine closes the stream.
    def serve
      while (request = receive)
        answer(request)
      end
    end

    private

    def receive
      line = @reader.gets
      line && JSON.parse(line)
    end

    # The code under test may have printed without ending its line; a message starts at its own mark.
    def send_message(message)
      $stdout.flush
      @writer.write("#{RECORD}#{JSON.generate(message, max_nesting: 1000)}\n")
      @writer.flush
    end

    def answer(request)
      send_message(respond(request))
    rescue Unfit => e
      send_message("refused" => e.message)
    rescue StandardError => e
      send_message("error" => "#{e.class}: #{e.message}")
    end

    def respond(request)
      case request["op"]
      when "hello" then { "hello" => { "protocol" => PROTOCOL, "language" => "Ruby", "comments" => COMMENTS } }
      when "bind" then { "bound" => [bind(request["member"])].compact.flat_map { |member| signatures(member) } }
      when "call" then call(bind(request["member"]), request["overload"], request["arguments"].map { |argument| decode(argument) })
      when "show" then { "value" => encode(decode(request["object"])) }
      when "equal" then { "value" => decode(request["left"]) == decode(request["right"]) }
      when "reset"
        @held.clear
        @thrown = nil
        { "value" => nil }
      else { "error" => "there is no op '#{request["op"]}'" }
      end
    end

    def call(member, overload, values)
      parameters = overload.zero? ? member.parameters : member.parameters + [BLOCK]
      positional = []
      named = {}
      block = nil
      values.each_with_index do |value, i|
        kind, name = parameters[[i, parameters.size - 1].min]
        next if value.equal?(Wire::ABSENT)

        case kind
        when :key, :keyreq then named[name] = value
        when :block then block = value
        else positional << value
        end
      end
      # A method that takes any arguments lists no block, so a function at their end is one.
      block = positional.pop if member.parameters.last&.first == :rest && positional.last.is_a?(Proc)
      { "value" => encode(member.target.call(*positional, **named, &block)) }
    rescue Unfit, SystemExit, SignalException
      raise
    rescue Exception => e # rubocop:disable Lint/RescueException -- what a member raises is its outcome, NotImplementedError too
      @thrown = e
      { "threw" => describe(e) }
    end

    def describe(thrown)
      return { "types" => thrown.types, "message" => thrown.message } if thrown.is_a?(CallbackThrew)

      { "types" => thrown.class.ancestors.grep(Class).take_while { |type| type != Object }.map { |type| name_of(type) }, "message" => thrown.message }
    end

    def invoke(id, arguments)
      send_message("op" => "invoke", "function" => id, "arguments" => arguments.map { |argument| encode(argument) })
      while (message = receive)
        if message.key?("op")
          answer(message)
        elsif (threw = message["threw"])
          # Its own exception, when it was raised here, so the code under test can rescue it.
          raise @thrown if @thrown && describe(@thrown) == threw

          raise CallbackThrew.new(threw["types"], threw["message"])
        else
          return decode(message["value"])
        end
      end
      exit!(1)
    end

    def encode(value)
      Wire.encode(value) do |object|
        id = "o#{@made += 1}"
        @held[id] = object
        [id, name_of(object.class)]
      end
    end

    def decode(json)
      Wire.decode(json, ->(id) { proc { |*arguments| invoke(id, arguments) } }, @held)
    end

    def name_of(type)
      (type.name || "anonymous").gsub("::", ".")
    end

    def bind(name)
      @members.fetch(name) { @members[name] = member(name.split(".")) }
    end

    # `Shop.Cart.total` is the constant Shop::Cart, then its instance method, its own method or a constant in it. Ruby ends
    # some names with ? or !, which a claim leaves off: `empty` is `empty?` when there is no `empty`.
    def member(path)
      *outer, own = path
      owner = outer.reduce(Object) { |scope, name| constant(scope, name) or return nil }
      spellings = [own, "#{own}?", "#{own}!"]
      unless outer.empty?
        if owner.is_a?(Class) && (name = spellings.find { |spelling| owner.method_defined?(spelling) })
          method = owner.instance_method(name)
          return Member.new(->(receiver, *rest, **named, &block) { receiver.public_send(name, *rest, **named, &block) }, [[:req, :self], *listed(method)], owner)
        end
        name = spellings.find { |spelling| own_method?(owner, spelling) }
        return Member.new(owner.method(name), listed(owner.method(name))) if name && !constant(owner, own)
      end
      found = constant(owner, own)
      return constructor(found) if found.is_a?(Class)
      return Member.new(-> { found }, []) if constant?(owner, own) && !found.is_a?(Module)

      name = outer.empty? && spellings.find { |spelling| Object.private_method_defined?(spelling, false) }
      name ? Member.new(Object.new.method(name), listed(Object.instance_method(name))) : nil
    end

    # Every module answers to `send` or `name`, and a claim that says so means its own.
    def own_method?(owner, name)
      owner.respond_to?(name) && (name == "new" || ![Module, Class, Object, Kernel, BasicObject].include?(owner.method(name).owner))
    end

    def constructor(type)
      takes = type.respond_to?(:members) && type < Data ? type.members.map { |field| [:req, field] } : listed(type.instance_method(:initialize))
      Member.new(type.method(:new), takes, nil, type)
    end

    def constant?(scope, name)
      name.match?(/\A[A-Z]/) && scope.is_a?(Module) && scope.const_defined?(name, scope.equal?(Object))
    end

    def constant(scope, name)
      scope.const_get(name, scope.equal?(Object)) if constant?(scope, name)
    end

    # A method's parameters, named; a rest parameter comes after every other.
    def listed(method)
      takes = method.parameters.reject { |kind, _| %i[keyrest nokey].include?(kind) }
      takes = takes.each_with_index.map { |(kind, name), i| [kind, name && !%i[* &].include?(name) ? name : :"argument#{i + 1}"] }
      rest, others = takes.partition { |kind, _| kind == :rest }
      others + rest
    end

    # A method that yields need not list its block, so one that lists none has an overload that takes one.
    def signatures(member)
      silent = member.parameters.none? { |kind, _| %i[block rest].include?(kind) }
      [signature(member, member.parameters), *(silent ? [signature(member, member.parameters + [BLOCK])] : [])]
    end

    def signature(member, takes)
      parameters = takes.each_with_index.map do |(kind, name), i|
        {
          "name" => name.to_s,
          "type" => if i.zero? && member.receiver then name_of(member.receiver) else kind == :block ? "function" : "dyn" end,
          "optional" => %i[opt key].include?(kind) || (kind == :block && takes.equal?(member.parameters)),
          "variadic" => kind == :rest,
          "named" => %i[key keyreq].include?(kind)
        }
      end
      { "parameters" => parameters, "result" => member.result ? name_of(member.result) : "dyn" }
    end
  end
end
