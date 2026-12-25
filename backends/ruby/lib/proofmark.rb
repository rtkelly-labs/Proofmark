# frozen_string_literal: true

require "json"
require "open3"
require "rbconfig"

# Runs claims from Ruby: starts `proofmark run` over the Ruby backend, and gives each claim as a test.
module Proofmark
  # One claim's result; `code` and `message` are nil when it holds.
  ClaimResult = Struct.new(:file, :line, :column, :member, :claim, :outcome, :code, :message, keyword_init: true) do
    def passed? = outcome == "passed"

    def to_s = "#{file}:#{line}: #{code} #{message}"
  end

  module_function

  # Runs the claims of some files against some libraries; PROOFMARK names the engine when it is not on the path.
  def run(paths, libraries, directory: Dir.pwd)
    backend = [RbConfig.ruby, *$LOAD_PATH.map { |path| "-I#{path}" }, File.expand_path("../exe/proofmark-ruby", __dir__)]
    out, status = Open3.capture2(ENV.fetch("PROOFMARK", "proofmark"), "run", *paths, "--format", "json", "--", *backend, *libraries, chdir: directory)
    raise "proofmark run failed with exit code #{status.exitstatus}" unless [0, 1].include?(status.exitstatus)

    JSON.parse(out)["claims"].map { |claim| ClaimResult.new(**claim.transform_keys(&:to_sym)) }
  end

  # Defines a Minitest test for each claim: `class ShopClaims < Minitest::Test; Proofmark.tests(self, ["claims"], ["shop"]); end`
  def tests(test_case, paths, libraries, **options)
    results = run(paths, libraries, **options)
    raise "#{paths.join(", ")} has no claims" if results.empty?

    results.each do |result|
      test_case.define_method("test_#{result.file}:#{result.line} #{result.claim}") { assert(result.passed?, result.to_s) }
    end
  end
end
