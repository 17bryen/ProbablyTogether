"""Carries your own approval of Probably Together into the settings of each rig copy of the game.

The game keeps approvals in SaveFile.es3 (key modTrustStore), sealed per settings folder with its own
algorithm (ModTrust.ComputeMac). This reads the approval you gave, checks its seal, and writes it into
each copy's settings folder sealed for that folder. Only this mod, only rig copies: the installed game's
settings are read, never written. Developer mode is left off and the record is marked for a rescan, so
each copy runs the game's mod scanner on its first load and refuses a build the scanner refuses.

  python -I approval.py [--dry-run] [--clone <game folder>]... [--only-clones]
"""
import argparse, datetime, hashlib, hmac, json, os, subprocess, sys

MOD_ID = "bellun_probably_together"
PRODUCT = "Probably Stolen"
PLAYER_COMPANY = "Questing Goose Studio"
KEY = "modTrustStore"
RIG = os.path.dirname(os.path.abspath(__file__))
LOCALLOW = os.path.join(os.environ["USERPROFILE"], "AppData", "LocalLow")


def device_id():
    ps = ("$o=[ordered]@{b=(Get-CimInstance Win32_BaseBoard).SerialNumber;i=(Get-CimInstance Win32_BIOS).SerialNumber;"
          "p=(Get-CimInstance Win32_Processor|Select -First 1).UniqueId;o=(Get-CimInstance Win32_OperatingSystem).SerialNumber};"
          "$o|ConvertTo-Json -Compress")
    out = subprocess.run(["powershell", "-NoProfile", "-Command", ps], capture_output=True, text=True, check=True).stdout
    v = json.loads(out)
    return hashlib.sha1("".join(v[k] or "" for k in ("b", "i", "p", "o")).encode()).hexdigest()


def data_path(company):
    return "/".join([LOCALLOW.replace("\\", "/"), company, PRODUCT])


def machine_id(dev, path):
    return hashlib.sha256(f"dse-mod-trust-machine-1|{dev}|{path}|{PRODUCT}".encode()).hexdigest()[:32]


def mac(dev, path, text):
    key = hashlib.sha256(f"dse-mod-trust-1|{dev}|{path}|{PRODUCT}".encode()).digest()
    return hmac.new(key, text.encode(), hashlib.sha256).hexdigest()


def company_of(game):
    """The company name in the copy's globalgamemanagers: the length-prefixed string before the product name."""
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
        recs = own_records(store_of(doc), dev, data_path(company))
        for r in recs or []:
            if r.get("id") == MOD_ID and r.get("source") == "Local":
                found.append((r, file))
    take(os.path.join(LOCALLOW, PLAYER_COMPANY, PRODUCT, "SaveFile.es3"), PLAYER_COMPANY)
    take(os.path.join(RIG, "approved-settings.es3"), "Questing Goose RigLab")
    for company in sorted(os.listdir(LOCALLOW)):
        if company != PLAYER_COMPANY and company.startswith("Questing Goose"):
            take(os.path.join(LOCALLOW, company, PRODUCT, "SaveFile.es3"), company)
    return found


def clone_folders(extra, discover=True):
    repo = os.path.dirname(RIG)
    roots = [repo] if discover else []
    if discover:
        try:
            out = subprocess.run(["git", "-C", repo, "worktree", "list", "--porcelain"], capture_output=True, text=True).stdout
            roots += [l[9:] for l in out.splitlines() if l.startswith("worktree ")]
        except OSError:
            pass
    seen, games = set(), []
    for r in roots:
        rig = os.path.join(r, "rig")
        if not os.path.isdir(rig):
            continue
        for n in sorted(os.listdir(rig)):
            if n == "game" or n == "copy" or n.startswith("game-"):
                games.append(os.path.join(rig, n))
    games += extra
    out = []
    for g in games:
        g = os.path.realpath(g)
        if g.lower() not in seen and os.path.exists(os.path.join(g, PRODUCT + ".exe")):
            seen.add(g.lower())
            out.append(g)
    return out


def rig_running():
    ps = "Get-Process | Where-Object { $_.ProcessName -like 'Probably*' } | ForEach-Object { $_.Path }"
    out = subprocess.run(["powershell", "-NoProfile", "-Command", ps], capture_output=True, text=True).stdout
    return [p for p in out.splitlines() if p.strip()]


def carry(record, dev, company, dry):
    path = data_path(company)
    folder = os.path.join(LOCALLOW, company, PRODUCT)
    file = os.path.join(folder, "SaveFile.es3")
    text, doc = read_es3(file)
    store = store_of(doc)
    recs = own_records(store, dev, path)
    mine = next((r for r in recs or [] if r.get("id") == MOD_ID), None)
    if mine and (mine.get("approvedAt") or "") >= (record.get("approvedAt") or ""):
        return f"{company}: already approved"
    r = dict(record)
    r["developerMode"] = False
    r["scannerVersion"] = 0
    keep = [x for x in recs or [] if x.get("id") != MOD_ID]
    body = json.dumps({"records": keep + [r]}, separators=(",", ":"), ensure_ascii=False)
    me = machine_id(dev, path)
    now = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.%f0Z")
    section = {"machine": me, "json": body, "mac": mac(dev, path, me + "\n" + body), "savedAt": now}
    others = [m for m in store.get("machines") or [] if m and m.get("machine") != me]
    value = json.dumps({"machines": [section] + others, "stopped": store.get("stopped") or []}, separators=(",", ":"), ensure_ascii=False)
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
    if dry:
        return f"{company}: would carry the approval of {record['approvedAt']}"
    os.makedirs(folder, exist_ok=True)
    if text is not None:
        with open(file + ".before-approval", "w", encoding="utf-8") as f:
            f.write(text)
    with open(file + ".tmp", "w", encoding="utf-8") as f:
        f.write(out)
    os.replace(file + ".tmp", file)
    return f"{company}: approval carried ({record['approvedAt']}), the game rescans it on first load"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--clone", action="append", default=[])
    ap.add_argument("--only-clones", action="store_true", help="only the --clone folders")
    a = ap.parse_args()
    dev = device_id()
    sources = approval_sources(dev)
    if not sources:
        print("approval: no approval of Probably Together found with a matching seal; approve it once in the game")
        return 1
    record, src = max(sources, key=lambda s: (s[0].get("approvedAt") or "", s[0].get("updatedAt") or ""))
    print(f"approval: your approval of {record['approvedAt']} from {src}")
    running = [p for p in rig_running() if not p.lower().startswith(os.path.join(os.environ.get("ProgramFiles(x86)", ""), "Steam").lower())]
    if running and not a.dry_run:
        print("approval: a rig copy is running; stop it first (rig.ps1 stopall)")
        return 1
    companies = []
    for g in clone_folders(a.clone, not a.only_clones):
        try:
            c = company_of(g)
        except (OSError, ValueError) as e:
            print(f"approval: {e}")
            continue
        if c == PLAYER_COMPANY:
            print(f"approval: {g} uses your own game's settings folder; left alone")
        elif c not in companies:
            companies.append(c)
    for c in companies:
        print("approval: " + carry(record, dev, c, a.dry_run))
    return 0


if __name__ == "__main__":
    sys.exit(main())
