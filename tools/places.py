"""Makes src/DL2Trainer.Core/places.tsv: where collectibles are and quests start.

    python tools/places.py "<Dying Light 2 folder>"

Only reads the game's archives. A map is a tree of prefabs, each placed inside another, so a position in
the world follows from every step above it. The inhibitors are used as a check: the game also lists their
positions in the world directly, and the script stops when the two do not agree.
Columns: map, kind, id, name (or the &key& of the game's text), x, y, z.
"""
import bisect, collections, json, math, os, re, struct, sys, zipfile

BASE = ["source/data0.pak", "source/data1.pak", "source/data2.pak"]  # Later archives replace files of earlier ones.
MAPS = {"city": BASE, "dlc_opera": BASE + ["dlc_opera/data0.pak", "dlc_opera/data1.pak"]}
KINDS = {"PostCard": "Postcard", "Tape": "Tape", "Note": "Note"}
HUBS = {"reg01_hub_market_church": "Bazaar", "hub_ship_interior": "PK ship", "loc_canteen_r02": "Fish Eye"}
# Names that cannot be made from the id.
NAMES = {"PLAGUEWITCH": "Plague Witch", "MQ_ItsAlive_NPC": "It's Alive", "As_Mister_Z": "Mister Z", "AS_Mister_Z_PK": "Mister Z", "LeonsWife": "Leon's Wife",
         "PKIntelligence_01": "PK Intelligence", "RadioQG": "Radio", "AS_ScareCrowQueen_PK": "Scarecrow Queen", "SQ_StartDeserter": "Deserter note"}
IDENTITY = [[1, 0, 0], [0, 1, 0], [0, 0, 1]]


# ---- Prefab files: text as JSON, or "MsgP" and MessagePack ----

def unpack(b, i):
    c = b[i]; i += 1
    if c < 0x80: return c, i
    if c < 0x90: return pairs(b, i, c & 15)
    if c < 0xA0: return items(b, i, c & 15)
    if c < 0xC0: return text(b, i, c & 31)
    if c >= 0xE0: return c - 256, i
    if c == 0xC0: return None, i
    if c in (0xC2, 0xC3): return c == 0xC3, i
    if c == 0xCA: return struct.unpack_from(">f", b, i)[0], i + 4
    if c == 0xCB: return struct.unpack_from(">d", b, i)[0], i + 8
    if 0xCC <= c <= 0xD3:
        n = 1 << (c - 0xCC) % 4
        return int.from_bytes(b[i:i + n], "big", signed=c >= 0xD0), i + n
    if 0xD4 <= c <= 0xD8: n = 1 << (c - 0xD4); return b[i + 1:i + 1 + n], i + 1 + n
    first = {0xC4: 0xC4, 0xC5: 0xC4, 0xC6: 0xC4, 0xC7: 0xC7, 0xC8: 0xC7, 0xC9: 0xC7, 0xD9: 0xD9, 0xDA: 0xD9, 0xDB: 0xD9,
             0xDC: 0xDB, 0xDD: 0xDB, 0xDE: 0xDD, 0xDF: 0xDD}.get(c)
    if first is None: raise ValueError(f"unknown MessagePack type {c:#x}")
    size = 1 << (c - first)
    n = int.from_bytes(b[i:i + size], "big"); i += size
    if c <= 0xC6: return b[i:i + n], i + n
    if c <= 0xC9: return b[i + 1:i + 1 + n], i + 1 + n
    if c <= 0xDB: return text(b, i, n)
    return items(b, i, n) if c <= 0xDD else pairs(b, i, n)

def text(b, i, n): return b[i:i + n].decode("utf-8", "replace"), i + n

def items(b, i, n):
    found = []
    for _ in range(n): v, i = unpack(b, i); found.append(v)
    return found, i

def pairs(b, i, n):
    found = {}
    for _ in range(n):
        k, i = unpack(b, i); v, i = unpack(b, i); found[str(k)] = v
    return found, i

