---
title: DONA_CANCEL
author: J.W. Morsink
about: clr:/Common/FfAdmin.Common/CancelDonation
---

# DONA_CANCEL

```val/ks
@include "Module.ks" .
_ = code | call check_event(eventtype:DONA_CANCEL, common:CancelDonation)
```

The `DONA_CANCEL` event represents the revocation of a direct debit donation.
It is only valid if the cancellation timestamp is before the execution timestamp of the original [donation](../donation).
The only thing that is validated is that the donation is known. A cancellation is always processed completely, also when the donation has already entered an option.

## Fields

```table/ks
@include "Module.ks" .
@prefix cls: <clr:/Common/FfAdmin.Common/CancelDonation/> .
docs = {
    cls:Type ff:description "Identifies the event." ;
        ff:value "`DONA_CANCEL`" .
    cls:Donation ff:description "Identifies the donation to be cancelled." .
}
table = code | documented_event_table(common:CancelDonation, docs)
```

## Purpose

This event ensures that donations can be revoked before they are executed, maintaining accurate records and compliance with direct debit regulations.

## Processing

- A donation that has not entered an option yet is removed from the unentered donations.
- A donation that has already entered an option is unwound:
  - The donated amount (after exchange) is taken from the cash part of the option, except for the part that was already exited. The divisor of the donation shares is reduced with the donation's share, and the share is removed from the [charity fraction sets](../models/charity_fraction_sets).
    Growth or loss of the donation since it entered stays with the other donations in the option.
  - Everything that exits have allocated out of the donation is claimed back from the charities that received it and from Give for Good, as negative amounts in [AmountsToTransfer](../models/amounts_to_transfer) and the [statistics](../models/donation_statistics).
    The beneficiaries are taken from the allocations that were made at each exit, with the partitions and option fractions of that time.
    The balance of a charity can become negative, which is netted against future allocations.
- In the [aggregated donations](../models/aggregated_donations_and_transfers) the cancellation is booked in the year of the donation.

## Impact

```diagram/ks
@include "Module.ks" .
diagram = code | merge wiki | event_impact(common:CancelDonation)
```
