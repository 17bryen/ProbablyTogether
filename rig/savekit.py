"""Read or change fields of a Probably Stolen save file (they are plain JSON) for rig tests.

  python savekit.py <save.es3> keys [path]          list what is under a path (default: the shop's top level)
  python savekit.py <save.es3> get <path>           print a value
  python savekit.py <save.es3> set <path> <value>   change a value (JSON: 5000, true, "text")
  python savekit.py <save.es3> copy <new file>      copy a save into the rig to work on

Paths are dotted and start at the shop (playerStore): playerCash, healthData.woundState, afterhourState.dr_jackson.visits.
Start a path with / to address the file's top level instead: /playerStore.value.playerCash.

'set' only writes files inside the rig folder: copy a real save in first. The real shops are never edited.
"""
import json, os, shutil, sys

RIG = os.path.dirname(os.path.abspath(__file__))


def inside_rig(path):
    try:
        return os.path.commonpath([RIG, os.path.abspath(path)]) == RIG
    except ValueError:  # another drive
        return False


class Node:
    """A parsed value plus where it sits in the file text, so 'set' can replace just those characters."""
    __slots__ = ('v', 'start', 'end')

    def __init__(self, v, start, end):
        self.v, self.start, self.end = v, start, end


def parse(text):
    """Easy Save's JSON, which leaves number keys of dictionaries unquoted ({8376:{...}}). Keeps positions."""
    ws = ' ' + chr(9) + chr(10) + chr(13)

    def skip(i):
        while i < len(text) and text[i] in ws:
            i += 1
        return i

    def string(i):
        j = i + 1
        while text[j] != '"':
            j += 2 if text[j] == chr(92) else 1
        return json.loads(text[i:j + 1]), j + 1

    def value(i):
        i = skip(i)
        c = text[i]
        if c == '{':
            out, j = {}, skip(i + 1)
            while text[j] != '}':
                if text[j] == '"':
                    key, j = string(j)
                else:
                    k = j
                    while text[j] not in ':' + ws:
                        j += 1
                    key = text[k:j]
                j = skip(j)
                assert text[j] == ':', 'expected : at %d' % j
                out[key], j = value(j + 1)
                j = skip(j)
                if text[j] == ',':
                    j = skip(j + 1)
            return Node(out, i, j + 1), j + 1
        if c == '[':
            out, j = [], skip(i + 1)
            while text[j] != ']':
                item, j = value(j)
                out.append(item)
                j = skip(j)
                if text[j] == ',':
                    j = skip(j + 1)
            return Node(out, i, j + 1), j + 1
        if c == '"':
            v, j = string(i)
            return Node(v, i, j), j
        j = i
        while j < len(text) and text[j] not in ',}]' + ws:
            j += 1
        return Node(json.loads(text[i:j]), i, j), j

    node, _ = value(0)
    return node


def unwrap(node):
    """Easy Save wraps typed objects as {"__type": ..., "value": {...}}."""
    if isinstance(node.v, dict) and set(node.v.keys()) == {'__type', 'value'}:
        return node.v['value']
    return node


def walk(doc, path):
    """The node at a dotted path (from the shop, or from the file's top level when the path starts with /)."""
    if path.startswith('/'):
        node, parts = doc, [p for p in path[1:].split('.') if p]
    else:
        node, parts = unwrap(doc.v['playerStore']), [p for p in path.split('.') if p]
    for part in parts:
        node = unwrap(node)
        node = node.v[int(part)] if isinstance(node.v, list) else node.v[part]
    return node


def brief(node):
    v = node.v
    if isinstance(v, dict):
        return '{%d keys}' % len(v)
    if isinstance(v, list):
        return '[%d items]' % len(v)
    t = json.dumps(v)
    return t if len(t) <= 80 else t[:77] + '...'


def main(argv):
    if len(argv) < 3:
        print(__doc__)
        return 2
    path, cmd, rest = argv[1], argv[2], argv[3:]
    if cmd == 'copy':
        if not rest or not inside_rig(rest[0]):
            print('copy needs a destination inside the rig folder (%s)' % RIG)
            return 1
        os.makedirs(os.path.dirname(os.path.abspath(rest[0])), exist_ok=True)
        shutil.copyfile(path, rest[0])
        print('copied to', rest[0])
        return 0
    with open(path, encoding='utf-8-sig', newline='') as f:
        text = f.read()
    doc = parse(text)
    if cmd == 'keys':
        node = unwrap(walk(doc, rest[0] if rest else ''))
        if isinstance(node.v, dict):
            for k, v in node.v.items():
                print('%-44s %s' % (k, brief(v)))
        else:
            print(brief(node))
        return 0
    if cmd == 'get':
        print(brief(walk(doc, rest[0])))
        return 0
    if cmd == 'set':
        if not inside_rig(path):
            print('refused: %s is not inside the rig folder. Copy the save in first:' % path)
            print('  python savekit.py "%s" copy "%s"' % (path, os.path.join(RIG, 'saves', os.path.basename(path))))
            return 1
        node = walk(doc, rest[0])
        if isinstance(node.v, (dict, list)):
            print('refused: %s is %s, not a single value' % (rest[0], brief(node)))
            return 1
        try:
            new = json.loads(rest[1])
        except ValueError:
            new = rest[1]
        if isinstance(new, (dict, list)) or (node.v is not None and new is not None and type(new) is not type(node.v)
                                             and not (isinstance(new, (int, float)) and isinstance(node.v, (int, float)) and not isinstance(node.v, bool))):
            print('refused: %s holds %s; %s is a different kind of value' % (rest[0], json.dumps(node.v), json.dumps(new)))
            return 1
        # Only the characters of that one value change; the rest of the file stays byte for byte as the game wrote it.
        text = text[:node.start] + json.dumps(new, ensure_ascii=False) + text[node.end:]
        parse(text)
        with open(path, 'w', encoding='utf-8', newline='') as f:
            f.write(text)
        print('%s: %s -> %s' % (rest[0], json.dumps(node.v), json.dumps(new)))
        return 0
    print(__doc__)
    return 2


if __name__ == '__main__':
    sys.exit(main(sys.argv))
