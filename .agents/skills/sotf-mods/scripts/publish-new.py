"""Create a NEW sotf-mods.com listing (first release, thumbnail and gallery).

usage: python publish-new.py <listing.json>            create the draft and print the preflight
       python publish-new.py <listing.json> --submit   create the draft and submit it
       python publish-new.py submit <draftId>          submit a draft you already checked

listing.json (paths relative to the json file, see listing.example.json):
  zip, readme, changelog, version, slug, name, short, category, tags,
  multiplayerRole, dedicatedServer, images: [[path, alt], ...]   (the first image is the thumbnail)

The API key is read from the SOTF_API_KEY environment variable (on Windows also from the
user's registry environment). It is never printed, logged or written anywhere.
"""
import hashlib, json, os, re, sys, time, urllib.request as U

B = 'https://sotf-mods.com/api/v2'
K = os.environ.get('SOTF_API_KEY')
if not K and os.name == 'nt':
    import winreg
    try: K = winreg.QueryValueEx(winreg.OpenKey(winreg.HKEY_CURRENT_USER, 'Environment'), 'SOTF_API_KEY')[0]
    except OSError: pass
K or sys.exit('SOTF_API_KEY is not set')


def req(method, path, body=None):
    r = U.Request(B + path, method=method, data=json.dumps(body).encode() if body is not None else None,
                  headers={'Authorization': 'Bearer ' + K, 'Content-Type': 'application/json', 'User-Agent': 'mod-publisher'})
    for _ in range(5):
        try:
            return json.load(U.urlopen(r, timeout=60))
        except U.HTTPError as e:
            if e.code == 429:
                wait = int(e.headers.get('Retry-After', '10'))
                print(f'{method} {path}: 429, waiting {wait}s', flush=True)
                time.sleep(wait)
                continue
            if e.code == 401: sys.exit('401: the API key is invalid or revoked, ask the owner for a new one')
            sys.exit(f'{method} {path} -> {e.code}\n{e.read()[:2000].decode(errors="replace")}')
    sys.exit('too many 429s')


def upload(path, purpose, ctype):
    data = open(path, 'rb').read()
    slot = req('POST', '/uploads', {'purpose': purpose, 'filename': os.path.basename(path), 'size': len(data),
                                    'contentType': ctype, 'sha256': hashlib.sha256(data).hexdigest()})
    U.urlopen(U.Request(slot['url'], data=data, method='PUT', headers=slot['headers']), timeout=300)
    uid = slot['upload']['id']
    req('POST', f'/uploads/{uid}/complete', {})
    status, u = None, {}
    for _ in range(60):
        u = req('GET', f'/uploads/{uid}')
        status = u.get('status') or u.get('upload', {}).get('status')
        if status in ('ready', 'rejected', 'expired'): break
        time.sleep(2)
    if status != 'ready': sys.exit(f'upload {path} {status}: {json.dumps(u)[:1500]}')
    print('uploaded', os.path.basename(path))
    return uid


if len(sys.argv) < 2: sys.exit(__doc__)
if sys.argv[1] == 'submit':
    sys.exit('submitted ' + json.dumps(req('POST', f'/drafts/{sys.argv[2]}/submit', {}))[:400])
cfg = json.load(open(sys.argv[1], encoding='utf-8'))
base = os.path.dirname(os.path.abspath(sys.argv[1]))
P = lambda p: p if os.path.isabs(p) else os.path.join(base, p)
readme = open(P(cfg['readme']), encoding='utf-8').read()
readme = re.sub(r'^# .*\n+', '', readme)
readme = re.sub(r'^!\[[^\]]*\]\([^)]*\)\n?', '', readme, flags=re.M)
readme = re.sub(r'\n{3,}', '\n\n', readme).strip()
images = [(upload(P(p), 'image', 'image/png'), alt) for p, alt in cfg['images']]
data = {
    'game': 'sotf', 'modLoader': 'redloader', 'fileUploadId': upload(P(cfg['zip']), 'mod_file', 'application/zip'),
    'slug': cfg['slug'], 'name': cfg['name'], 'shortDescription': cfg['short'], 'descriptionMd': readme,
    'categorySlug': cfg['category'], 'tagSlugs': cfg['tags'], 'license': cfg.get('license', 'mit'), 'platform': 'Universal',
    'multiplayerRole': cfg.get('multiplayerRole'), 'dedicatedServer': cfg.get('dedicatedServer'), 'nsfw': False,
    'thumbnail': {'uploadId': images[0][0]}, 'gallery': [{'uploadId': u, 'alt': a} for u, a in images],
    'version': {'version': cfg['version'], 'channel': 'release', 'changelogMd': open(P(cfg['changelog']), encoding='utf-8').read().strip(), 'notifyFollowers': True},
}
draft = req('POST', '/drafts', {'kind': 'mod', 'data': data})
did = draft.get('id') or draft.get('draft', {}).get('id')
print('draft', did)
full = req('GET', f'/drafts/{did}')
d = full.get('draft', full)
for p in d.get('preflight') or []: print('preflight', json.dumps(p)[:300])
if '--submit' in sys.argv:
    print('submitted', json.dumps(req('POST', f'/drafts/{did}/submit', {}))[:400])
