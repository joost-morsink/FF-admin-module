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

```plantuml
@startuml
entity Donor
entity Donation
entity Charity
entity Option
entity Allocation
entity Transfer

Donor o-- Donation : makes
Donation ..> Charity : beneficiary
Option *-- Donation : invests

Allocation - Donation : on behalf of n
Allocation ..> Charity : for
Option <.. Allocation : by
Transfer .> Charity : for
url for Donor [[./donor]]
url for Donation [[./donation]]
url for Charity [[./charity]]
url for Option [[./option]]
url for Allocation [[./allocation]]
url for Transfer [[./transfer]]
@enduml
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

```arch(plantuml)
$stakeholders = (motivation#donor, motivation#board, motivation#charities);
$drivers = motivation#better_place;
$goals = (motivation#trust, motivation#donations, motivation#income, motivation#roi);
$requirements = (motivation#insight, motivation#transparency, motivation#correctness, motivation#donating);

$stakeholders; $drivers; $goals; $requirements;

$stakeholders d $drivers;
$stakeholders d 2 $goals;
$drivers d $goals;
$goals d $requirements;

> motivation__donor -[hidden]d-- motivation__trust
```

Motivations are realized through:

```arch(plantuml)
$motivation = (motivation#insight, motivation#transparency, motivation#correctness, motivation#donating, motivation#income, motivation#roi);
$strategy = (strategy#dashboard, strategy#history, strategy#donating, strategy#payout, strategy#investment);

$motivation;
>rectangle Platform as "Give for good donation platform" {
    $strategy u $motivation;
>}
>url for Platform is [[./platform]]
```



```diagram/triplet
use "archimate-styles.ttl"
style edge
  routing straight
diagram Data
  layer down
    layer right
      RetrieveInfo "Donors can rertrieve information\nabout their previous donations"
        a archimate:Requirement
      Transparency "Transparent software\nand processes"
        a archimate:Requirement
      Correctness "Correct, auditable\nadministration of funds"
        a archimate:Requirement
      DonatingR "Donors can\nmake donations"
        a archimate:Requirement
      Income "Recurring income\nfor charities"
        a archimate:Requirement
      Roi "Return on\ninvestment"
        a archimate:Requirement      
    platform "Give for good donation platform"
      layer right 
        Dashboard "Donor dashboard"
          a archimate:Capability
        History "Complete history"
          a archimate:Capability
        Donating "Donating"
          a archimate:Capability
        Payout "Payout"
          a archimate:Capability
        Investment
          a archimate:Capability
    Dashboard ~u|> RetrieveInfo
    Dashboard ~u|> Transparency
    History ~u|> Transparency
    History ~u|> Correctness
    Donating ~u|> DonatingR
    Payout ~u|> Income
    Investment ~u|> Roi
```

```diagram/ks
@prefix mot: <about://giveforgood.world/motivation#> .
@prefix st: <about://giveforgood.world/strategy#> .
@include "arch.ks" .

style = load "archimate-styles.ttl"
  | assert {      
    <urn:teststyle> a diagram:Style ;                                        
      diagram:appliesTo diagram:Edge ;
      diagram:routing diagram:Straight. }  
layer1 = {(mot:insight 
      mot:transparency
      mot:correctness
      mot:donating 
      mot:income 
      mot:roi)}
      | createLayer(wiki, <#d>, 1)
layer2 = {(st:dashboard
        st:history
        st:donating
        st:payout
        st:investment)}
    | createGroup(wiki, <#d>, 2) 
    | infer { ?l diagram:width 5 } where { ?l a diagram:Group }
    | infer { ?g rdfs:label "Give for good platform" } where {?g a diagram:Group}

layers = layer1 | merge layer2 

diagram = {}|createDiagram(<#d>, layers, wiki, style)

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

```arch(plantuml)
$roles = (roles#donor, roles#web_admin, roles#donation_admin);
$processes = (donating_process, conversion_day, payout);
$sites = (website, admin_module);

$roles;

$roles d $processes;
$processes d $sites;
website u 2 roles#web_admin;
```

---

The rules that the documentation has to satisfy are on the page [Documentation rules](./validations).
