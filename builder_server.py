"""Overfield Builder v2.0 (Hybrid) — Desktop Studio Companion + Live 3D Client Bridge.

Private workspace tool (H:\\Backup\\Tools\\Builder) that:
  1. Edits H:\\Backup\\Server\\packs\\<pack> directly & browses real official tables in H:\\Backup\\Server\\data-merged
  2. Bridges live with OverfieldBuilder.dll (BepInEx 6 IL2CPP in H:\\Backup\\Tools\\Builder\\Client)
     over http://127.0.0.1:8787/api/live/* for real 3D placement, raycast coordinates, and camera teleport
  3. Validates packs via server/game/packs.py and compiles client bundles into H:\\Backup\\Server\\patch
"""
import argparse
import glob
import hashlib
import http.server
import json
import mimetypes
import os
import shutil
import socketserver
import subprocess
import sys
import threading
import time
import urllib.parse
import webbrowser
import zlib
from datetime import datetime

BUILDER_DIR = os.path.dirname(os.path.abspath(__file__))
UI_DIR = os.path.join(BUILDER_DIR, 'ui')
CLIENT_DIR = os.path.join(BUILDER_DIR, 'Client')
SERVER_DIR = r'H:\Backup\Server'
REPO_DIR = r'H:\Backup\rozefield_git' if os.path.isdir(r'H:\Backup\rozefield_git') else r'H:\Backup\Tools\Rozefield_repo'
PACKS_DIR = os.path.join(SERVER_DIR, 'packs')
DATA_DIR = os.path.join(SERVER_DIR, 'data-merged')
PATCH_DIR = os.path.join(SERVER_DIR, 'patch')
TEMPLATE_DIR = os.path.join(PACKS_DIR, '_templates', 'my_story')

if SERVER_DIR not in sys.path:
    sys.path.insert(0, SERVER_DIR)
if REPO_DIR not in sys.path:
    sys.path.insert(1, REPO_DIR)

CATEGORIES = ('story', 'quests', 'npcs', 'dialogue', 'areas', 'systems', 'tables')
SCENE_NAMES = {
    9999: 'Rota Plaza',
    1: 'Garden Realm (Day)',
    2: 'Behaim Realm (Regular)',
    3: 'Garden Realm (Night)',
    4: 'Behaim Realm (Reverse)',
    5: 'Cake Realm (Day)',
    6: 'Cake Realm (Night — Dev)',
    1001: 'Crystal Ball',
    1002: 'Hot Pot',
    1003: 'Orison School',
}

_catalog_lock = threading.Lock()
_catalog_cache = None
_official_cache = None

# ---- Live 3D Builder Client Bridge State
_live_lock = threading.Lock()
_live_state = {
    'last_seen': 0.0,
    'scene_id': 0,
    'scene_name': '',
    'pos': {'x': 0, 'y': 0, 'z': 0},
    'rot': 0,
    'freecam': False,
    'active_pack': '',
    'active_area': '',
    'pending_cmds': [],   # commands queued from Desktop Studio -> 3D Client
    'recent_events': [],  # recent placements from 3D Client -> Desktop Studio
}


def _load_json(path):
    try:
        with open(path, 'r', encoding='utf-8') as f:
            return json.load(f)
    except Exception:
        return None