Entity = collections.namedtuple("Entity", "name prefab move turn scale fields")

def prefabs(key, raw):
    """The prefab of a file, and the variants of it that the same file holds under names of their own."""
    data = unpack(raw, 4)[0] if raw[:4] == b"MsgP" else json.loads(raw.decode("utf-8-sig", "replace"))
    for name, section in data.items():
        if isinstance(section, dict): yield key if name == "__filename__" else name.lower(), list(entities(section))

def entities(section):
    for c in section.get("RuntimeData", {}).get("Components", []):
        if c.get("Class") != "CEntity": continue
        native = c.get("PrefabFieldsNative", {})
        get = lambda f, other: native[f][1] if f in native else other
        yield Entity(str(get("m_Name", "")), str(get("m_PrefabName", "")).lower(), get("m_Translate", [0, 0, 0]),
                     get("m_Rotate", [0, 0, 0]), get("m_Scale", [1, 1, 1]), c.get("Fields", {}))


# ---- The tree ----

NAME = re.compile(rb'm_Name(?:": \[12, "|\x92\x0c(?:[\xa0-\xbf]|\xd9.))([^\x00-\x1f;"\x80-\xff]+)', re.S)
PREFAB = re.compile(rb'm_PrefabName(?:": \[12, "([^"]+)"|\x92\x0c(?:([\xa0-\xbf])|\xd9(.)))', re.S)

def children(raw):
    for m in PREFAB.finditer(raw):
        if m[1]: yield m[1].decode("latin1").lower(); continue
        n = m[2][0] & 31 if m[2] else m[3][0]
        yield raw[m.end():m.end() + n].decode("latin1").lower()

def times(a, b): return [[sum(a[i][k] * b[k][j] for k in range(3)) for j in range(3)] for i in range(3)]

def turned(angles):
    (cx, sx), (cy, sy), (cz, sz) = [(math.cos(math.radians(v)), math.sin(math.radians(v))) for v in angles]
    return times(times([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]], [[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]]), [[1, 0, 0], [0, cx, -sx], [0, sx, cx]])

def walk(game, archives, root, wanted):
    """Every entity in the prefabs that lead to a wanted name: (names from the map down, entity, position)."""
    raw = {}
    for a in archives:
        with zipfile.ZipFile(os.path.join(game, "ph", a)) as z:
            for n in z.namelist():
                if n.endswith(".prefab"): raw[n.rsplit("/", 1)[-1][:-7].lower()] = z.read(n)
    parents = collections.defaultdict(set)
    for k, b in raw.items():
        for c in children(b): parents[c].add(k)
    need = {k for k, b in raw.items() if b"Collectable_" in b or any(n in wanted for n in NAME.findall(b))}
    todo = list(need)
    while todo:
        for p in parents.get(todo.pop(), ()):
            if p not in need: need.add(p); todo.append(p)
    parsed = {name: found for k in need for name, found in prefabs(k, raw[k])}
    stack = [(root, IDENTITY, [0, 0, 0], (), ())]
    while stack:
        key, turn, at, names, above = stack.pop()
        for e in parsed[key]:
            here = [at[i] + sum(turn[i][j] * e.move[j] for j in range(3)) for i in range(3)]
            path = names + tuple(reversed(e.name.split(";"))) if e.name else names
            yield path, e, here
            if e.prefab in parsed and e.prefab not in above and e.prefab != key:
                inner = [[v * e.scale[j] for j, v in enumerate(row)] for row in times(turn, turned(e.turn))]
                stack.append((e.prefab, inner, here, path, above + (key,)))


# ---- What to look for ----

def read(game, archive, name):
    with zipfile.ZipFile(os.path.join(game, "ph", archive)) as z: return z.read(name)

