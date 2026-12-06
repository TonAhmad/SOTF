"""Publish a new version of an existing sotf-mods.com mod.

usage: python publish-version.py <modId> <zip> <changelog.md>

The API key is read from the SOTF_API_KEY environment variable (on Windows also from the
user's registry environment). It is never printed, logged or written anywhere.
Flow: POST /uploads -> PUT bytes to the signed URL -> POST /uploads/{id}/complete
      -> poll GET /uploads/{id} until ready -> POST /studio/mods/{modId}/versions.
"""
import hashlib, json, os, sys, time, urllib.request as U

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
            problem = e.read()[:2000].decode(errors='replace')
            if e.code == 401: sys.exit('401: the API key is invalid or revoked, ask the owner for a new one')
            sys.exit(f'{method} {path} -> {e.code}\n{problem}')
        except (U.URLError, TimeoutError) as e:
            print(f'{method} {path}: {e}, retrying')
            time.sleep(5)
    sys.exit('too many retries')


def upload(path):
    data = open(path, 'rb').read()
    slot = req('POST', '/uploads', {'purpose': 'mod_file', 'filename': os.path.basename(path), 'size': len(data),
                                    'contentType': 'application/zip', 'sha256': hashlib.sha256(data).hexdigest()})
    U.urlopen(U.Request(slot['url'], data=data, method='PUT', headers=slot['headers']), timeout=300)
    uid = slot['upload']['id']
    req('POST', f'/uploads/{uid}/complete', {})
    status, u = None, {}
    for _ in range(60):
        u = req('GET', f'/uploads/{uid}')
        status = u.get('status') or u.get('upload', {}).get('status')
        if status in ('ready', 'rejected', 'expired'): break
        time.sleep(2)
    if status != 'ready': sys.exit(f'upload {uid} {status}: {json.dumps(u)[:1500]}')
    print('upload ready', uid)
    return uid


if len(sys.argv) != 4: sys.exit(__doc__)
mod, zip_path, changelog = sys.argv[1], sys.argv[2], open(sys.argv[3], encoding='utf-8').read().strip()
uid = upload(zip_path)
v = req('POST', f'/studio/mods/{mod}/versions', {'uploadId': uid, 'changelogMd': changelog})
print('version response', json.dumps(v)[:300])
m = req('GET', f'/studio/mods/{mod}')
print('latest', m['mod'].get('latestVersion'))
