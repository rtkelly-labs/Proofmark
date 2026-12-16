# guards: an outline's placeholder and Examples cells are read as expressions at their own line and column
# expect: PM0603 at outline.feature:6:17
# expect: PM0103 at outline.feature:11:12
Feature: Answers
  Scenario Outline: answers
    When Answer(<step>)
    Then <result>

    Examples:
      | answer | result |
      | 1 +    | 2      |
