---
title: Give for Good
author: J.W. Morsink
difficulty: easy
---

# Give for Good

Give for Good is a non-profit organization that empowers [donors](./donor) to provide their chosen [charities](./charity) with a recurring source of income.
Donations are invested in the stock market, and the profits generated are allocated to the selected charities.

At least once a year, a [conversion day](./conversion_day) is held to determine how much profit should be transferred to each charity, based on the performance of investments and donor selections.

## Platform Components

Two main components support the business processes:

- The [Admin module](./admin_module): Manages donations, investments, allocations, and transfers.
- The [Give for Good website](https://giveforgood.world): Provides a user interface for donors to make donations and track their impact.

```diagram/triplet
diagram Domain
  Donor "Donor" @"donor"  at 1,1
  Option "Investment option" @"option"  at 2,1
  Donation "Donation" @"donation"  at 1,2
  Allocation "Allocation" @"allocation"  at 3,2
  Charity "Charity" @"charity"  at 2,3
  Transfer "Transfer" @"transfer"  at 3,3

  Donor <>-- Donation "makes"
  Option *-- Donation "invests in"
  Donation ~~> Charity "beneficiary of"
  Allocation --- Donation "on behalf of n"
  Allocation ~> Charity "for"
  Allocation ~> Option "by"
  Transfer ~> Charity "for"
style edge
  routing curved
```

A [donor](./donor) makes a [donation](./donation), which is invested in an [investment option](./option) and designates a [charity](./charity) as the beneficiary.
Profits are allocated by [allocation](./allocation) and transferred to the charity via [transfer](./transfer).

## Business Processes

Key business processes include:

- [Making a donation](./donation#donation-process)
- [Conversion day](./conversion_day)
  - [Cash in process](./conversion_day#cash-in-process)
  - [Cash out process](./conversion_day#cash-out-process)
- [Payout to charities](./payout)
- Other processes outside the admin module (to be identified)

## Motivation for the Platform

Donated funds are invested in green and sustainable stock funds.
Profits are distributed annually to charities, with a portion supporting the platform and the remainder reinvested.

```diagram/ks
@prefix mot: <about://giveforgood.world/motivation#> .
@include "arch.ks" .

stakeholders = {( mot:donor mot:board mot:charities )} | createLayer(wiki, <#d>, 1)
drivers = {( mot:better_place )} | createLayer(wiki, <#d>, 2)
goals = {( mot:trust mot:donations mot:income mot:roi )} | createLayer(wiki, <#d>, 3)
requirements = {( mot:insight mot:transparency mot:correctness mot:donating )} | createLayer(wiki, <#d>, 4)

diagram = stakeholders | merge drivers | merge goals | merge requirements | createDiagram(<#d>, wiki)
```

Motivations are realized through:

```diagram/ks
@prefix mot: <about://giveforgood.world/motivation#> .
@prefix st: <about://giveforgood.world/strategy#> .
@include "arch.ks" .

goals = {( mot:insight mot:transparency mot:correctness mot:donating mot:income mot:roi )}
    | createLayer(wiki, <#d>, 1)
platform = {( st:dashboard st:history st:donating st:payout st:investment )}
    | createGroup(wiki, <#d>, <#platform>, 2, "Give for Good donation platform")
    | assert { <#platform> diagram:link "platform" }

diagram = goals | merge platform | createDiagram(<#d>, wiki)
```


## Stakeholders

- Give for Good board
- [Charities](./charity)
- [Donors](./donor)

## Drivers and Goals

The main driver is to make the world a better place by providing charities with stable, recurring income.
Key outcomes and goals include:

- Building trust with donors
- Increasing donations
- Generating investment returns

## Requirements

To ensure trust, the platform maintains an open and accurate administration of all donations.

### Making Donations

Donations are made via the [Give for Good website](https://www.giveforgood.world) and associated plugins.
Donations are periodically synchronized to the admin module using the [automatic importer](./auto_import).

### Correctness

A strict requirement for accurate administration is enforced.
Any discrepancies can undermine trust.
A separate accounting administration is maintained alongside the admin module to ensure consistency.

### Transparency

Transparency in processes, software, and data is essential for trust.
Data transparency is balanced with privacy requirements under GDPR.

### Insight

Donation history is made visible in a [donor dashboard](./donor_dashboard).

* The following data are made visible:
  * The original donated amount, possibly converted to the [option's](./option) currency.
  * The assigned charity.
  * The donation's worth.
  * The amount allocated to charity for a donation.
* These data should be visible for multiple points in time.
* These data should alse be made visible in aggregations per donor.

## User Roles

```diagram/ks
@prefix g: <about://giveforgood.world/> .
@prefix roles: <about://giveforgood.world/roles#> .
@include "arch.ks" .

roles = {( roles:donor roles:web_admin roles:donation_admin )} | createLayer(wiki, <#d>, 1)
processes = {( g:donating_process g:conversion_day g:payout )} | createLayer(wiki, <#d>, 2)
sites = {( g:website g:admin_module )} | createLayer(wiki, <#d>, 3)

diagram = roles | merge processes | merge sites | createDiagram(<#d>, wiki)
```

---

The rules that the documentation has to satisfy are on the page [Documentation rules](./validations).