def collectibles(game):
    found = {}
    for f in ("collectables", "collectables_opera"):
        source = read(game, "source/data2.pak", f"scripts/inventory/{f}.scr").decode("latin1")
        for block in re.split(r'(?=\bItem\(")', source)[1:]:
            code = re.match(r'Item\("([^"]+)"', block)[1]
            kind, name = re.search(r"ItemType\(ItemType_(\w+)\)", block), re.search(r'Name\("(&[^"]+&)"\)', block)
            if kind and kind[1] in KINDS: found.setdefault(code, (KINDS[kind[1]], name[1] if name else code, f.endswith("opera")))
    return found

# ---- Quests ----

# The steps of a quest that lead the player somewhere, and the field with the map path of that person or thing.
STEPS = {"SetQuestGiver": "m_QuestGiver", "Dialogue": "m_DialogEntity", "Use": "m_Entities", "GoTo": "m_Entity", "ShowIndicator": "m_Entity",
         "PointOfInterest": "m_Entity", "TakeItem": "m_Entities", "Kill": "m_Entities"}
# Never where a quest starts: calls and voices that come to the player, and leftovers of the developers.
PASSIVE = ("Trail", "Show", "Hide", "Enable", "Disable", "ShowArea", "HideArea", "CancelDialogue")
NOWHERE = re.compile(r"voicemail|/vm_|radio.*gpl|test_fake_starter|benchmark|_agenda")
# What else names the person or place of a step that the game marks on the map.
PATHS = ("m_QuestGiver", "m_DialogEntity", "m_Entities", "m_Entity", "m_Npc", "m_NPC", "m_LocationEntity", "m_QuestArea")
Quest = collections.namedtuple("Quest", "id file kind giver steps node goals objectives")
# One step while it is active: marked if the game shows it on the map, and the objective it names, if any.
Goal = collections.namedtuple("Goal", "node marked objective path take")

def fields(b, i, end):
    found = {}
    while i < end and b[i] != 0xFF:
        n = struct.unpack_from("<H", b, i + 1)[0]
        size = struct.unpack_from("<I", b, i + 3 + n)[0]
        found[b[i + 3:i + 3 + n].decode("latin1")] = (b[i], b[i + 7 + n:i + 7 + n + size])
        i += 7 + n + size
    return found, i + 1

