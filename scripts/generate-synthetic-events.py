#!/usr/bin/env python3
"""Generate a synthetic event history for the calculator tests (JSON lines, same format as the event store).

Usage: python3 -I scripts/generate-synthetic-events.py <output.jsonl> [--seed N] [--scale F]

The history shares the *structure* of the production history, but no values: every amount, timestamp, id,
reference and name is random (deterministic per seed). It contains no personal or production data and can be
committed. Properties it reproduces:

  * one option (EUR); one special charity "FF" plus ~190 numeric-coded charities created over the years
  * ~2 800 donations over ~6 years (yearly volume grows), ~1 500 donors with a heavy-tailed repeat distribution,
    skewed charity popularity, mostly round amounts, ~92 % EUR (some GBP/USD with an exchange rate),
    a quarter of the donations executing 1-6 months after they were made
  * a monthly CONV_ENTER + CONV_INVEST cycle, PRICE_INFO at year end, occasional CONV_INCREASE_CASH
  * an exit cycle (LIQUIDATE, EXIT, ENTER, INVEST) every 6-18 months, followed by a burst of CONV_TRANSFERs
  * charity partitions in a few sessions, before exits
  * what the production history does NOT contain, added on purpose: DONA_CANCEL (also of donations that
    already entered the option), DONA_UPDATE_CHARITY, and zero-amount donations

--scale multiplies the number of donations and charities (for performance tests at 10x / 30x).
"""
import argparse
import bisect
import heapq
import json
import random
from datetime import datetime, timedelta, timezone

# Deliberately coarse and rounded: a growing curve with one big year, and the usual round donation amounts.
YEAR_WEIGHTS = {2020: 10, 2021: 150, 2022: 250, 2023: 350, 2024: 400, 2025: 1000, 2026: 450}
ROUND_AMOUNTS = [(1, 5), (2, 2), (3, 2), (5, 7), (10, 15), (15, 3), (20, 10), (25, 5), (30, 2), (40, 1),
                 (50, 8), (75, 1), (100, 15), (150, 2), (200, 3), (250, 8), (300, 2), (350, 2), (500, 1)]


