---
title: Admin Module
author: J.W. Morsink
difficulty: medium
archimate:
    layer: Business
    type: Function
    caption: Admin Module
    relates:
    - to: conversion_day
    - to: payout
    - to: investment_process
    realizes:
    - to: strategy#investment
    - to: strategy#payout
    - to: strategy#history
"#component":
    layer: Application
    type: Component
    caption: G4g Admin Module
    realizes:
    - to: admin_ui
    - to: event_store
    - to: calculator
    - to: model_cache
---
# Admin Module

The admin module consist of several components, hosted on Microsoft Azure:

```diagram/ks
@prefix g: <about://giveforgood.world/> .
@include "arch.ks" .

top = {( g:administrator <#admin> )} | createLayer(wiki, <#d>, 1)
users = {( g:donor g:website )} | createLayer(wiki, <#d>, 2)

admin = {( <#webapp> <#importer> )} | createBox(wiki, <#admin>, "Admin Module")
functions = {( <#functions> )} | createLayer(wiki, <#admin>, 2)
bus = {( g:asb )} | createLayer(wiki, <#admin>, 3)

webapp = {( g:admin_ui )} | createBox(wiki, <#webapp>, "Asp.Net Core webapp")
importer = {( g:auto_import )} | createBox(wiki, <#importer>, "Azure function app")
fn = {( g:calculator )} | createBox(wiki, <#functions>, "Azure function app")
fn2 = {( g:event_store g:model_cache )} | createLayer(wiki, <#functions>, 2)

diagram = top | merge users | merge admin | merge functions | merge bus
    | merge webapp | merge importer | merge fn | merge fn2
    | createDiagram(<#d>, wiki)
```

## Technical Implementation

The admin module is built around an [event-sourced architecture](https://martinfowler.com/eaaDev/EventSourcing.html), ensuring that all changes to financial and meta state are recorded as discrete events. This approach provides a complete audit trail and supports advanced features such as branching and scenario testing.

- **Event Sourcing:**
  - All state changes are captured as [events](./event), which are persisted in an [event store](./event_store).
  - The event store supports branching, enabling isolated test scenarios and snapshot management.

- **Model Aggregation:**
  - Domain [models](./calculator#models) aggregate events to compute the current state at any position in the event stream.
  - The [Calculator](./calculator) service processes the event stream to derive model values.

- **Model Caching:**
  - A model cache stores computed model states at specific event positions, reducing redundant calculations and improving performance.

- **User Interfaces:**
  - The 'Admin UI' web application allows administrators to perform all necessary actions for [conversion day](./conversion_day) and other operational tasks.
  - The website provides a user-friendly interface for making donations and viewing donation data.

- **Automated Import:**
  - The [auto importer](./auto_import) module ingests donation and charity data, converting them into events for processing by the admin module.

This architecture enables robust auditing, flexible scenario management, and efficient state computation for the Give for Good platform.


## Azure Function projects

The assemblies that make up the Azure function apps, derived from the code:

```table/ks
table = code
    | infer { <#t> table:rows ?a }
      where { ?a a arch:Assembly ; arch:referencesAssembly <clr:/Microsoft.Azure.Functions.Worker> }
    | assert {
        <#t> a table:Table ; rdfs:label "Azure Function projects" ;
             table:columns [ rdfs:label "Assembly" ; table:property rdfs:label ] .
      }
```