def quests(game):
    """Every quest with the first places it leads to. The story is a graph of objects that name each other by address."""
    b, classes, objects = read(game, "source/data0.pak", "story/main/main.bin"), [], {}
    i = 4
    for _ in range(struct.unpack_from("<I", b)[0]):
        n = struct.unpack_from("<H", b, i)[0]
        classes.append((b[i + 2:i + 2 + n].decode("latin1"), struct.unpack_from("<Q", b, i + 2 + n)[0])); i += 10 + n
    for name, address in classes:
        found, i = fields(b, i, len(b)); objects[address] = (name, found)
    if i != len(b): sys.exit("the story file has another form")

    def word(o, k): return o[k][1][2:].decode("latin1") if k in o and len(o[k][1]) > 2 else ""
    def link(o, k): return struct.unpack("<Q", o[k][1])[0] if k in o and len(o[k][1]) == 8 else 0
    def links(o, k):
        v = o[k][1] if k in o else bytes(4)
        return struct.unpack_from(f"<{struct.unpack_from('<I', v)[0]}Q", v, 4)

    addresses = sorted(objects)
    node_of = {link(o, "m_Logic"): a for a, (c, o) in objects.items() if c in ("Actions::Node", "Actions::Group")}
    groups = collections.defaultdict(list)
    for a, (c, o) in objects.items():
        if c == "Actions::Group": groups[link(o, "m_Logic")].append(a)

    def owner(address):  # Links lead to a connector, which often lies inside the object of its step.
        a = addresses[bisect.bisect_right(addresses, address) - 1]
        if address - a > 0x400: return None
        return link(objects[a][1], "m_Node") or node_of.get(a)
    def after(o):
        ways = []
        for k, (t, v) in o.items():
            if t == 85 and "Out" in k: ways += links(fields(v, 0, len(v))[0], "m_Next")
            elif t == 25 and "Output" in k: ways += [w for x in links(o, k) if x in objects for w in links(objects[x][1], "m_Next")]
        return [n for n in map(owner, ways) if n in objects]
    def starts(group):
        return [n for n in links(objects[group][1], "m_Nodes") if objects.get(link(objects.get(n, ("", {}))[1], "m_Logic"), ("",))[0] == "Actions::StartLogic"]
    def steps(group):
        """The steps in the order in which the player gets to them, going into groups on the way."""
        seen, found, waiting = set(), [], [collections.deque(starts(group))]
        while waiting:
            if not waiting[-1]: waiting.pop(); continue
            n = waiting[-1].popleft()
            if n in seen: continue
            seen.add(n)
            logic = objects.get(link(objects[n][1], "m_Logic"))
            if logic is None: continue
            found.append(logic); waiting[-1].extend(after(logic[1]))
            if objects[n][0] == "Actions::Group" and n != group: waiting.append(collections.deque(starts(n)))
        return found

    def inside(group):
        for n in links(objects[group][1], "m_Nodes"):
            if n not in objects: continue
            logic = objects.get(link(objects[n][1], "m_Logic"))
            if logic: yield link(objects[n][1], "m_Uid"), logic[0].split("::")[-1][:-5], logic[1]
            if objects[n][0] == "Actions::Group": yield from inside(n)
    def progress(group):
        """What tells how far a quest is: its possible next steps, and for each objective the steps that start and complete it."""
        goals, objectives = [], collections.defaultdict(lambda: ([], []))
        for node, name, step in inside(group):
            if name in ("StartObjective", "CompleteObjective"): objectives[link(step, "m_ObjectiveId")][name == "CompleteObjective"].append(node)
            path = next((p for p in (word(step, k).split(";")[0] for k in PATHS) if p), "")
            if path.split("/")[0] not in MAPS or NOWHERE.search(path) or name in PASSIVE: continue
            told = objects.get(link(step, "m_ObjectiveDataPtr"), ("", {}))[1]
            objective = word(told, "objective") if word(told, "objective").isdigit() else ""
            # Something to take is always worth showing: the game does not tie all of them to their objective.
            marked = bool(name == "TakeItem" or objective or link(step, "m_IndicatorParametersPtr"))
            if marked or name in ("Dialogue", "Use", "TakeItem", "GoTo") and not path.endswith("_gpl"): goals.append(Goal(node, marked, objective, path, name == "TakeItem"))
        return goals, dict(objectives)

    kinds = {}
    with zipfile.ZipFile(os.path.join(game, "ph", "source/data0.pak")) as z:
        for n in z.namelist():
            if not n.startswith("story/main/objectives/"): continue
            for m in re.finditer(r"Story::Objective::QuestDefinition:\s*\n((?:  - .*\n)+)", z.read(n).decode("utf-8", "replace")):
                f = dict(re.findall(r"  - (m_\w+): ?(.*)", m[1])); kinds[f.get("m_Uid", "").strip()] = f.get("m_QuestCategory", "Side").strip()
    named = {word(o, "m_Quest"): word(o, "m_QuestGiver") for _, o in objects.values() if word(o, "m_Quest") and word(o, "m_QuestGiver")}
    found = {}
    for a, (c, o) in objects.items():
        if c != "Story::QuestLogic": continue
        for g in groups[a]:
            code, places = word(o, "m_Quest"), []
            for name, step in steps(g):
                name = name[7:-5]
                path = word(step, STEPS[name]).split(";")[0] if name in STEPS else ""
                if path.split("/")[0] in MAPS and not NOWHERE.search(path): places.append((name, path))
            giver = named.get(code) or next((p for n, p in places if n == "SetQuestGiver"), "")
            # A quest can have a version for each side. Each has its own file and can start elsewhere.
            found[code, word(objects[g][1], "m_FileName")[:-6]] = Quest(code, word(objects[g][1], "m_FileName")[:-6], kinds.get(code, ""), giver, tuple(p for _, p in places),
                link(objects[g][1], "m_Uid"), *progress(g))
    return list(found.values())

