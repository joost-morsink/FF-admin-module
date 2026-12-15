#!/usr/bin/env python3
"""Pseudonymise an event export (JSON lines) so that it can be committed as test data.

Usage: python3 -I scripts/pseudonymise-events.py <input.jsonl> <output.jsonl>

What is preserved (the calculator depends on it):
  * equality: the same input value always maps to the same output value
  * emptiness: empty strings stay empty, missing fields stay missing
  * ids stay numeric (buckets are derived from the digits of donation and donor ids)
  * the charity code "FF" (hardcoded in the calculator) stays "FF"
  * order, timestamps, amounts, currencies, option codes
What is replaced: donor ids, donation ids, charity codes and names, option names,
transaction and exchange references. The mappings are assigned in first-seen order,
so the output does not depend on the original values.
"""
import json
import sys

KEEP_CHARITY = {"FF"}


class Mapper:
    def __init__(self, start, fmt="{}"):
        self.map = {}
        self.next = start
        self.fmt = fmt

    def __call__(self, value):
        if value is None or value == "":
            return value
        if value not in self.map:
            self.map[value] = self.fmt.format(self.next)
            self.next += 1
        return self.map[value]


def main(src, dst):
    donor = Mapper(100000)
    donation = Mapper(100000)
    charity = Mapper(1000)
    reference = Mapper(1, "ref-{}")
    out = []
    with open(src, encoding="utf-8") as f:
        events = [json.loads(line) for line in f if line.strip()]

    def charity_code(code):
        return code if code in KEEP_CHARITY else charity(code)

    for e in events:
        t = e["type"]
        if t == "META_NEW_CHARITY":
            e["code"] = charity_code(e["code"])
            e["name"] = "Charity " + e["code"] if e["code"] not in KEEP_CHARITY else e["name"]
        elif t == "META_NEW_OPTION":
            e["name"] = "Option " + e["code"]
        elif t == "DONA_NEW":
            e["donor"] = donor(e["donor"])
            e["donation"] = donation(e["donation"])
            e["charity"] = charity_code(e["charity"])
        elif t in ("DONA_UPDATE_CHARITY", "DONA_CANCEL"):
            e["donation"] = donation(e["donation"])
            if "charity" in e:
                e["charity"] = charity_code(e["charity"])
        elif t == "CONV_TRANSFER":
            e["charity"] = charity_code(e["charity"])
        elif t == "META_CHARITY_PARTITION":
            e["charity"] = charity_code(e["charity"])
            for p in e["partitions"]:
                p["holder"] = charity_code(p["holder"])
        for field in ("transaction_reference", "exchange_reference"):
            if field in e:
                e[field] = reference(e[field])
        out.append(e)

    with open(dst, "w", encoding="utf-8", newline="\n") as f:
        for e in out:
            f.write(json.dumps(e, ensure_ascii=False, separators=(",", ":")) + "\n")
    print(f"{len(out)} events written")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    main(sys.argv[1], sys.argv[2])
