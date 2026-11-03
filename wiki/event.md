---
title: Events
author: J.W. Morsink
difficulty: medium
---

# Events

Events represent discrete changes in the state of the Give for Good administration. 
Each event records what happened and when, enabling a complete and auditable history of all actions and transactions.

All event types share two core properties:

- **type:** The category and specific kind of event
- **timestamp:** The exact moment the event is considered to have occurred

## Ordering

Events are stored in a sequential order, which may differ from strict chronological order. The [Admin Module](./admin_module) supports non-chronological event processing, though chronological ordering is recommended for optimal system behavior.

## Categories

Event types are typically prefixed to indicate their business process category:

| Prefix | Description                                                                             |
| ------ | --------------------------------------------------------------------------------------- |
| META   | Operations on meta data such as [options](./option) and [charities](./charity)          |
| DONA   | Events related to the [donation process](./donation)                                    |
| CONV   | Events for [conversion day](./conversion_day)                                           |

```val/ks
# Validates that there are indeed event types with the specified prefixes in the table above.

@include "events/Module.ks".

eventtypes = code | extract { 
    <clr:/Common/FfAdmin.Common/EventType> arch:hasField ?f. 
    ?f rdfs:label ?lbl 
} 
 
meta = eventtypes | filter_labels("^META_")
dona = eventtypes | filter_labels("^DONA_")
conv = eventtypes | filter_labels("^CONV_")

verify meta is not empty message "There are no META_* events declared."
verify dona is not empty message "There are no DONA_* events declared."
verify conv is not empty message "There are no CONV_* events declared."
```

## Types

```val/ks
@include "events/EventTypes.ks" .
_ = code | call check_event_type_descriptions(eventtypedocs)
```

```table/ks
@include "events/EventTypes.ks" .
table = code | event_type_table(eventtypedocs)
```

Events are the foundation for all state transitions in the platform, supporting auditability, transparency, and reliable model calculations.