def _save_json(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    tmp = path + '.tmp'
    with open(tmp, 'w', encoding='utf-8') as f:
        json.dump(data, f, indent=2, ensure_ascii=False)
    os.replace(tmp, path)


def get_official_summary():
    """Real counts & browseable rows from H:\\Backup\\Server\\data-merged (so official never shows 0)."""
    global _official_cache
    with _catalog_lock:
        if _official_cache is not None:
            return _official_cache
        str_en = _load_json(os.path.join(DATA_DIR, 'string_english.json')) or {}

        def smap(sheet, col=0):
            m = {}
            for r in (str_en.get(sheet) or {}).get('datas', []):
                tx = r.get('Text') or []
                if r.get('ID') is not None and len(tx) > col and tx[col]:
                    m[int(r['ID'])] = str(tx[col])
            return m

        story_raw = _load_json(os.path.join(DATA_DIR, 'story.json')) or {}
        quest_raw = _load_json(os.path.join(DATA_DIR, 'quest.json')) or {}
        dlg_raw = _load_json(os.path.join(DATA_DIR, 'dialog.json')) or {}
        npc_raw = _load_json(os.path.join(DATA_DIR, 'npc.json')) or {}
        dung_raw = _load_json(os.path.join(DATA_DIR, 'dungeon.json')) or {}
        scene_raw = _load_json(os.path.join(DATA_DIR, 'scene.json')) or {}

        s_names = smap('StringStory', 0)
        q_names = smap('StringQuestText', 0)
        n_names = smap('StringNpc', 0)
        d_names = smap('StringDungeon', 0)

        chapters = [
            {'id': int(r['ID']), 'name': s_names.get(int(r['ID']), f"Chapter {r['ID']}"), 'stories': len(r.get('StoryList') or []), 'raw': r}
            for r in (story_raw.get('StoryChapter') or {}).get('datas', []) if r.get('ID') is not None
        ]
        quests = [
            {'id': int(r['ID']), 'name': q_names.get(int(r['ID']), f"Quest {r['ID']}"), 'type': r.get('NewType', 0), 'raw': r}
            for r in (quest_raw.get('Quest') or {}).get('datas', []) if r.get('ID') is not None
        ]
        dialogues = [
            {'id': int(r['ID']), 'name': r.get('AssetFullName') or f"Dialog {r['ID']}", 'raw': r}
            for r in (dlg_raw.get('Dialog') or {}).get('datas', []) if r.get('ID') is not None
        ]
        npcs = [
            {'id': int(r['ID']), 'name': n_names.get(int(r['ID']), f"NPC {r['ID']}"), 'funcs': len(r.get('Funcs') or []), 'raw': r}
            for r in (npc_raw.get('Info') or {}).get('datas', []) if r.get('ID') is not None
        ]
        dungeons = [
            {'id': int(r['ID']), 'name': d_names.get(int(r['ID']), f"Dungeon {r['ID']}"), 'scene': r.get('SceneID', 0), 'raw': r}
            for r in (dung_raw.get('Dungeon') or dung_raw.get('DungeonInfo') or {}).get('datas', []) if r.get('ID') is not None
        ]
        scenes = [
            {'id': int(r['ID']), 'name': SCENE_NAMES.get(int(r['ID']), f"Scene {r['ID']}"), 'raw': r}
            for r in (scene_raw.get('Scene') or scene_raw.get('SceneInfo') or {}).get('datas', []) if r.get('ID') is not None
        ]

        _official_cache = {
            'counts': {
                'story': len(chapters),
                'quests': len(quests),
                'dialogue': len(dialogues),
                'npcs': len(npcs),
                'dungeons': len(dungeons),
                'areas': len(scenes),
            },
            'story': chapters,
            'quests': quests,
            'dialogue': dialogues,
            'npcs': npcs,
            'dungeons': dungeons,
            'areas': scenes,
        }
        return _official_cache


def get_catalog():
    global _catalog_cache
    with _catalog_lock:
        if _catalog_cache is not None:
            return _catalog_cache
        cat = {'items': [], 'monsters': [], 'npcs': [], 'scenes': [], 'quests': [], 'shops': [], 'dungeons': []}
        str_en = _load_json(os.path.join(DATA_DIR, 'string_english.json')) or {}

        def smap(sheet, col=0):
            m = {}
            for r in (str_en.get(sheet) or {}).get('datas', []):
                tx = r.get('Text') or []
                if r.get('ID') is not None and len(tx) > col and tx[col]:
                    m[int(r['ID'])] = str(tx[col])
            return m

        for sid, sname in SCENE_NAMES.items():
            cat['scenes'].append({'id': sid, 'name': sname})

        it_names = smap('StringItemText', 0)
        for r in ((_load_json(os.path.join(DATA_DIR, 'item.json')) or {}).get('Item') or {}).get('datas', []):
            if r.get('ID') is not None:
                nid = int(r['ID'])
                cat['items'].append({'id': nid, 'name': it_names.get(nid, f'Item {nid}'), 'tag': r.get('ItemTag') or 0})

        m_names = smap('StringCharacterName', 0)
        for r in ((_load_json(os.path.join(DATA_DIR, 'monster.json')) or {}).get('MonsterCharacterData') or {}).get('datas', []):
            if r.get('ID') is not None:
                nid = int(r['ID'])
                cat['monsters'].append({'id': nid, 'name': m_names.get(nid) or m_names.get(r.get('Name', 0)) or f'Monster {nid}'})

        n_names = smap('StringNpc', 0)
        for r in ((_load_json(os.path.join(DATA_DIR, 'npc.json')) or {}).get('Info') or {}).get('datas', []):
            if r.get('ID') is not None:
                nid = int(r['ID'])
                cat['npcs'].append({'id': nid, 'name': n_names.get(nid, f'NPC {nid}')})

        q_names = smap('StringQuestText', 0)
        for r in ((_load_json(os.path.join(DATA_DIR, 'quest.json')) or {}).get('Quest') or {}).get('datas', []):
            if r.get('ID') is not None:
                nid = int(r['ID'])
                cat['quests'].append({'id': nid, 'name': q_names.get(nid, f'Quest {nid}')})

        sh_names = smap('StringShop', 0)
        sh_raw = _load_json(os.path.join(DATA_DIR, 'shop.json')) or {}
        for r in (sh_raw.get('Shop') or sh_raw.get('Grid') or {}).get('datas', []):
            if r.get('ID') is not None:
                nid = int(r['ID'])
                cat['shops'].append({'id': nid, 'name': sh_names.get(nid, f'Shop {nid}')})

        d_names = smap('StringDungeon', 0)
        dg_raw = _load_json(os.path.join(DATA_DIR, 'dungeon.json')) or {}
        for r in (dg_raw.get('Dungeon') or dg_raw.get('DungeonInfo') or {}).get('datas', []):
            if r.get('ID') is not None:
                nid = int(r['ID'])
                cat['dungeons'].append({'id': nid, 'name': d_names.get(nid, f'Dungeon {nid}')})

        _catalog_cache = cat
        return cat


def _safe_name(name):
    return ''.join(c for c in (name or '') if c.isalnum() or c in ('_', '-')).strip('_-')


def _pack_path(name):
    s = _safe_name(name)
    if not s:
        raise ValueError('Invalid pack name')
    return os.path.join(PACKS_DIR, s)


def list_packs():
    os.makedirs(PACKS_DIR, exist_ok=True)
    off = get_official_summary()['counts']
    out = []
    for d in sorted(glob.glob(os.path.join(PACKS_DIR, '*', ''))):
        folder = os.path.basename(d.rstrip('/\\'))
        if folder.startswith(('_', '.')):
            continue
        meta = _load_json(os.path.join(d, 'pack.json')) or {'name': folder, 'version': '1.0', 'enabled': True, 'order': 100}
        counts = {cat: len(glob.glob(os.path.join(d, cat, '*.json'))) for cat in CATEGORIES}
        if folder == 'official':
            for k, v in off.items():
                counts[k] = v
        out.append({'folder': folder, 'meta': meta, 'counts': counts, 'readonly': folder == 'official'})
    out.sort(key=lambda x: (x['folder'] != 'official', x['meta'].get('order', 100), x['folder']))
    return out


def load_pack(name):
    pdir = _pack_path(name)
    if not os.path.isdir(pdir):
        raise FileNotFoundError(f'Pack not found: {name}')
    meta = _load_json(os.path.join(pdir, 'pack.json')) or {
        'name': name, 'version': '1.0', 'author': '', 'order': 100, 'enabled': True, 'game_version': '1.1.0', 'override': False
    }
    files = {}
    for cat in CATEGORIES:
        files[cat] = {}
        for fp in sorted(glob.glob(os.path.join(pdir, cat, '*.json'))):
            files[cat][os.path.basename(fp)] = _load_json(fp)
    res = {'folder': os.path.basename(pdir), 'meta': meta, 'files': files, 'readonly': name == 'official'}
    if name == 'official':
        res['official_counts'] = get_official_summary()['counts']
    return res


def create_pack(folder, display_name, author, copy_template=True):
    s = _safe_name(folder)
    if not s or s == 'official':
        raise ValueError('Pack folder must be alphanumeric/underscore and not "official"')
    pdir = os.path.join(PACKS_DIR, s)
    if os.path.exists(pdir):
        raise FileExistsError(f'Pack "{s}" already exists')
    if copy_template and os.path.isdir(TEMPLATE_DIR):
        shutil.copytree(TEMPLATE_DIR, pdir)
    else:
        for cat in CATEGORIES:
            os.makedirs(os.path.join(pdir, cat), exist_ok=True)
    meta = {
        'name': display_name or s,
        'version': '1.0',
        'author': author or 'RozenCrimsonvale',
        'order': 100,
        'enabled': True,
        'game_version': '1.1.0',
        'override': False,
    }
    _save_json(os.path.join(pdir, 'pack.json'), meta)
    return load_pack(s)


def validate_packs(target_pack=None):
    from game import packs as P
    st = P.reload()
    problems = list(st.get('problems', []))
    warnings = []
    summary = [{'pack': n, 'version': v, 'rows': c} for n, v, c in st.get('packs', [])]
    tables = {f'{tf}.{sheet}': len(items) for (tf, sheet), items in st.get('rows', {}).items()}
    return {
        'ok': len(problems) == 0,
        'packs': summary,
        'tables': tables,
        'problems': problems,
        'warnings': warnings,
        'areas_count': len(st.get('areas', {})),
        'dialogues_count': len(st.get('dialogues', {})),
    }


def build_client_patch(version_tag=''):
    logs = []
    if not os.path.isdir(PATCH_DIR):
        return {'ok': False, 'logs': [f'Patch directory not found: {PATCH_DIR}']}

    from game import packs as P
    import UnityPy
    from google.protobuf import json_format, message_factory
    from ofproto import pool
    from devtools import yoo

    st = P.reload()
    if st.get('problems'):
        return {'ok': False, 'logs': ['Pack validation failed:'] + st['problems']}

    rows_by_table = {}
    for (tf, sheet), items in st.get('rows', {}).items():
        rows_by_table.setdefault(tf, {})[sheet] = items
    logs.append(f'Loaded {len(st["packs"])} pack(s), {len(rows_by_table)} table file(s) with pack overrides.')

    ver_files = sorted(glob.glob(os.path.join(PATCH_DIR, 'DefaultPackage_*.version')))
    if not ver_files:
        return {'ok': False, 'logs': logs + [f'No DefaultPackage_*.version found in {PATCH_DIR}']}
    cur_ver = open(ver_files[-1], 'r', encoding='utf-8').read().strip()
    man_path = os.path.join(PATCH_DIR, f'DefaultPackage_{cur_ver}.bytes')
    m = yoo.read_manifest(open(man_path, 'rb').read())
    pb_bundle = next((b for b in m['bundles'] if 'pbstaticconfigure' in b['name'].lower()), None)
    if not pb_bundle:
        return {'ok': False, 'logs': logs + ['pbstaticconfigure bundle not found in manifest!']}

    bfile = os.path.join(PATCH_DIR, pb_bundle['file_name'])
    bak_path = bfile + '.pre_builder.bak'
    if not os.path.exists(bak_path):
        shutil.copy2(bfile, bak_path)
        logs.append(f'Created safety backup: {os.path.basename(bak_path)}')

    env = UnityPy.load(bfile)
    patched_tables = []
    for obj in env.objects:
        if obj.type.name != 'TextAsset':
            continue
        t = obj.read()
        stem = os.path.splitext(t.m_Name)[0].lower()
        if stem not in rows_by_table:
            continue
        cls = None
        for cname in (f'pb.{stem.title().replace("_", "")}Configure', 'pb.StringConfigure' if stem.startswith('string_') else '', f'pb.{stem.capitalize()}Configure'):
            if not cname:
                continue
            try:
                cls = message_factory.GetMessageClass(pool.FindMessageTypeByName(cname))
                break
            except KeyError:
                continue
        if cls is None:
            continue
        msg = cls()
        msg.ParseFromString(t.m_Script.encode('utf-8', 'surrogateescape'))
        g = json_format.MessageToDict(msg, preserving_proto_field_name=True)
        P.apply(stem, g)
        msg2 = cls()
        json_format.ParseDict(g, msg2, ignore_unknown_fields=True)
        t.m_Script = msg2.SerializeToString().decode('utf-8', 'surrogateescape')
        t.save()
        patched_tables.append(f'{stem}.bytes (+{sum(len(v) for v in rows_by_table[stem].values())} rows)')

    if not patched_tables:
        logs.append('No pack table rows needed client bundle patching.')
        return {'ok': True, 'version': cur_ver, 'patched': [], 'logs': logs}

    out_bytes = env.file.save(packer='lz4')
    new_ver = version_tag.strip() or datetime.now().strftime('%Y-%m-%d-%H-%M-%S-rz-builder')
    new_hash = hashlib.md5(out_bytes).hexdigest()
    new_crc = f'{zlib.crc32(out_bytes) & 0xffffffff:08x}'
    new_fname = f'{new_hash}.bundle'
    with open(os.path.join(PATCH_DIR, new_fname), 'wb') as f:
        f.write(out_bytes)
    pb_bundle.update({'file_hash': new_hash, 'file_crc': new_crc, 'file_size': len(out_bytes), 'file_name': new_fname})
    m['version'] = new_ver
    man_bytes = yoo.write_manifest(m)
    with open(os.path.join(PATCH_DIR, f'DefaultPackage_{new_ver}.bytes'), 'wb') as f:
        f.write(man_bytes)
    with open(os.path.join(PATCH_DIR, f'DefaultPackage_{new_ver}.hash'), 'w', encoding='utf-8') as f:
        f.write(hashlib.md5(man_bytes).hexdigest())
    for vf in ('DefaultPackage.version', f'DefaultPackage_{new_ver}.version'):
        with open(os.path.join(PATCH_DIR, vf), 'w', encoding='utf-8') as f:
            f.write(new_ver)
    logs.append('Patched tables: ' + ', '.join(patched_tables))
    logs.append(f'Built new YooAsset manifest version: {new_ver} ({len(out_bytes):,} bytes)')
    return {'ok': True, 'version': new_ver, 'patched': patched_tables, 'logs': logs}


def launch_3d_client():
    exe = os.path.join(CLIENT_DIR, 'launcher.exe')
    if not os.path.isfile(exe):
        return {'ok': False, 'error': f'3D Builder Client not initialized at {exe}'}
    subprocess.Popen([exe], cwd=CLIENT_DIR)
    return {'ok': True, 'exe': exe}


def handle_live_place(body):
    """Receive a 3D placement from OverfieldBuilder.dll and write it directly into the active pack's area JSON."""
    kind = body.get('kind', 'npc')  # npc | spawn | chest | trigger | entry | dungeon_start
    pos = body.get('pos') or {'x': 0, 'y': 0, 'z': 0}
    rot = int(body.get('rot', 0))
    scene_id = int(body.get('scene_id', 1) or 1)
    target_id = int(body.get('target_id', 90001) or 90001)

    with _live_lock:
        pack_name = _live_state.get('active_pack') or ''
        area_fn = _live_state.get('active_area') or ''

    # Pick or auto-create a writable custom pack if none selected or official is active
    if not pack_name or pack_name == 'official':
        custom = [p['folder'] for p in list_packs() if not p['readonly']]
        if custom:
            pack_name = custom[0]
        else:
            create_pack('my_builder_pack', 'My Builder Pack', 'RozenCrimsonvale', True)
            pack_name = 'my_builder_pack'

    pdir = _pack_path(pack_name)
    areas_dir = os.path.join(pdir, 'areas')
    os.makedirs(areas_dir, exist_ok=True)
    if not area_fn:
        area_fn = f'scene_{scene_id}.json'
    apath = os.path.join(areas_dir, area_fn)
    area = _load_json(apath) or {
        'id': area_fn.replace('.json', ''), 'map': scene_id,
        'name': {'en': SCENE_NAMES.get(scene_id, f'Scene {scene_id}')},
        'npcs': [], 'spawns': [], 'chests': [], 'triggers': [], 'entry': dict(pos)
    }

    if kind == 'npc':
        area.setdefault('npcs', []).append({'npc': target_id, 'pos': pos, 'rot': rot})
    elif kind == 'spawn':
        area.setdefault('spawns', []).append({'monster': target_id, 'pos': pos, 'count': int(body.get('count', 3)), 'respawn_sec': 60})
    elif kind == 'chest':
        area.setdefault('chests', []).append({'box': target_id, 'pos': pos, 'reward': 0})
    elif kind == 'trigger':
        t_list = area.setdefault('triggers', [])
        t_list.append({'id': f'trig_{len(t_list)+1}', 'pos': pos, 'radius': int(body.get('radius', 250)), 'on_enter': {'quest_step': target_id}})
    elif kind == 'entry':
        area['entry'] = pos

    _save_json(apath, area)
    ev = {'ts': datetime.now().strftime('%H:%M:%S'), 'pack': pack_name, 'area': area_fn, 'kind': kind, 'target_id': target_id, 'pos': pos}
    with _live_lock:
        _live_state['active_pack'] = pack_name
        _live_state['active_area'] = area_fn
        _live_state['recent_events'] = ([ev] + _live_state['recent_events'])[:20]
    return {'ok': True, 'saved': f'{pack_name}/areas/{area_fn}', 'event': ev}


class BuilderHandler(http.server.BaseHTTPRequestHandler):
    def log_message(self, fmt, *args):
        pass

    def _send_json(self, obj, code=200):
        raw = json.dumps(obj, ensure_ascii=False).encode('utf-8')
        self.send_response(code)
        self.send_header('Content-Type', 'application/json; charset=utf-8')
        self.send_header('Content-Length', str(len(raw)))
        self.send_header('Cache-Control', 'no-store')
        self.end_headers()
        self.wfile.write(raw)

    def _read_json(self):
        n = int(self.headers.get('Content-Length', '0') or '0')
        return json.loads(self.rfile.read(n).decode('utf-8')) if n > 0 else {}

    def do_GET(self):
        parsed = urllib.parse.urlparse(self.path)
        path, qs = parsed.path, urllib.parse.parse_qs(parsed.query)

        if path == '/api/packs':
            return self._send_json({
                'packs': list_packs(), 'packs_dir': PACKS_DIR, 'patch_dir': PATCH_DIR,
                'client_ready': os.path.isfile(os.path.join(CLIENT_DIR, 'launcher.exe')),
            })

        if path.startswith('/api/official/'):
            cat = path[len('/api/official/'):].strip('/')
            q = (qs.get('q') or [''])[0].strip().lower()
            off = get_official_summary()
            rows = off.get(cat, [])
            if q:
                rows = [r for r in rows if q in str(r['id']) or q in str(r.get('name', '')).lower()]
            return self._send_json({'category': cat, 'total': len(off.get(cat, [])), 'results': rows[:120]})

        if path == '/api/live/status':
            with _live_lock:
                connected = (time.time() - _live_state['last_seen']) < 6.0
                return self._send_json({
                    'connected': connected,
                    'scene_id': _live_state['scene_id'],
                    'scene_name': _live_state['scene_name'],
                    'pos': _live_state['pos'],
                    'rot': _live_state['rot'],
                    'freecam': _live_state['freecam'],
                    'active_pack': _live_state['active_pack'],
                    'active_area': _live_state['active_area'],
                    'recent_events': _live_state['recent_events'][:8],
                })

        if path == '/api/live/commands':
            with _live_lock:
                cmds = list(_live_state['pending_cmds'])
                _live_state['pending_cmds'].clear()
            return self._send_json({'commands': cmds})

        if path.startswith('/api/pack/'):
            name = urllib.parse.unquote(path[len('/api/pack/'):]).strip('/')
            try:
                return self._send_json(load_pack(name))
            except Exception as e:
                return self._send_json({'error': str(e)}, 404)

        if path == '/api/catalog':
            kind = (qs.get('kind') or ['items'])[0]
            q = (qs.get('q') or [''])[0].strip().lower()
            cat = get_catalog().get(kind, [])
            res = [x for x in cat if q in str(x['id']) or q in x['name'].lower()][:60] if q else cat[:60]
            return self._send_json({'kind': kind, 'total': len(cat), 'results': res})

        rel = 'index.html' if path in ('/', '') else path.lstrip('/')
        fpath = os.path.normpath(os.path.join(UI_DIR, rel))
        if not fpath.startswith(UI_DIR) or not os.path.isfile(fpath):
            self.send_error(404)
            return
        ctype = mimetypes.guess_type(fpath)[0] or 'application/octet-stream'
        raw = open(fpath, 'rb').read()
        self.send_response(200)
        self.send_header('Content-Type', ctype + ('; charset=utf-8' if ctype.startswith('text/') or 'javascript' in ctype else ''))
        self.send_header('Content-Length', str(len(raw)))
        self.end_headers()
        self.wfile.write(raw)

    def do_POST(self):
        parsed = urllib.parse.urlparse(self.path)
        path = parsed.path
        try:
            body = self._read_json()
        except Exception as e:
            return self._send_json({'error': f'Invalid JSON: {e}'}, 400)

        try:
            if path == '/api/packs/create':
                return self._send_json(create_pack(body.get('folder'), body.get('name'), body.get('author'), body.get('copy_template', True)))
            if path == '/api/patch/build':
                return self._send_json(build_client_patch(body.get('version', '')))
            if path == '/api/live/launch':
                return self._send_json(launch_3d_client())
            if path == '/api/live/heartbeat':
                with _live_lock:
                    _live_state['last_seen'] = time.time()
                    _live_state['scene_id'] = int(body.get('scene_id', 0) or 0)
                    _live_state['scene_name'] = body.get('scene_name') or SCENE_NAMES.get(_live_state['scene_id'], '')
                    _live_state['pos'] = body.get('pos') or _live_state['pos']
                    _live_state['rot'] = int(body.get('rot', 0) or 0)
                    _live_state['freecam'] = bool(body.get('freecam', False))
                    cmds = list(_live_state['pending_cmds'])
                    _live_state['pending_cmds'].clear()
                return self._send_json({'ok': True, 'commands': cmds, 'active_pack': _live_state['active_pack']})
            if path == '/api/live/context':
                with _live_lock:
                    if 'pack' in body:
                        _live_state['active_pack'] = body['pack']
                    if 'area' in body:
                        _live_state['active_area'] = body['area']
                return self._send_json({'ok': True})
            if path == '/api/live/place':
                return self._send_json(handle_live_place(body))
            if path == '/api/live/teleport':
                with _live_lock:
                    _live_state['pending_cmds'].append({'cmd': 'teleport', 'pos': body.get('pos')})
                return self._send_json({'ok': True})
            if path == '/api/live/spawn_prefab':
                with _live_lock:
                    _live_state['pending_cmds'].append({'cmd': 'spawn_prefab', 'asset': body.get('asset', '')})
                return self._send_json({'ok': True})
            if path == '/api/official/clone':
                cat = body.get('category', '')
                rid = int(body.get('id', 0) or 0)
                target_pack = body.get('pack', '')
                if not target_pack or target_pack == 'official':
                    custom = [p['folder'] for p in list_packs() if not p['readonly']]
                    if custom:
                        target_pack = custom[0]
                    else:
                        create_pack('my_builder_pack', 'My Builder Pack', 'RozenCrimsonvale', True)
                        target_pack = 'my_builder_pack'
                off = get_official_summary()
                row = next((r for r in off.get(cat, []) if r['id'] == rid), None)
                if not row:
                    return self._send_json({'error': f'Official {cat} #{rid} not found'}, 404)
                pdir = _pack_path(target_pack)
                raw = dict(row['raw'])
                raw['_override'] = True
                raw['override'] = True
                if cat == 'dungeons':
                    tpath = os.path.join(pdir, 'tables', 'dungeon.json')
                    tbl = _load_json(tpath) or {'Dungeon': []}
                    tbl['Dungeon'] = [x for x in tbl.get('Dungeon', []) if x.get('ID') != rid] + [raw]
                    _save_json(tpath, tbl)
                    saved_rel = f'{target_pack}/tables/dungeon.json'
                else:
                    sheet_map = {'story': ('story', 'StoryChapter'), 'quests': ('quest', 'Quest'), 'dialogue': ('dialog', 'Dialog'), 'npcs': ('npc', 'Info'), 'areas': ('scene', 'Scene')}
                    tf, sheet = sheet_map.get(cat, (cat, cat.title()))
                    tpath = os.path.join(pdir, 'tables', f'{tf}.json')
                    tbl = _load_json(tpath) or {sheet: []}
                    tbl[sheet] = [x for x in tbl.get(sheet, []) if x.get('ID') != rid] + [raw]
                    _save_json(tpath, tbl)
                    saved_rel = f'{target_pack}/tables/{tf}.json'
                return self._send_json({'ok': True, 'pack': target_pack, 'saved': saved_rel})

            if path.startswith('/api/pack/'):
                parts = [urllib.parse.unquote(x) for x in path[len('/api/pack/'):].strip('/').split('/')]
                pname, action = parts[0], (parts[1] if len(parts) > 1 else '')
                if action == 'validate':
                    return self._send_json(validate_packs(pname))
                if action == 'save':
                    if pname == 'official':
                        return self._send_json({'error': 'official pack is read-only — create a custom pack to override'}, 403)
                    pdir = _pack_path(pname)
                    cat, fn, data = body.get('category'), body.get('filename'), body.get('data')
                    if cat == 'meta':
                        _save_json(os.path.join(pdir, 'pack.json'), data)
                    elif cat in CATEGORIES and fn:
                        safe_fn = os.path.basename(fn)
                        if not safe_fn.endswith('.json'):
                            safe_fn += '.json'
                        _save_json(os.path.join(pdir, cat, safe_fn), data)
                    else:
                        return self._send_json({'error': 'Invalid category or filename'}, 400)
                    return self._send_json({'ok': True})
                if action == 'delete':
                    if pname == 'official':
                        return self._send_json({'error': 'official pack is read-only'}, 403)
                    pdir = _pack_path(pname)
                    cat, fn = body.get('category'), os.path.basename(body.get('filename', ''))
                    if cat in CATEGORIES and fn:
                        fp = os.path.join(pdir, cat, fn)
                        if os.path.isfile(fp):
                            os.remove(fp)
                        return self._send_json({'ok': True})
                    return self._send_json({'error': 'Invalid delete target'}, 400)
        except Exception as e:
            return self._send_json({'error': str(e)}, 500)

        self.send_error(404)


class ThreadingHTTPServer(socketserver.ThreadingMixIn, http.server.HTTPServer):
    daemon_threads = True


def launch_app_window(url):
    for ep in (r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe', r'C:\Program Files\Microsoft\Edge\Application\msedge.exe'):
        if os.path.isfile(ep):
            subprocess.Popen([ep, f'--app={url}', '--window-size=1480,920'])
            return
    webbrowser.open(url)


def main():
    ap = argparse.ArgumentParser(description='Overfield Builder v2.0 (Hybrid)')
    ap.add_argument('--port', type=int, default=8787)
    ap.add_argument('--no-open', action='store_true')
    args = ap.parse_args()
    url = f'http://127.0.0.1:{args.port}'
    srv = ThreadingHTTPServer(('127.0.0.1', args.port), BuilderHandler)
    print(f'[Overfield Builder v2.0 Hybrid] Running at {url}')
    if not args.no_open:
        threading.Timer(0.4, lambda: launch_app_window(url)).start()
    try:
        srv.serve_forever()
    except KeyboardInterrupt:
        pass


if __name__ == '__main__':
    main()