def iso(t):
    return t.astimezone(timezone.utc).strftime("%Y-%m-%dT%H:%M:%S+00:00")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("output")
    ap.add_argument("--seed", type=int, default=20261215)
    ap.add_argument("--scale", type=float, default=1.0)
    args = ap.parse_args()
    rnd = random.Random(args.seed)
    scale = args.scale

    start = datetime(2020, 3, 1, tzinfo=timezone.utc)
    end = datetime(2026, 8, 31, tzinfo=timezone.utc)
    items = []  # (timestamp, priority, seq, event dict)
    seq = [0]

    def add(ts, prio, event):
        seq[0] += 1
        event["timestamp"] = iso(ts)
        items.append((ts, prio, seq[0], event))

    def random_time(year, rnd_):
        lo = max(start, datetime(year, 1, 1, tzinfo=timezone.utc))
        hi = min(end, datetime(year, 12, 31, 23, 59, 59, tzinfo=timezone.utc))
        return lo + timedelta(seconds=rnd_.randrange(int((hi - lo).total_seconds())))

    def unique_ids(n, lo, hi):
        return sorted(rnd.sample(range(lo, hi), n))

    # ---- charities ---------------------------------------------------------------------------------------------
    n_donations = int(2800 * scale)
    n_charities = max(8, int(186 * scale ** 0.7))
    charity_codes = [str(c) for c in unique_ids(n_charities, 1000, 99999)]
    # creation times follow the donation volume per year, first one just after the option exists
    years = list(YEAR_WEIGHTS)
    year_w = [YEAR_WEIGHTS[y] ** 0.8 for y in years]
    created_at = sorted(random_time(rnd.choices(years, year_w)[0], rnd) for _ in range(n_charities))
    created_at[0] = start + timedelta(days=1)
    add(datetime(2017, 1, 1, tzinfo=timezone.utc), 0, {"type": "META_NEW_CHARITY", "code": "FF", "name": "Fund"})
    for code, ts in zip(charity_codes, created_at):
        add(ts, 0, {"type": "META_NEW_CHARITY", "code": code, "name": f"Charity {code}"})
    add(start, 1, {"type": "META_NEW_OPTION", "code": "1", "name": "Option 1", "currency": "EUR",
                   "reinvestment_fraction": 0.475, "futureFund_fraction": 0.05, "charity_fraction": 0.475,
                   "bad_year_fraction": 0.01})

    # ---- donations ---------------------------------------------------------------------------------------------
    don_times = sorted(random_time(rnd.choices(years, [YEAR_WEIGHTS[y] for y in years])[0], rnd)
                       for _ in range(n_donations))
    don_times = [max(t, created_at[0] + timedelta(hours=1)) for t in don_times]
    don_times.sort()
    n_donors_target = int(n_donations * 0.54)
    donor_ids = [str(x) for x in rnd.sample(range(10, 9999), min(n_donors_target + 50, 9000))]
    donation_ids = [str(x) for x in unique_ids(n_donations + 60, 7000, 99999)]
    # ids increase with time for ~97 % of the donations
    for i in range(len(donation_ids) - 1):
        if rnd.random() < 0.03:
            donation_ids[i], donation_ids[i + 1] = donation_ids[i + 1], donation_ids[i]
    amounts = [a for a, w in ROUND_AMOUNTS]
    amount_w = [w for a, w in ROUND_AMOUNTS]
    popularity = {c: rnd.paretovariate(1.1) for c in charity_codes}
    # themes: charities that are (later) partitioned over plain charities. They never receive transfers themselves,
    # their share is resolved to the holders; and a holder is never a theme.
    themes = set(rnd.sample(charity_codes[10:], max(4, n_charities // 20)))

    donors_used = []  # one entry per donation (preferential attachment)
    next_donor = 0
    donations = []  # dicts
    for i, ts in enumerate(don_times):
        existing = charity_codes[:bisect.bisect_right(created_at, ts)]
        if rnd.random() < 0.25:  # a charity that has just been created gets its first donations quickly
            fresh = [c for c in existing[-6:]]
            code = rnd.choice(fresh)
        else:
            code = rnd.choices(existing, [popularity[c] for c in existing])[0]
        if donors_used and rnd.random() > 0.54:
            donor = rnd.choice(donors_used)
        else:
            donor = donor_ids[next_donor % len(donor_ids)]
            next_donor += 1
        donors_used.append(donor)
        if rnd.random() < 0.025:
            amount = round(rnd.uniform(1, 400), 2)
        else:
            amount = float(rnd.choices(amounts, amount_w)[0])
        if rnd.random() < 0.003:
            amount = 0.0  # zero amounts do not occur in production, they must not break the models
        currency = rnd.choices(["EUR", "GBP", "USD"], [92, 6, 2])[0]
        rate = 1.0 if currency == "EUR" else (round(rnd.uniform(1.10, 1.20), 4) if currency == "GBP" else round(rnd.uniform(0.9, 1.0), 4))
        r = rnd.random()
        delay = 0 if r < 0.55 else (rnd.randint(25, 90) if r < 0.80 else rnd.randint(180, 184))
        tx = rnd.choices(["", f"tr_{rnd.getrandbits(40):010x}", str(rnd.randint(10000, 99999))], [8, 24, 68])[0]
        ex = rnd.choices(["", "", f"{ts:%Y%m%d}.{rnd.randint(1000, 9999)}.{rnd.randint(10, 99)}"], [71, 11, 18])[0]
        donations.append({"type": "DONA_NEW", "donation": donation_ids[i], "donor": donor, "charity": code,
                          "option": "1", "currency": currency, "amount": amount,
                          "exchanged_amount": round(amount * rate, 2), "transaction_reference": tx,
                          "exchange_reference": ex, "execute_timestamp": iso(ts + timedelta(days=delay)), "_ts": ts})
    for d in donations:
        ts = d.pop("_ts")
        add(ts, 3, d)

    # cancellations (also of donations that have entered the option already), charity updates.
    # Cancellations also come after exits: the exits are undone for the donation (amounts to transfer and balance).
    cancel_time = {}
    for d in donations:
        ts = datetime.fromisoformat(d["timestamp"])
        if rnd.random() < 0.012:
            when = min(end, ts + timedelta(days=rnd.randint(1, 400), seconds=rnd.randint(0, 86399)))
            cancel_time[d["donation"]] = when
            add(when, 4, {"type": "DONA_CANCEL", "donation": d["donation"]})
        elif rnd.random() < 0.01:
            when = min(end, ts + timedelta(days=rnd.randint(1, 120), seconds=rnd.randint(0, 86399)))
            known = charity_codes[:bisect.bisect_right(created_at, when)]
            add(when, 4, {"type": "DONA_UPDATE_CHARITY", "donation": d["donation"], "charity": rnd.choice(known)})
    # an update/cancel that ends up before its donation (clamped timestamps) would be invalid: fix by ordering below

    # ---- charity partitions (sessions before exits) --------------------------------------------------------------
    # ---- conversion cycle ----------------------------------------------------------------------------------------
    month_donations = {}
    for d in donations:
        key = d["timestamp"][:7]
        month_donations[key] = month_donations.get(key, 0.0) + d["exchanged_amount"]

    exits, t = [], datetime(2021, 3, 1, tzinfo=timezone.utc)
    while t < end:
        exits.append(t)
        t = t + timedelta(days=rnd.randint(180, 540))
    exit_days = {e.date(): e for e in exits}

    value, cash = 0.0, 0.0
    est_owed_total, paid = {}, {}
    last_enter = None  # only donations executed before the last enter are part of the option (and get allocated)
    first = True
    cur = datetime(2020, 6, 15, 9, 0, tzinfo=timezone.utc)
    while cur < end:
        key = f"{cur:%Y-%m}"
        month_sum = month_donations.get(key, 0.0)
        is_exit = any(abs((cur - e).days) < 20 and e.month == cur.month for e in exits) and not first
        if cur.month == 12 and cur.day >= 28:
            pass
        ret = rnd.gauss(0.004, 0.025)
        grown = round(value * (1 + ret), 2)
        if is_exit:
            if rnd.random() < 0.5:
                inc = round(rnd.uniform(10, 300), 2)
                cash += inc
                add(cur, 6, {"type": "CONV_INCREASE_CASH", "option": "1", "amount": inc})
            add(cur, 7, {"type": "CONV_LIQUIDATE", "option": "1", "invested_amount": grown, "cash_amount": round(cash, 2),
                         "transaction_reference": rnd.choice(["", f"liq{rnd.randint(1, 99)}"])})
            exit_amount = round(max(10.0, grown * rnd.uniform(0.004, 0.04)), 2)
            add(cur, 8, {"type": "CONV_EXIT", "option": "1", "amount": exit_amount})
            # transfers to a subset of charities, in the days after the exit
            # What each charity is owed is estimated from the donations made so far (the engine uses the option shares);
            # transfers pay at most half of that estimate, to plain charities only, so nobody is overpaid.
            donated = {}
            for d in donations:
                if last_enter is not None and datetime.fromisoformat(d["execute_timestamp"]) < last_enter \
                        and not (d["donation"] in cancel_time and cancel_time[d["donation"]] < cur):
                    donated[d["charity"]] = donated.get(d["charity"], 0.0) + d["exchanged_amount"]
            total_donated = sum(donated.values())
            plain = [c for c in donated if c not in themes and donated[c] > 0]
            if total_donated > 0 and plain:
                charity_portion = exit_amount * 0.9
                chosen = rnd.sample(plain, min(len(plain), rnd.randint(8, 45)))
                for code in chosen:
                    owed = charity_portion * donated[code] / total_donated
                    est_owed_total[code] = est_owed_total.get(code, 0.0) + owed
                    # cumulative payments stay well below the cumulative estimate: the estimate ignores that the
                    # engine allocates by the worth of the shares, not by the nominal donation
                    room = 0.25 * est_owed_total[code] - paid.get(code, 0.0)
                    amount = round(min(owed * rnd.uniform(0.05, 0.25), room), 2)
                    if amount <= 0:
                        continue
                    paid[code] = paid.get(code, 0.0) + amount
                    add(cur + timedelta(days=rnd.randint(1, 12), seconds=rnd.randint(0, 80000)), 9,
                        {"type": "CONV_TRANSFER", "charity": code, "currency": "EUR",
                         "amount": amount, "exchanged_currency": "",
                         "transaction_reference": rnd.choice(["", f"bank{rnd.randint(1000, 9999)}"]),
                         "exchange_reference": ""})
            value = grown
        last_enter = cur + timedelta(minutes=1)
        add(cur + timedelta(minutes=1), 10, {"type": "CONV_ENTER", "option": "1", "invested_amount": 0.0 if first else (grown if not is_exit else value)})
        purchase = round(max(0.0, month_sum * rnd.uniform(0.3, 0.6)), 2) if not first else round(rnd.uniform(500, 900), 2)
        value = round((grown if not is_exit else value) + purchase * 0.99, 2)
        cash = round(cash + month_sum * rnd.uniform(0.0, 0.3) - purchase * rnd.uniform(0.0, 0.5), 2)
        add(cur + timedelta(minutes=2), 11, {"type": "CONV_INVEST", "option": "1", "invested_amount": value, "cash_amount": cash,
                                              "transaction_reference": rnd.choice(["", "", f"inv{rnd.randint(1, 99)}"])})
        first = False
        if cur.month == 12 or rnd.random() < 0.05:
            add(datetime(cur.year, 12, 31, tzinfo=timezone.utc), 5,
                {"type": "PRICE_INFO", "option": "1", "invested_amount": round(value * (1 + rnd.gauss(0.03, 0.04)), 2)})
        if rnd.random() < 0.08:
            add(cur + timedelta(days=rnd.randint(1, 20)), 6,
                {"type": "CONV_INCREASE_CASH", "option": "1", "amount": round(rnd.uniform(5, 250), 2)})
        # next month: around the 28th-30th
        nxt = (cur.replace(day=1) + timedelta(days=32)).replace(day=1)
        cur = nxt + timedelta(days=rnd.randint(26, 29), hours=rnd.randint(8, 18), minutes=rnd.randint(0, 59))

    # partition sessions, a day or so before three of the exits
    sessions = rnd.sample(exits[1:-1], min(3, max(1, len(exits) - 2)))
    for ex_ts in sessions:
        when = ex_ts - timedelta(days=rnd.randint(2, 10))
        known = [c for c, ct in zip(charity_codes, created_at) if ct < when]
        known_themes = [c for c in known if c in themes]
        known_plain = [c for c in known if c not in themes]
        if len(known_plain) < 12 or not known_themes:
            continue
        for charity in rnd.sample(known_themes, min(len(known_themes), rnd.randint(2, 6))):
            holders = rnd.sample(known_plain, rnd.randint(1, 8))
            add(when + timedelta(seconds=rnd.randint(0, 3000)), 2,
                {"type": "META_CHARITY_PARTITION", "charity": charity,
                 "partitions": [{"holder": h, "fraction": 1} for h in holders]})

    # ---- order, repair clamped events, write ---------------------------------------------------------------------
    items.sort(key=lambda x: (x[0], x[1], x[2]))
    created_donations = {}
    cancelled = set()
    out = []
    for ts, prio, _, e in items:
        if e["type"] == "DONA_NEW":
            created_donations[e["donation"]] = ts
        elif e["type"] in ("DONA_CANCEL", "DONA_UPDATE_CHARITY"):
            if e["donation"] not in created_donations or e["donation"] in cancelled:
                continue  # would reference an unknown or cancelled donation
            if e["type"] == "DONA_CANCEL":
                cancelled.add(e["donation"])
        out.append(e)
    # make sure the option precedes everything that needs it (donations never precede it by construction)
    with open(args.output, "w", encoding="utf-8", newline="\n") as f:
        for e in out:
            f.write(json.dumps(e, separators=(",", ":")) + "\n")
    types = {}
    for e in out:
        types[e["type"]] = types.get(e["type"], 0) + 1
    print(len(out), "events", dict(sorted(types.items())))


if __name__ == "__main__":
    main()
