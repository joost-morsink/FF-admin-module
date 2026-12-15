# Known divergences recorded in the golden master

The golden master (`master.*.txt`) records what the **current** engine produces, including defects. A defect is listed
here so that fixing it shows up as a deliberate, explained change of the golden master (regenerate with
`UPDATE_GOLDEN=1 dotnet test --filter GoldenMasterTests`, then update this file). Entries whose result is an exception
are stored as the hash of `{"exception":"<type>"}`.

The tests run on `events.synthetic.jsonl`, made by `scripts/generate-synthetic-events.py` (random but deterministic,
no production data, committed). Set `FF_EVENTS_FILE` to run on another history; the masters are then kept in
`local.master.*.txt`, which are git-ignored.

| # | Where it shows | What happens | Status |
|---|---|---|---|
| K1 | `DonorDashboardStats2/<donor>@…` for a donor with a cancelled donation | `DonorDashboardStats2` looked up every donation id of the donor in `Donations2`; a cancelled one is gone, so the dashboard threw `KeyNotFoundException`. | **Fixed** (plan 2f3): cancelled donations are skipped. Guarded by `BusinessLogicTests.DonorDashboard_SkipsCancelledDonations_InsteadOfFailing`. |
| K2 | `OptionWorths2/<donation>@…`, `DonationRecords2`, … | After the bucket mask grew, a bucket kept the keys of its sibling. A later cancel removed a share only from the sibling, leaving a stale copy that `ConvEnter` (which touches every bucket) then tried to resolve, throwing `KeyNotFoundException` in `CurrentDonationFor`. | **Fixed** (`EventStream.ContextImpl.Calculate`: when the bucket under the previous header differs from the current one, `CleanDetail` is applied). Guarded by `BucketTests`. |
| K3 | `DonationRecords2/<donation>@…` | Followed K2. | **Fixed** with K2. |
| K5 | `CharityBalance`, `ValidationErrors` after a cancel that follows an exit | `AmountsToTransfer` claws back what the exits allocated for a cancelled donation but `CharityBalance` did not, so "Charity balance must be valid" failed for every later event. | **Fixed**: `CharityBalance` takes the exited allocations of the donation out as well. Guarded by `BusinessLogicTests.CancelAfterExitAlsoTakesTheClawedBackMoneyOutOfTheCharityBalance` and `SyntheticHistoryTests`. |
| K6 | `Donations2`, `OptionWorths2` | The bucket mask followed the number of donations that exist, so cancels at a boundary made it shrink and the coarser bucket was built from one of its two halves. | **Fixed** (plan 2f): both headers carry a monotone `Created` count and the mask follows `max(Created, existing)`. Guarded by `BucketTests.MaskNeverShrinks_…`. Key loss itself was not reproduced in a cold stream; the invariant is what is asserted. |
| K4 | all entries | Decimals were rounded to 12 places before hashing, because sums over hash-ordered dictionaries differed in the last decimals between processes. | **Fixed** (plan 1i): `FractionSet` and `CharityFractionSets` accumulate in ordinal key order and the rounding is gone. Masters are identical across processes at full precision. Stored `AmountsToTransfer`, `Allocations` and `CharityFractionSets` values may differ in the last decimals from the old blobs: `RemoveModel` for them. |

## What the golden master is, and is not

* `master.base.txt`: the synthetic history (about 3 300 events: one option, 187 charities, 2 800 donations of which
  1.2 % are cancelled and 0.8 % updated, monthly enter/invest, exits with transfers, partition sessions), 19 models at
  about 50 positions, details of `Donations2`/`OptionWorths2`/`Donors2` for 12 keys, and the three calculators at the head.
* `master.mutated{1,2}-nocancel.txt`: plus seeded extra charity updates and zero-amount donations.
* `master.mutated{1,2}.txt`: plus seeded extra cancellations.
* Detail entries are recorded per key (`Values[key]`/`Shares[key]`, or `absent`), never as a whole bucket.
* `DonationExistence` lists are sorted before hashing (their order follows the buckets).
* Verified identical when generated in two separate processes (different string-hash seeds).
* The synthetic history is validated by the engine's own `ValidationErrors` and has no negative amounts owed (`SyntheticHistoryTests`); transfers are tied to an estimate of what each charity is owed.
* Not covered: more than one option;  key loss through the cache path after a shrunken mask (the mask can no longer shrink).