def texts(game):
    b = read(game, "source/data_lang/dataen.pak", "texts/pc/pc_en_lang.binsloc")
    def words(field):
        i = b.index(field) + len(field) + 4; found = []
        n = struct.unpack_from("<I", b, i)[0]; i += 4
        for _ in range(n):
            size = struct.unpack_from("<H", b, i)[0]; found.append(b[i + 2:i + 2 + size].decode("utf-8", "replace")); i += 2 + size
        return found
    return dict(zip(words(b"m_keys"), words(b"m_Values")))

def inhibitors(game):
    b, mask, found = read(game, "source/data1.pak", "maps/city/city.location_mgr.pc.bin"), (1 << 48) - 1, {}
    start = (struct.unpack_from("<Q", b)[0] & mask) - 1
    for i in range(struct.unpack_from("<i", b, 8)[0]):
        record = struct.unpack_from("<Q", b, start + 8 * i)[0] - 1
        name = struct.unpack_from("<Q", b, record + 0xF8)[0] - 1
        if not 0 <= name < len(b): continue
        code = b[name:b.index(0, name)].decode("latin1")
        if code.startswith("Collectable_Inhibitor_"): found[code] = struct.unpack_from("<12f", b, record + 0x50)[3::4]
    return found

def apart(spots):
    """One spot for those that lie within a few steps of each other."""
    found = []
    for at in spots:
        if all(math.dist(at, s) > 5 for s in found): found.append(at)
    return found

def title(path):
    parts = path.split("/")
    name = re.sub(r"^(AS|MQ|SQ)_|_(PK|Surv|Opera|Quizgiver)$", "", parts[-1])
    name = re.sub(r"^(AS|MQ|SQ)_|_\d+$", "", name).split("_")[-1]
    name = re.sub(r"(?<=[a-z][a-z])(?=[A-Z])", " ", name)
    if "Dogtags_" in parts[-1]: name = "Dogtags note " + parts[-1].split("_")[1]
    name = NAMES.get(parts[-1], name)
    side = "Survivors" if "Surv" in parts else "Peacekeepers" if "PK" in parts else HUBS.get(parts[1].lstrip("^"), "")
    return f"{name}, {side}" if side else name


KIND = {"Main": "Main quest", "Side": "Side quest", "CoopReplayableMission": "Side quest"}
# Parts of the game that are kept as quests but that the player never gets as one.
HIDDEN = re.compile(r"common_path|darkhollow|military_cube|gaas_|jackmatt|gp2|monkey_|newgameplus|boardquest|simple_quest_postman_lockers|electricitychanges|staticchallenges|voice_mails")
TRIES = 8  # So many steps of a quest are tried until one has a single place on the map.

