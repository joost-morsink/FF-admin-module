---
title: Donation Records
author: J.W. Morsink
about: clr:/Calculator/FfAdmin.Calculator/DonationRecords2
---

# Donation Records

The donation records model provides a detailed history of each donation, including its value over time and any allocations made to charities.
It is built using the `DonationRecords2` calculator, which reconstructs the donation's lifecycle and financial impact based on platform events and option worth history.

## Structure

```plantuml
@startyaml
DonationRecord:
  event_type: Type of event affecting the donation (enum `EventType`)
  timestamp: Time of the event (DateTimeOffset)
  entered: Whether the donation was entered into the option (bool)
  worth: Value of the donation at the time of the event (decimal)
  allocation:
    charity: Charity the donation was made to (string, optional)
    amount: Amount allocated to charities (decimal, optional)
    ffAmount: Amount allocated to Give for Good (decimal, optional)
    beneficiaries: The amount per ultimate beneficiary, when the charity is a theme (mapping, optional)
@endyaml
```

## Purpose

- Tracks the complete financial history of each donation, including changes in worth and allocations to charities.
- Supports auditability and transparency for donors, charities, and administrators.
- Enables reporting on donation impact, allocation timing, and payout calculations.

## Calculation Logic

The model is calculated by replaying relevant events:
- The initial donation is recorded with its timestamp and amount.
- For each event in the option's worth history (such as exits or liquidations), the donation's value and any allocations are updated.
- Allocations are calculated proportionally based on the donation's share and the option's divisor at the time of the event.
- For an exit, the option fractions and the partitions of the themes are taken from the [allocation](./allocations) that was made at that exit, so the records always show what was allocated at the time. The charity of the donation at the time of the exit is taken from the charity history in the [OptionWorths2](./option_worths) donation details, so a later [`DONA_UPDATE_CHARITY`](../events/DONA_UPDATE_CHARITY) does not change earlier allocations. The result matches [AmountsToTransfer](./amounts_to_transfer).

## What feeds this model

```diagram/ks
@include "Module.ks" .
diagram = code | merge wiki | model_impact(<clr:/Calculator/FfAdmin.Calculator/DonationRecords2>)
```
