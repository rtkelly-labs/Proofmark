# guards: a Gherkin syntax refusal in a .feature file lands on its own column
# expect: PM0613 at bad-tag.feature:4:3
Feature: Tags
  @smoke test
  Scenario: s
    When f()
    Then 1