def main(game):
    items, known, words, rows = collectibles(game), inhibitors(game), texts(game), []
    # What the player never sees as a quest has no description.
    story = [q for q in quests(game) if q.kind in KIND and not HIDDEN.match(q.file) and f"obj_{q.id}_descr" in words and "_" not in words.get(f"obj_{q.id}_text", "_")]
    starts = {q.file: list(dict.fromkeys([q.giver] * bool(q.giver) + list(q.steps)))[:TRIES] for q in story}
    wanted = {p for g in starts.values() for p in g} | {g.path for q in story for g in q.goals}
    spots = collections.defaultdict(set)
    for root, archives in MAPS.items():
        paths = {p: p.split("/")[1:] for p in wanted if p.startswith(root + "/")}
        ends = collections.defaultdict(list)
        for p, parts in paths.items(): ends[parts[-1]].append((p, [part.lstrip("^").lower() for part in parts]))
        things, check = collections.defaultdict(set), {}
        for path, e, at in walk(game, archives, root, {n.encode() for n in ends}):
            for code in {e.name, *(v for v in e.fields.values() if isinstance(v, str))}:
                # An id on something larger, such as a floor, only says what is somewhere inside it.
                if code in known and "inhibitor" in e.prefab: check[code] = math.dist(at, known[code])
                if code in items and e.prefab == "collectableobject": things[code].add(tuple(round(v, 1) for v in at))
            if e.name:
                for p, parts in ends.get(path[-1], ()):
                    names = iter([n.lower() for n in path])  # The story does not always write them the same way.
                    if all(part in names for part in parts): spots[p].add(tuple(round(v, 1) for v in at))
        if root == "city" and (len(check) < 80 or max(check.values()) > 1): sys.exit(f"the positions do not agree: {len(check)}, {max(check.values())}")
        for code, found in things.items():
            # The Bloody Ties map also holds a leftover copy of something from the city.
            if root != "city" and not items[code][2]: continue
            found = apart(sorted(found))
            for i, at in enumerate(found, 1):
                rows.append((root, items[code][0], code, items[code][1] + (f" (place {i} of {len(found)})" if len(found) > 1 else ""), at))
        print(root, "inhibitors agreeing:", len(check))
    for q in story:
        paths = starts[q.file]
        path = next((p for p in paths if len(apart(sorted(spots[p]))) == 1), None)
        if path is None: print("no single starting place:", q.kind, q.file, "|", words[f"obj_{q.id}_text"], "|", paths[:2]); continue
        note = title(path) if path == q.giver else "quest board" if "/ASQ_" in path else ""
        # A name that the title already has is not repeated, but the side is kept.
        if note and note.split(", ")[0].lower() in words[f"obj_{q.id}_text"].lower(): note = ", ".join(note.split(", ")[1:])
        rows.append((path.split("/")[0], KIND[q.kind], q.file, f"&obj_{q.id}_text&" + (f" ({note})" if note else ""), min(spots[path])))
    print(dict(collections.Counter((r[0], r[1]) for r in rows)))
    write("places.tsv", ([*r[:4], *(f"{v:.1f}" for v in r[4])] for r in sorted(rows, key=lambda r: r[:3])))
    write("quests.tsv", progress_rows(story, words, spots))

def progress_rows(story, words, spots):
    """Lines that start with quest, objective or step; the last two belong to the quest above them."""
    count = collections.Counter()
    for q in sorted(story, key=lambda q: q.file):
        yield ["quest", q.file, KIND[q.kind], str(q.node), f"obj_{q.id}_text"]
        for code, (begin, end) in q.objectives.items():
            if begin: yield ["objective", ";".join(map(str, begin)), ";".join(map(str, end)), f"obj_{code}_text"]
        same = collections.Counter((g.marked, g.objective) for g in q.goals if g.objective)
        for g in q.goals:
            found = apart(sorted(spots[g.path])); count[len(found) == 1] += 1
            if len(found) != 1: continue
            # Steps for the same objective are told apart by the game's name for the thing.
            name = re.sub(r"[_ ]+|(?<=[a-z])(?=[A-Z])", " ", re.sub("^QO_", "", g.path.split("/")[-1])) if same[g.marked, g.objective] > 1 or g.take else ""
            yield ["step", str(g.node), "marked" if g.marked else "", f"obj_{g.objective}_text" if g.objective else "", name, g.path.split("/")[0], *(f"{v:.1f}" for v in found[0])]
    print("steps with and without a single place:", count[True], count[False])

def write(name, rows):
    with open(os.path.join(os.path.dirname(__file__), "..", "src", "DL2Trainer.Core", name), "w", encoding="utf-8", newline="\n") as f:
        for r in rows: f.write("\t".join(r) + "\n")


if __name__ == "__main__":
    if len(sys.argv) != 2: sys.exit(__doc__)
    main(sys.argv[1])
