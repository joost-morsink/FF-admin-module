# Documentation rules

The rules that the documentation has to satisfy, written as Gherkin: a rule that holds leaves nothing on this page, a rule that does not is a problem of the wiki, at the line of its step. The steps are in `.giki/steps/ff.steps`; the code graph is `code`, the wiki's own graph is `wiki`.



## Events

Every event type of the code is documented.

```val/ks/gherkin
Scenario: There are event types
  Given the event types of the code
  Then there is at least one class

Scenario: Every event type has a wiki page
  Given the event types of the code
  When I look at every class
  Then each has a wiki page
```

## Models

A model of the code is documented, or declared obsolete.

```val/ks/gherkin
Scenario: There are models
  Given the models of the code
  Then there is at least one class

Scenario: Every model has a wiki page or is obsolete
  Given the models of the code
  When I look at every class
  And it is not obsolete
  Then each has a wiki page
```

## Requirements and capabilities

Capabilities realize requirements, and there are no 'useless' capabilities.

```val/ks/gherkin
Scenario: There are requirements and capabilities
  Given the wiki
  Then there is at least one requirement
  And there is at least one capability

Scenario: Every requirement is realized by a capability
  Given the wiki
  When I look at every requirement
  Then each is realized by a capability

Scenario: No useless capabilities
  Given the wiki
  When I look at every capability
  Then each realizes something
```

## Links

No broken links, and each page is linked to.
[Broken](./broken)

```val/ks/gherkin  
Scenario: The wiki is not empty
  Given the wiki
  When I look at every page
  Then something is found

@warn
Scenario: Every page is linked from another page
  Given the wiki
  When I look at every page
  Then it is linked from a page

Scenario: No link is broken
  Given the wiki
  When I look at the links of the pages
  Then each is a valid link
```
