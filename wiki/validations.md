# Documentation rules

The rules that the documentation has to satisfy, written as Gherkin: a rule that holds leaves nothing on this page, a rule that does not is a problem of the wiki, at the line of its step. The steps are in `.giki/steps/ff.steps`; the code graph is `code`, the wiki's own graph is `wiki`.

## Events

Every event type of the code is documented.

```val/ks/gherkin
Scenario: There are event types
  Given the event types of the code
  Then there is at least one event type

Scenario: Every event type has a wiki page
  Given the event types of the code
  When I look at every event type
  Then each has a wiki page
```

## Models

A model of the code is documented, or declared obsolete.

```val/ks/gherkin
Scenario: There are models
  Given the models of the code
  Then there is at least one model

Scenario: Every model has a wiki page or is obsolete
  Given the models of the code
  When I look at every model
  Then each has a wiki page or is obsolete
```

## Requirements

```val/ks/gherkin
Scenario: There are requirements and capabilities
  Given the wiki
  Then there is at least one requirement
  And there is at least one capability

Scenario: Every requirement is realized by a capability
  Given the wiki
  When I look at every requirement
  Then each is realized by a capability
```

## Links

```val/ks/gherkin
@info
Scenario: Every page is linked from another page
  Given the wiki
  Then every page is linked from another page

@warn
Scenario: No link is broken
  Given the wiki
  Then no link is broken
```
