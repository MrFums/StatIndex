"""Builds files/statindex-data.json from the game's map scenes and SPT's database (SPT 5.0).

maps: key id -> map ids its locks are on. Each map's own scene list says which scenes it loads, so a lock is put on
      exactly the maps that load it. Only real lock fields count: a jacket that can hold a key isn't a lock.
vehicleDefaults: keys set on 3+ vehicle models; their vehicle locks are skipped.
questKeys: keys no lock uses that a quest wants found or handed over.
collector: fallback Collector item list (existing entries in the output file are kept).

    pip install UnityPy
    python tools/build_data.py <SPT folder> [out] [--report]

Rerun after a game update. Read-only on the install.
"""
import collections
import concurrent.futures
import glob
import json
import os
import re
import struct
import sys

import UnityPy

VEHICLE_MODELS = 3
# Kamaz_4310_on (1) -> kamaz_4310
MODEL_STATE = re.compile(r'(\s*\(\d+\))+$|_(on|off|open|closed)$', re.IGNORECASE)
# EFT.Interactive.WorldInteractiveObject and what derives from it
LOCKS = {'WorldInteractiveObject', 'Door', 'KeycardDoor', 'DoorSwitch', 'SlidingDoor', 'ExfiltrationDoor', 'Trunk',
         'LootableContainer', 'Switch', 'CardReader', 'NoPowerDoor'}
# WorldInteractiveObject's fields start here: TriggersMap, Snap, KeyId, skill check, Id, ..., _doorState
FIELDS = 52
STATES = {0: 'None', 1: 'Locked', 2: 'Shut', 4: 'Open'}
ID = re.compile(r'^[0-9a-f]{24}$')
CARD = re.compile(rb'\x18\x00\x00\x00([0-9a-f]{24})')


def database(game):
    for root, dirs, _ in os.walk(os.path.join(game, 'SPT_Runtime', 'SPT_Data')):
        if root.endswith('database') and 'locations' in dirs:
            return root
    sys.exit('No SPT database under SPT_Runtime/SPT_Data')


def load(path):
    with open(path, encoding='utf-8') as f:
        return json.load(f)


def is_a(items, tpl, node):
    while tpl and tpl in items:
        if items[tpl]['_name'] == node:
            return True
        tpl = items[tpl].get('_parent')
    return False


def model(name):
    previous = None
    while previous != name:
        previous, name = name, MODEL_STATE.sub('', name)
    return name.lower()


def collector(db, items):
    """Items handed over for the quest whose reward is the biggest secure container (Kappa, Collector); if two give
    one as big, the one asking for more."""
    def cells(tpl):
        grids = items.get(tpl, {}).get('_props', {}).get('Grids') or []
        return sum(g['_props']['cellsH'] * g['_props']['cellsV'] for g in grids)

    best, best_cells = set(), 0
    for quest in load(os.path.join(db, 'templates', 'quests.json')).values():
        rewards = (quest.get('rewards') or {}).get('Success') or []
        size = max((cells(i.get('_tpl')) for r in rewards for i in r.get('items') or []
                    if is_a(items, i.get('_tpl'), 'MobContainer')), default=0)
        if size == 0:
            continue
        wanted = {t for c in (quest.get('conditions') or {}).get('AvailableForFinish') or []
                  if c.get('conditionType') == 'HandoverItem'
                  for t in (c.get('target') if isinstance(c.get('target'), list) else [c.get('target')]) if t}
        if size > best_cells or size == best_cells and len(wanted) > len(best):
            best, best_cells = wanted, size
    return best


def quest_items(db):
    """Every item a quest wants found or handed over."""
    wanted = set()
    for quest in load(os.path.join(db, 'templates', 'quests.json')).values():
        for c in (quest.get('conditions') or {}).get('AvailableForFinish') or []:
            if c.get('conditionType') in ('HandoverItem', 'FindItem'):
                target = c.get('target')
                wanted |= set(target if isinstance(target, list) else [target])
    return wanted


