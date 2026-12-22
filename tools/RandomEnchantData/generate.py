#!/usr/bin/env python3
"""Regenerate src/modules/BallouBot.Modules.Wowhead/Data/random-enchants.json.

Which random enchantments ("of Shadow Wrath", ...) each Classic item can roll, with each
roll's stats, so a [Name of Suffix] lookup can show the exact item or its stat range.

Sources (downloaded):
  - CMaNGOS classic-db (GPL-3.0): item_template.RandomProperty and item_enchantment_template
  - Classic client tables via wago.tools: ItemRandomProperties, SpellItemEnchantment

Usage: python3 -I tools/RandomEnchantData/generate.py
"""
import csv, gzip, io, json, re, sys, urllib.request
from pathlib import Path

CLASSIC_DB = "https://github.com/cmangos/classic-db/raw/master/Full_DB/ClassicDB_1_12_1_z2815.sql.gz"
CLIENT_BUILD = "1.15.8.64907"
WAGO = "https://wago.tools/db2/{}/csv?build=" + CLIENT_BUILD
OUT = Path(__file__).resolve().parents[2] / "src/modules/BallouBot.Modules.Wowhead/Data/random-enchants.json"
TABLES = {"item_template", "item_enchantment_template"}


def fetch(url):
    req = urllib.request.Request(url, headers={"User-Agent": "BallouBot random-enchant generator"})
    with urllib.request.urlopen(req, timeout=120) as r:
        return r.read()


def sql_tuples(s):
    i, n = 0, len(s)
    while i < n:
        if s[i] != "(":
            i += 1
            continue
        i += 1
        vals, buf, quoted = [], [], False
        while i < n:
            c = s[i]
            if quoted:
                if c == "\\":
                    buf.append(s[i + 1]); i += 2; continue
                if c == "'":
                    if i + 1 < n and s[i + 1] == "'":
                        buf.append("'"); i += 2; continue
                    quoted = False; i += 1; continue
                buf.append(c); i += 1; continue
            if c == "'":
                quoted = True
            elif c == ",":
                vals.append("".join(buf)); buf = []
            elif c == ")":
                vals.append("".join(buf)); i += 1; break
            else:
                buf.append(c)
            i += 1
        yield vals


def read_classic_db(raw):
    cols, rows, table = {}, {t: [] for t in TABLES}, None
    for line in io.TextIOWrapper(gzip.GzipFile(fileobj=io.BytesIO(raw)), encoding="utf-8", errors="replace"):
        m = re.match(r"CREATE TABLE `(\w+)`", line)
        if m:
            table = m.group(1) if m.group(1) in TABLES else None
            if table:
                cols[table] = []
            continue
        if table and line.startswith("  `"):
            cols[table].append(line.split("`")[1]); continue
        if table and line.startswith(")"):
            table = None; continue
        m = re.match(r"INSERT INTO `(\w+)`(?: \(([^)]*)\))? VALUES", line)
        if m and m.group(1) in TABLES:
            names = [c.strip(" `") for c in m.group(2).split(",")] if m.group(2) else cols[m.group(1)]
            rows[m.group(1)].extend(dict(zip(names, v)) for v in sql_tuples(line[m.end():]))
    return rows


def main():
    db = read_classic_db(fetch(CLASSIC_DB))
    props = {int(r["ID"]): r for r in csv.DictReader(io.StringIO(fetch(WAGO.format("ItemRandomProperties")).decode()))}
    enchants = {int(r["ID"]): r["Name_lang"] for r in csv.DictReader(io.StringIO(fetch(WAGO.format("SpellItemEnchantment")).decode()))}

    items = {int(r["entry"]): int(r["RandomProperty"]) for r in db["item_template"] if int(r.get("RandomProperty") or 0)}
    groups = {}
    for r in db["item_enchantment_template"]:
        groups.setdefault(int(r["entry"]), []).append([int(r["ench"]), float(r["chance"])])
    groups = {g: sorted(v) for g, v in groups.items() if g in set(items.values())}
    items = {i: g for i, g in items.items() if g in groups}

    rolls = {}
    for pid in sorted({pid for v in groups.values() for pid, _ in v}):
        p = props.get(pid)
        if not p:
            continue
        stats = [enchants[e] for e in (int(p[f"Enchantment_{k}"]) for k in range(5)) if e and e in enchants]
        rolls[pid] = [p["Name_lang"], stats]

    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text(json.dumps({
        "source": f"CMaNGOS classic-db (GPL-3.0) + Classic client {CLIENT_BUILD} tables; tools/RandomEnchantData/generate.py",
        "items": {str(k): v for k, v in sorted(items.items())},
        "groups": {str(k): v for k, v in sorted(groups.items())},
        "rolls": {str(k): v for k, v in rolls.items()},
    }, separators=(",", ":"), ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"{OUT}: {len(items)} items, {len(groups)} groups, {len(rolls)} rolls", file=sys.stderr)


if __name__ == "__main__":
    main()
