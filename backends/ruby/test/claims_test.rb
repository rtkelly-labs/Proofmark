# frozen_string_literal: true

require "minitest/autorun"
require "tempfile"
require "proofmark"

# The shared example as a Ruby project tests it.
class ShopClaims < Minitest::Test
  Proofmark.tests(self, ["../example/shop.claims"], ["example/shop.rb"])
end

# What claims that don't pass do to their tests.
class RunnerTest < Minitest::Test
  def test_a_claim_that_does_not_hold_fails_its_test
    made = made_of(%(Shop.price\n    "tea" -- price() --> 250\n    "tea" -- price() --> 300\n    "tea" -- cost() --> 250\n))

    holds, fails, refused = made.instance_methods(false).sort.map { |name| made.new(name).run }
    assert holds.passed?
    assert_match(/:3: PM0501 .*it gave 250/, fails.failure.message)
    assert_match(/:4: PM1004 .*has no member 'cost'/, refused.failure.message)
  end

  def test_a_file_with_no_claims_is_an_error
    assert_match(/has no claims/, assert_raises(RuntimeError) { made_of("# Nothing yet.\n") }.message)
  end

  def test_a_run_that_can_not_start_is_an_error
    assert_raises(RuntimeError) { Proofmark.run(["missing.claims"], ["example/shop.rb"]) }
  end

  private

  def made_of(text)
    Tempfile.create(["made", ".claims"]) do |file|
      file.write(text)
      file.flush
      made = Class.new(Minitest::Test)
      # Run by the test above alone, not again by Minitest.
      Minitest::Runnable.runnables.delete(made)
      Proofmark.tests(made, [file.path], ["example/shop.rb"])
      made
    end
  end
end