def map_scenes(data, db):
    """map id -> the scenes it loads, from the scenes preset its base.json names."""
    by_path, by_name = collections.defaultdict(list), {}
    for bundle in glob.glob(os.path.join(data, 'StreamingAssets', 'Windows', 'maps', '*.bundle')):
        for o in UnityPy.load(bundle).objects:
            if o.type.name != 'MonoBehaviour':
                continue
            preset = o.read_typetree()
            by_path[o.path_id].append(preset)
            by_name[(os.path.basename(bundle).lower(), preset['m_Name'].lower())] = preset

    def scenes(preset, seen):
        if id(preset) in seen:
            return set()
        seen.add(id(preset))
        found = {key['path'].lower() for key in preset['_scenesResourceKeys']}
        for child in preset['ChildPresets']:
            for c in by_path.get(child['m_PathID'], []):
                found |= scenes(c, seen)
        return found

    maps = {}
    for path in sorted(glob.glob(os.path.join(db, 'locations', '*', 'base.json'))):
        base = load(path)
        scene = base.get('Scene') or {}
        if not scene.get('path') or base.get('IsHideout'):
            continue
        name = re.sub(r'\.asset$', '', scene['rcid'], flags=re.IGNORECASE).lower()
        preset = by_name.get((os.path.basename(scene['path']).lower(), name))
        if preset is None:
            print(f'  no scene list for {base["Id"]} ({scene["path"]})', flush=True)
            continue
        maps[base['Id'].lower()] = scenes(preset, set())
    return maps


def lock(raw):
    """(key id, object id, door state) of a WorldInteractiveObject, None when the bytes don't fit."""
    try:
        def text(p):
            n = struct.unpack_from('<i', raw, p)[0]
            if not 0 <= n < 400 or p + 4 + n > len(raw):
                raise ValueError
            return raw[p + 4:p + 4 + n].decode('utf-8'), (p + 4 + n + 3) & ~3

        p = FIELDS
        triggers = struct.unpack_from('<i', raw, p)[0]
        if not 0 <= triggers < 50:
            return None
        p += 4
        for _ in range(triggers):
            _, p = text(p + 4)
        key, p = text(p + 4)
        name, p = text(p + 12)
        # 23 ints on: angle, keep rotation, 3 points, lock handle, 2 angles, 2 axes, animation, shift, obstacle
        return key.strip().lower(), name, struct.unpack_from('<i', raw, p + 23 * 4)[0]
    except (struct.error, ValueError, UnicodeDecodeError):
        return None


def scan(job):
    """Every keyed lock in one level file: (class, key, object id, state, vehicle model)."""
    level, _ = job
    locks, unread = [], 0
    for o in UnityPy.load(level).objects:
        if o.type.name != 'MonoBehaviour':
            continue
        raw = o.get_raw_data()
        # cheap test first: nearly every object has no key id in it
        if not CARD.search(raw):
            continue
        behaviour = o.read(check_read=False)
        kind = behaviour.m_Script.read().m_ClassName
        if kind not in LOCKS:
            continue
        found = lock(raw)
        if found is None:
            unread += 1
            continue
        key, name, state = found
        if ID.match(key):
            vehicle = None
            if kind == 'Trunk':
                t = behaviour.m_GameObject.read().m_Transform.read()
                vehicle = model(t.m_Father.read().m_GameObject.read().m_Name) if t.m_Father and t.m_Father.path_id else ''
            locks.append((kind, key, name, state, vehicle))
        if kind == 'CardReader':
            # its cards: key id, trigger id, accepted or not
            for m in CARD.finditer(raw):
                p = m.end()
                size = struct.unpack_from('<i', raw, p)[0]
                if not 0 <= size < 400:
                    continue
                accepted = struct.unpack_from('<i', raw, (p + 4 + size + 3) & ~3)[0] & 0xff
                locks.append((kind, m.group(1).decode(), name, 1 if accepted else -1, None))
    return locks, unread


