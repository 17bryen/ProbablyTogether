"""Carries your own approval of Probably Together into the settings folders of the rig's game copies.

The game keeps approvals in SaveFile.es3 (key modTrustStore), sealed per settings folder with its own
algorithm (ModTrust.ComputeMac). This reads the approval you gave, checks its seal, and writes it into
each rig settings folder sealed for that folder. Only this mod, only rig folders: the installed game's
settings are read, never written.

Test copies get the approval in developer mode (they load every build, so every test runs). The scanner
copy (--scanner) gets it with developer mode off and marked for a rescan: the game's mod scanner checks
the build on its next load and refuses it as it would in a player's game.

  python -I approval.py [--slots N] [--company NAME]... [--scanner] [--dry-run]
"""
import argparse, datetime, hashlib, hmac, json, os, subprocess, sys

MOD_ID = "bellun_probably_together"
PRODUCT = "Probably Stolen"
PLAYER_COMPANY = "Questing Goose Studio"
RIG_COMPANY = "Questing Goose RigLab"
SCANNER_COMPANY = "Questing Goose RigScn"
KEY = "modTrustStore"
RIG = os.path.dirname(os.path.abspath(__file__))
LOCALLOW = os.path.join(os.environ["USERPROFILE"], "AppData", "LocalLow")


def slot_company(n):
    return "Questing Goose Rig%03d" % n


def device_id():
    ps = ("$o=[ordered]@{b=(Get-CimInstance Win32_BaseBoard).SerialNumber;i=(Get-CimInstance Win32_BIOS).SerialNumber;"
          "p=(Get-CimInstance Win32_Processor|Select -First 1).UniqueId;o=(Get-CimInstance Win32_OperatingSystem).SerialNumber};"
          "$o|ConvertTo-Json -Compress")
    out = subprocess.run(["powershell", "-NoProfile", "-Command", ps], capture_output=True, text=True, check=True,
                         creationflags=0x08000000).stdout
    v = json.loads(out)
    return hashlib.sha1("".join(v[k] or "" for k in ("b", "i", "p", "o")).encode()).hexdigest()


def data_path(company):
    return "/".join([LOCALLOW.replace("\\", "/"), company, PRODUCT])


def settings_file(company):
    return os.path.join(LOCALLOW, company, PRODUCT, "SaveFile.es3")


def machine_id(dev, path):
    return hashlib.sha256(f"dse-mod-trust-machine-1|{dev}|{path}|{PRODUCT}".encode()).hexdigest()[:32]


def mac(dev, path, text):
    key = hashlib.sha256(f"dse-mod-trust-1|{dev}|{path}|{PRODUCT}".encode()).digest()
    return hmac.new(key, text.encode(), hashlib.sha256).hexdigest()


