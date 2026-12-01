---
title: Platform
author: J.W. Morsink
difficulty: easy
"#investment":
    layer: Business
    type: Process
    caption: Investment
    relates:
    - to: admin_module
    influences:
    - to: payout
      caption: long-term
---
# Platform

The Give for Good platform consists of two core components:

- The [Admin module](./admin_module), which manages donations, investments, allocations, and payouts.
- The [Give for Good website](https://www.giveforgood.world/), which provides a user interface for donors and charities.

These components work together to deliver the platform's essential capabilities and business processes, including donation management, investment tracking, payout execution, and historical reporting.

```diagram/ks
@prefix g: <about://giveforgood.world/> .
@prefix st: <about://giveforgood.world/strategy#> .
@include "arch.ks" .

capabilities = {( st:donating st:dashboard st:investment st:payout st:history )} | createLayer(wiki, <#d>, 1)
functions = {( g:website g:admin_module )} | createLayer(wiki, <#d>, 2)
processes = {( g:donating_process g:investment_process g:payout )} | createLayer(wiki, <#d>, 3)

diagram = capabilities | merge functions | merge processes | createDiagram(<#d>, wiki)
```

The platform is designed to ensure transparency, efficiency, and trust in the administration and distribution of charitable donations.
It supports long-term investment strategies and reliable payout processes, enabling donors to maximize their impact and charities to receive stable funding.