def main(game, out, report):
    db = database(game)
    items = load(os.path.join(db, 'templates', 'items.json'))
    keys = {i for i, t in items.items() if t['_type'] == 'Item' and is_a(items, t['_parent'], 'Key')}
    data = os.path.join(game, 'EscapeFromTarkov_Data')
    maps = map_scenes(data, db)
    print(f'{len(keys)} keys, {len(maps)} maps', flush=True)

    settings = UnityPy.load(os.path.join(data, 'globalgamemanagers'))
    scenes = next(o.read_typetree()['scenes'] for o in settings.objects if o.type.name == 'BuildSettings')
    levels = {s.lower(): os.path.join(data, f'level{i}') for i, s in enumerate(scenes)}
    used = sorted(s for s in set().union(*maps.values()) if s in levels and os.path.exists(levels[s]))
    with concurrent.futures.ProcessPoolExecutor(max(1, min(6, (os.cpu_count() or 2) // 2))) as pool:
        scanned = dict(zip(used, pool.map(scan, [(levels[s], s) for s in used], chunksize=4)))
    unread = sum(n for _, n in scanned.values())
    if unread:
        print(f'  {unread} lock objects could not be read: the field layout may have changed', flush=True)

    models = collections.defaultdict(set)
    for locks, _ in scanned.values():
        for _, key, _, _, vehicle in locks:
            if vehicle is not None:
                models[key].add(vehicle)
    defaults = {k for k, v in models.items() if len(v) >= VEHICLE_MODELS}
    names = load(os.path.join(db, 'locales', 'global', 'en.json'))
    shown = lambda k: names.get(k + ' Name') or k
    for k in sorted(defaults):
        print(f'  vehicle default, its vehicle locks left out: {shown(k)} on {sorted(models[k])}', flush=True)

    result = collections.defaultdict(set)
    # locks that don't need the key (left unlocked, or a reader refusing the card): only for keys with no other lock
    spare = collections.defaultdict(set)
    skipped = collections.defaultdict(set)
    for map_id, loaded in maps.items():
        for scene in loaded:
            for kind, key, name, state, vehicle in scanned.get(scene, ((), 0))[0]:
                if key not in keys:
                    skipped[key].add(f'{map_id}: {kind} {name}, not a key item')
                elif vehicle is not None and key in defaults:
                    skipped[key].add(f'{map_id}: {name}, vehicle default')
                elif state != 1:
                    skipped[key].add(f'{map_id}: {kind} {name}, {STATES.get(state, "card refused" if state == -1 else state)}')
                    spare[key].add(map_id)
                else:
                    result[key].add(map_id)
    for k in sorted(set(skipped) - set(result), key=shown):
        print(f'  no {"locked " if k in spare else ""}lock for {shown(k)}: {sorted(skipped[k])}', flush=True)
    for k in set(spare) - set(result):
        result[k] = spare[k]
    if report:
        for map_id in sorted(maps):
            print(f'  {map_id}: {sorted(shown(k) for k, v in result.items() if map_id in v)}', flush=True)
        print(f'  no lock anywhere: {sorted(shown(k) for k in keys - set(result))}', flush=True)

    quest_keys = (keys & quest_items(db)) - set(result)
    print(f'  only a quest asks for: {sorted(shown(k) for k in quest_keys)}', flush=True)
    wanted = collector(db, items)
    print(f'Collector asks for {len(wanted)} items', flush=True)
    # keep existing entries (mod-added Collector items were merged in by hand)
    if os.path.exists(out):
        wanted |= set(load(out).get('collector') or [])
    with open(out, 'w', encoding='utf-8') as f:
        json.dump({'maps': {k: sorted(v) for k, v in sorted(result.items())},
                   'vehicleDefaults': sorted(defaults), 'questKeys': sorted(quest_keys),
                   'collector': sorted(wanted)}, f, separators=(',', ':'))
    print(f'{len(result)} keys placed by their locks, {len(keys - set(result))} with no lock, '
          f'{len(wanted)} Collector items', flush=True)


if __name__ == '__main__':
    args = [a for a in sys.argv[1:] if a != '--report']
    if not 1 <= len(args) <= 2:
        sys.exit(__doc__)
    main(args[0], args[1] if len(args) > 1 else os.path.join('files', 'statindex-data.json'), '--report' in sys.argv)
