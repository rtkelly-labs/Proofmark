# guards: a claim-line refusal inside a Gherkin step lands on the step's own column
# expect: PM0626 at scenario-steps.feature:6:14
Feature: Steps
  Scenario: s
    Given a() == 1
    When f() ──▶ 1
    Then 1
