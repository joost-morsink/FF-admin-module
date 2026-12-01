---
title: Donation
author: J.W. Morsink
difficulty: medium
"#donate":
    layer: Business
    type: Process
    caption: Make donation
"#select":
    layer: Business
    type: Process
    caption: Select charity
    triggers:
    - to: "#details"
    composes:
    - to: "#donate"
"#details":
    layer: Business
    type: Process
    caption: Enter details
    triggers:
    - to: "#payment"
    composes:
    - to: "#donate"
"#payment":
    layer: Business
    type: Process
    caption: Payment
    triggers:
    - to: "#thanks"
    composes:
    - to: "#donate"
"#thanks":
    layer: Business
    type: Process
    caption: Thank you    
    composes:
    - to: "#donate"

"#charity_repo":
    layer: Application
    type: Service
    caption: Charities
    serves:
    - to: "#select"
"#donating_svc":
    layer: Application
    type: Service
    caption: Donating
    serves:
    - to: "#payment"
"#wordpress":
    layer: Application
    type: Component
    caption: WordPress
    realizes:
    - to: "#charity_repo"
"#givewp":
    layer: Application
    type: Component
    caption: GiveWP
    realizes:
    - to: "#donating_svc"
    - to: "#charity_repo"
    relates:
    - to: "#wordpress"
      caption: plugin
---

# Donation

A donation is a monetary contribution made by a [donor](./donor) to a selected [charity](./charity) or [theme](./theme) via a specific [investment option](./option).
Donations may be made in various currencies and are exchanged to the investment option's currency if necessary.

## Donation Process

The donation process consists of several stages:

- **Select charity:** The donor chooses a beneficiary charity.
- **Enter details:** The donor provides donation information and preferences.
- **Payment:** The donor completes the payment transaction.
- **Thank you:** The donor receives confirmation and appreciation for their contribution.

These stages are supported by services for charity selection and donation processing.

```diagram/ks
@prefix g: <about://giveforgood.world/> .
@prefix dn: <about://giveforgood.world/donation#> .
@include "arch.ks" .

top = {( g:donor <#web> )} | createLayer(wiki, <#d>, 1)

web = {( dn:donate )} | createBox(wiki, <#web>, "giveforgood.world")
steps = {( dn:select dn:details dn:payment dn:thanks )} | createLayer(wiki, <#web>, 2)
services = {( dn:charity_repo dn:donating_svc )} | createLayer(wiki, <#web>, 3)
components = {( dn:wordpress dn:givewp )} | createLayer(wiki, <#web>, 4)

diagram = top | merge web | merge steps | merge services | merge components
    | createDiagram(<#d>, wiki)
```

## Donation Lifecycle

After a donation is made, it transitions through several states:

- **Registered:** The donation is recorded in the GiveWP system.
- **Unentered:** The donation is imported into the admin module by the [automatic importer](./auto_import).
- **Cancelled:** The donation is marked as cancelled if a cancellation event occurs before entry.
- **Entered:** The donation is processed by an [Enter event](./events/CONV_ENTER) on [conversion day](./conversion_day), making the funds part of the [investment option](./option).

```plantuml
[*] --> Registered : Make donation
Registered --> Unentered : Imported by [[auto_import Auto import]]
Unentered --> Cancelled : [[events/DONA_CANCEL Cancel event]]
Unentered --> Entered : [[events/CONV_ENTER Enter event]] on [[conversion_day Conversion day]]
Cancelled --> [*]
Entered --> [*]
Registered : Data in GiveWP
Unentered : Data in admin module
Cancelled : Donation cancelled before entry
Entered : Monetary funds part of [[option investment option]]
```
