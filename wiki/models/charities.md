---
title: Model Charities
author: J.W. Morsink
about: clr:/Calculator/FfAdmin.Calculator/Charities
---

# Model Charities

The charities model represents all charitable organizations registered on the platform.
It stores essential information about each charity, including identification and banking details.

## Structure

```plantuml
@startyaml
Charity:
  id: Unique identifier for the charity (string)
  name: Name of the charity (string)
  bank:
    name: Name of the bank (string)
    account: Bank account number (string)
    bic: Bank identification code (string)
  fractions: Fractional ownerships for the charity (mapping from holder to fraction, optional)
@endyaml
```

A charity with a partition is a [theme](../theme).
The model always holds the current partition of each theme; it is updated by [`META_CHARITY_PARTITION`](../events/META_CHARITY_PARTITION).
An empty partition, or a partition that only refers to the charity itself, turns the theme back into a regular charity.
The current partitions are used when an option exits: see [Allocations](./allocations).

## Purpose

The charities model enables:

- Management and administration of charity records
- Linking donations and allocations to specific charities
- Supporting reporting and transparency for donors and platform administrators

## What feeds this model

```diagram/ks
@include "Module.ks" .
diagram = code | merge wiki | model_impact(<clr:/Calculator/FfAdmin.Calculator/Charities>)
```
