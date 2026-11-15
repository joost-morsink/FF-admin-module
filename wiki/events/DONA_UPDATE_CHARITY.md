--- 
title: DONA_UPDATE_CHARITY
author: J.W. Morsink
about: clr:/Common/FfAdmin.Common/UpdateCharityForDonation
---

# DONA_UPDATE_CHARITY

```val/ks
@include "Module.ks" .
_ = code | call check_event(eventtype:DONA_UPDATE_CHARITY, common:UpdateCharityForDonation)
```

The `DONA_UPDATE_CHARITY` event records a [donor's](../donor) decision to change the beneficiary [charity](../charity) for a specific [donation](../donation).
This event updates the charity that will receive the profits from the donation.

## Fields

```table/ks
@include "Module.ks" .
@prefix cls: <clr:/Common/FfAdmin.Common/UpdateCharityForDonation/> .
docs = {
    cls:Type ff:description "Identifies the event." ;
        ff:value "`DONA_UPDATE_CHARITY`" .
    cls:Donation ff:description "Identifies the donation to be changed." .
    cls:Charity ff:description "The identifier for the new beneficiary charity." .
}
table = code | documented_event_table(common:UpdateCharityForDonation, docs)
```

## Purpose

This event allows donors to redirect the profits of their donation to a different charity, ensuring flexibility and donor control.
Although this process is supported by the backend, the frontend currently lacks the functionality to generate this event.

## Impact

```diagram/ks
@include "Module.ks" .
diagram = code | merge wiki | event_impact(common:UpdateCharityForDonation)
```