def company_of(game):
    """The company name in a copy's globalgamemanagers: the length-prefixed string before the product name."""
    with open(os.path.join(game, PRODUCT + "_Data", "globalgamemanagers"), "rb") as f:
        b = f.read()
    prod = len(PRODUCT).to_bytes(4, "little") + PRODUCT.encode()
    at = b.find(prod)
    while at >= 0:
        for n in range(1, 64):
            start = at - ((n + 3) // 4 * 4)
            if start >= 4 and int.from_bytes(b[start - 4:start], "little") == n:
                s = b[start:start + n]
                if all(32 <= c < 127 for c in s):
                    return s.decode()
        at = b.find(prod, at + 1)
    raise ValueError(f"no company name found in {game}")


def read_es3(file):
    if not os.path.exists(file):
        return None, None
    with open(file, encoding="utf-8-sig") as f:
        text = f.read()
    return text, json.loads(text)


def store_of(doc):
    if not doc or KEY not in doc:
        return {"machines": [], "stopped": []}
    return json.loads(doc[KEY]["value"])


def own_records(store, dev, path):
    """The records of this folder's own section, or None if it has none or its seal does not match."""
    me = machine_id(dev, path)
    for m in store.get("machines") or []:
        if m and m.get("machine") == me:
            if m.get("mac") == mac(dev, path, me + "\n" + m.get("json", "")):
                return json.loads(m["json"]).get("records") or []
            return None
    return None


def approval_sources(dev):
    """Your approvals of this mod, each read from a settings file whose seal matches its own folder."""
    found = []
    def take(file, company):
        _, doc = read_es3(file)
        for r in own_records(store_of(doc), dev, data_path(company)) or []:
            if r.get("id") == MOD_ID and r.get("source") == "Local":
                found.append((r, file))
    take(settings_file(PLAYER_COMPANY), PLAYER_COMPANY)
    take(os.path.join(RIG, "approved-settings.es3"), RIG_COMPANY)
    take(settings_file(RIG_COMPANY), RIG_COMPANY)
    return found


def template_text():
    """Options for a new settings folder: the rig's own settings file, without its approvals."""
    for f in (settings_file(RIG_COMPANY), os.path.join(RIG, "approved-settings.es3")):
        try:
            text, doc = read_es3(f)
            if doc is not None:
                return text
        except (OSError, ValueError):
            pass
    return None


def clone_folders():
    repo = os.path.dirname(RIG)
    roots = [repo]
    try:
        out = subprocess.run(["git", "-C", repo, "worktree", "list", "--porcelain"], capture_output=True, text=True,
                             creationflags=0x08000000).stdout
        roots += [l[9:] for l in out.splitlines() if l.startswith("worktree ")]
    except OSError:
        pass
    seen, out = set(), []
    for r in roots:
        rig = os.path.join(r, "rig")
        if not os.path.isdir(rig):
            continue
        for n in sorted(os.listdir(rig)):
            if n in ("game", "copy") or n.startswith("game-"):
                g = os.path.realpath(os.path.join(rig, n))
                if g.lower() not in seen and os.path.exists(os.path.join(g, PRODUCT + ".exe")):
                    seen.add(g.lower())
                    out.append(g)
    return out


def busy_companies():
    """Settings folders a running copy of the game uses now: never written while it runs."""
    ps = "Get-Process | Where-Object { $_.ProcessName -like 'Probably*' } | ForEach-Object { $_.Path }"
    out = subprocess.run(["powershell", "-NoProfile", "-Command", ps], capture_output=True, text=True,
                         creationflags=0x08000000).stdout
    busy = set()
    for p in out.splitlines():
        if p.strip():
            try:
                busy.add(company_of(os.path.dirname(p.strip())))
            except (OSError, ValueError):
                busy.add(PLAYER_COMPANY)
    return busy


def carry(record, dev, company, developer, force, dry):
    path = data_path(company)
    file = settings_file(company)
    text, doc = read_es3(file)
    store = store_of(doc)
    recs = own_records(store, dev, path)
    mine = next((r for r in recs or [] if r.get("id") == MOD_ID), None)
    if (not force and mine and (mine.get("approvedAt") or "") >= (record.get("approvedAt") or "")
            and bool(mine.get("developerMode")) == developer):
        return f"{company}: already approved"
    r = dict(record)
    r["developerMode"] = developer
    if not developer:
        r["scannerVersion"] = 0
    keep = [x for x in recs or [] if x.get("id") != MOD_ID]
    body = json.dumps({"records": keep + [r]}, separators=(",", ":"), ensure_ascii=False)
    me = machine_id(dev, path)
    now = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.%f0Z")
    section = {"machine": me, "json": body, "mac": mac(dev, path, me + "\n" + body), "savedAt": now}
    if text is None:
        text = template_text()
        doc = json.loads(text) if text else None
        others, stopped = [], (store_of(doc).get("stopped") or [])
    else:
        others = [m for m in store.get("machines") or [] if m and m.get("machine") != me]
        stopped = store.get("stopped") or []
    value = json.dumps({"machines": [section] + others, "stopped": stopped}, separators=(",", ":"), ensure_ascii=False)
    entry = json.dumps({"__type": "string", "value": value}, separators=(",", ":"), ensure_ascii=False)
    if text is None:
        out = '{"' + KEY + '":' + entry + "}"
    elif KEY in doc:
        at = text.index('"' + KEY + '"')
        at = text.index("{", at + len(KEY) + 2)
        _, end = json.JSONDecoder().raw_decode(text, at)
        out = text[:at] + entry + text[end:]
    else:
        at = text.index("{") + 1
        out = text[:at] + '"' + KEY + '":' + entry + ("," if text[at:].strip() != "}" else "") + text[at:]
    json.loads(out)
    mode = "developer mode" if developer else "developer mode off, rescanned on next load"
    if dry:
        return f"{company}: would carry the approval of {record['approvedAt']} ({mode})"
    os.makedirs(os.path.dirname(file), exist_ok=True)
    if os.path.exists(file):
        os.replace(file, file + ".before-approval")
    with open(file + ".tmp", "w", encoding="utf-8") as f:
        f.write(out)
    os.replace(file + ".tmp", file)
    return f"{company}: approval carried ({record['approvedAt']}, {mode})"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slots", type=int, default=0, help="also the settings folders of copy slots 1..N")
    ap.add_argument("--company", action="append", default=[], help="only these settings folders")
    ap.add_argument("--scanner", action="store_true", help="only the scanner copy's folder, written fresh")
    ap.add_argument("--dry-run", action="store_true")
    a = ap.parse_args()
    dev = device_id()
    sources = approval_sources(dev)
    if not sources:
        print("approval: no approval of Probably Together with a matching seal; approve it once in your game or a rig copy")
        return 1
    record, src = max(sources, key=lambda s: (s[0].get("approvedAt") or "", s[0].get("updatedAt") or ""))
    print(f"approval: your approval of {record['approvedAt']} from {src}")
    targets = []
    if a.scanner:
        targets.append((SCANNER_COMPANY, False))
    elif a.company:
        targets += [(c, True) for c in a.company]
    else:
        for g in clone_folders():
            try:
                c = company_of(g)
            except (OSError, ValueError) as e:
                print(f"approval: {e}")
                continue
            if c != SCANNER_COMPANY:
                targets.append((c, True))
        targets += [(slot_company(n), True) for n in range(1, a.slots + 1)]
    busy = busy_companies()
    done, code = set(), 0
    for c, developer in targets:
        if c in done:
            continue
        done.add(c)
        if c == PLAYER_COMPANY:
            print("approval: a copy uses your own game's settings folder; left alone")
        elif c in busy and not a.dry_run:
            print(f"approval: {c}: a copy using it is running; left alone")
            code = 1
        else:
            print("approval: " + carry(record, dev, c, developer, a.scanner, a.dry_run))
    return code


if __name__ == "__main__":
    sys.exit(main())
