---
title: Calculator
author: J.W. Morsink
difficulty: hard
archimate:
    layer: Application
    type: Service
    serves:
    - to: admin_ui
    - to: auto_import
    - to: website
    - to: payout#determine
---
# Calculator

The calculator module is responsible for all calculations for Give for Good.
It is modelled as state transitions due to events and may be dependent on other models so simplify calculations.

```diagram/ks
@prefix g: <about://giveforgood.world/> .
@include "arch.ks" .

top = {( g:website <#admin> )} | createLayer(wiki, <#d>, 1)

admin = {( g:admin_ui g:auto_import )} | createBox(wiki, <#admin>, "Admin Module") | assert { <#admin> diagram:link "admin_module" }
calculator = {( g:calculator )} | createLayer(wiki, <#admin>, 2)
storage = {( g:event_store g:model_cache )} | createLayer(wiki, <#admin>, 3)

diagram = top | merge admin | merge calculator | merge storage | createDiagram(<#d>, wiki)
```

## Calculator core

The model is a cross product of all submodels.

$$
    M_t = \prod_i m_{i,t}
$$

Each submodel $m_{i,t}$ represents a distinct aspect of the system at time $t$.
The overall model $M_t$ is the product of these submodels, capturing the complete state.

Submodels can be updated in response to events:

$$
    m_t \times E \rightarrow m_{t+1}
$$

Some submodels depend on the state of other submodels, allowing for more complex updates:

$$
    M_t \times E \rightarrow m_{t+1}
$$

For models with dependencies, both the previous state and newly calculated values may be used:

$$
    M_t \times m_{i,t+1} \times E \rightarrow m_{j,t+1}
$$

Circular dependencies between submodels at $t+1$ are not allowed.

```diagram/triplet
use "archimate-styles.ttl"
diagram Calculation
  layer down
    other "Other models"
      layer right
        OModelT "Other models @ t"
          a archimate:DataObject
        OModelT1 "Other models @ t+1"
          a archimate:DataObject
        note "No recursiveness on\nt+1 model dependencies" dashed
    layer right
      inputs
        layer down
          ModelT "Model @ t"
            a archimate:DataObject
          Event "Event" @"event"
            a archimate:BusinessEvent
      Calc "Model calculator"
        a archimate:ApplicationService
      ModelT1 "Model @ t+1"
        a archimate:DataObject

  ModelT -> Calc
  OModelT -> Calc
  OModelT1 -> Calc
  Event -> Calc
  Calc -> ModelT1
  OModelT1 .. note
```

Because the calculation of the model is **entirely** dependent on the previous model and the event at the specific position in the sequence, all calculations are pure, and cacheable.

### Models

The `Index` model tracks the position of the current event in the sequence.
Each index corresponds to an event that resulted in the present state.
At the initial position ($t=0$), the system assumes the occurrence of the [NONE](./events/NONE) event.

Models are categorized as either processed or calculated:

- **Processed models** use a processor to apply event data and, if needed, data from other models. They may also implement [partitioning](./model_partition) to optimize storage and computation.
- **Calculated models** do not process event data directly. Instead, they use a calculator to derive their value from other models, which may themselves be processed or calculated.

Currently, calculated models are not cached; instead, they are parameterized.
Parameterization allows calculated models to efficiently reference partitioned models and minimize redundant computations.
This approach improves performance and flexibility when working with large or complex model structures.

```diagram/ks
@include "models/Module.ks" .
diagram = code | merge wiki | model_dependencies(<#d>)
```

_A data flow graph for all the models._ 


## Caching

When a model is requested, the calculator minimizes computation by leveraging cached results.
It checks the [branch](./branch) for cached [`HistoryHash` models](./models/history_hash), which serve as unique identifiers for the entire event sequence.
This allows all derived model data to be efficiently indexed and retrieved using the history hash.

The calculator uses a caching strategy, delegating storage and retrieval of model states to the [Model cache](./model_cache).

### Evaluation

Models are evaluated lazily and pulled: a request for a model at a position asks the processor, which asks the models it depends on, at that position or the one before.
A context per position remembers what has been calculated there.
For a partitioned model, the value of a bucket at a position is the value at the position before it, unless the event has a key in the bucket (or is a *mega event*, which touches every bucket, such as `ConvEnter`).

Walking back one position at a time to find the last change of a bucket, and remembering the unchanged value at every position, costs time and memory quadratic in the length of the history.
Instead, the calculator keeps a *touch index* per partitioned model: for each bucket, the sorted positions of the events that may have changed it.
The index is built lazily from the requested position downwards, so a warm cache never scans the whole history.
A lookup jumps to the last change, or to the nearest position for which the [Model cache](./model_cache) has the bucket, and only the positions that really change the bucket are calculated.
This keeps a cold calculation linear in the number of events (about 0.2 s for 3 300 events, 1.3 s for 18 000).

- The index only knows keys (`IMetaModel.KeyHash`), not the mask over time. That is sufficient: a bucket of a finer mask only holds the keys that match its index. When the mask has grown since, the coarser bucket that is found is cleaned to the finer one.
- The mask of a partitioned model never shrinks (it follows the highest number of entries ever created, not the current number), so a bucket is never rebuilt from half of a coarser one.
- Sums over dictionaries are made in key order, so a model has the same value (down to the last decimal) in every process.

### Concurrent requests

Several requests for the same history and model that arrive at the same time (for example on an empty model cache) share one calculation (`SingleFlight`).
The key is the history hash plus what is asked, so a request can only share with a request that has exactly the same content, including a prefix or hypothetical events.
Only work in flight is shared: a failure is not remembered, and a caller that stops waiting does not cancel the others.
This works within one process.

## Theories

A theory enables the calculator to compute models based on a current state plus hypothetical events that have not yet been imported into the [Event store](./event_store).
The [`ValidationErrors` model](./models/validation_errors) is used to validate these events before import, ensuring consistency and correctness.
Theories also support calculations such as [`MinimalExits`](./models/minimal_exits) for investment options.

Results from theory-based calculations are not stored in the [Model cache](./model_cache): a theory stream only reads and writes the cache for the positions it has in common with the real history.

## Partitioning

Partitioning splits a model into multiple segments, improving efficiency in storage, network transfer, and memory usage during [calculation](./calculator).
It is especially effective for models with many indexed entries, allowing dynamic partitioning based on entry count and size.
Each partitioned model includes header data for global information and to determine the required number of partitions.
The goal of choosing a paritioning scheme is to minimize the number of partitions affected by any single event, maximizing performance and scalability.

