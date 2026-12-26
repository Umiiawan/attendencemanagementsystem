"""H12.3H source promotion guard, independent of Git writes.
The original source fingerprint remains historical. The runner still validates
its full staged build context against the old base image digest and checks
its exact derived image before accepting any prior suite.
"""
from pathlib import Path
import hashlib, json, os, sys

root = Path.cwd()
here = root/'.config/h123/legacy'
checkpoint = here/'checkpoint.json'
run = root/'.config/logs/h12/h123c-local.S29mHQW6'
previous = root/'.config/logs/h12/h123c-passed-658230dd2740e5c872c97ec7a8eae2b22ff98652608aa40fc870c1b07b37f928/sprint-a.json'
build = root/'.config/logs/h12/h123h-checkpoint.xCmgbq7d/dist'
def sha(p):
    assert p.is_file() and not p.is_symlink(), p
    return hashlib.sha256(p.read_bytes()).hexdigest()
def tree(p):
    return {str(f.relative_to(p)):sha(f) for f in p.rglob('*') if f.is_file()}
def source():
    # Hash project source inputs, not data, secrets, node_modules or build caches.
    # The runtime separately verifies the exact full curated build context.
    paths = set()
    excluded = {'bin','obj','node_modules','dist','logs','backups','secrets','publish','employee_photos','attendance_snapshots','.git','.config','__pycache__'}
    extensions = {'.cs','.csproj','.resx','.tsx','.ts','.jsx','.js','.mjs','.cjs','.css','.html','.sql','.sh','.py','.ps1','.sln','.props','.targets','.png','.svg','.ico','.webp','.jpg','.jpeg','.woff','.woff2'}
    for directory in ('src','tests','tools','scripts','frontend/src','frontend/public','frontend/e2e','frontend/scripts'):
        for folder, dirs, files in os.walk(root/directory):
            dirs[:] = sorted(d for d in dirs if d.lower() not in excluded and not d.startswith('.'))
            for name in files:
                f=Path(folder)/name
                if f.suffix.lower() in extensions and not name.startswith('.'):
                    paths.add(f)
    for p in ('global.json','AttendanceSystem.sln','.config/dotnet-tools.json','frontend/index.html','frontend/package.json','frontend/package-lock.json','frontend/tsconfig.json','frontend/tsconfig.node.json','frontend/vite.config.ts','frontend/vite.config.js','frontend/postcss.config.js','frontend/tailwind.config.ts'):
        f=root/p
        if f.is_file(): paths.add(f)
    h=hashlib.sha256()
    for f in sorted(paths):
        h.update(str(f.relative_to(root)).encode()+b'\0'+sha(f).encode()+b'\n')
    return {'sha256':h.hexdigest(),'files':len(paths)}
def evidence():
    m=json.loads(previous.read_text())
    path=root/m['path']
    assert path==run/'sprint-a' and path.resolve()==path
    for f,h in m['hashes'].items(): assert sha(path/f)==h
    assert 'container_exit=0' in (path/'exit-codes.log').read_text().splitlines()
    assert 'guard_image_id='+m['image'] in (run/'image-reuse.log').read_text().splitlines()
    assert 'sprint-a PASS' in (run/'results.txt').read_text().splitlines()
    assert sum(x.startswith('PASS ') for x in (path/'browser.log').read_text().splitlines())==9
    assert 'PASS no console errors' in (path/'browser.log').read_text().splitlines()
    expected=tree(root/'frontend/dist')
    expected.update(tree(run/'guard-context/frontend/dist'))
    assert tree(build)==expected, 'Canonical verification build differs from accepted image'
    assert sha(root/'frontend/public/theme-init.js')==expected['theme-init.js']
    return {'source':source(),'original_fingerprint':(root/'.config/h123/fingerprint').read_text().strip(),
            'sprint_a_marker':sha(previous),'image':m['image'],'verified_build':expected}
mode=sys.argv[1]
actual=evidence()
if mode=='record':
    assert not checkpoint.exists()
    checkpoint.write_text(json.dumps(actual,indent=2)+'\n')
elif mode in ('verify','resume'):
    assert json.loads(checkpoint.read_text())==actual, 'Checkpoint changed; reassess source/evidence'
    if mode=='resume':
        assert sys.argv[2]==actual['image'], 'Image differs; do not reuse Sprint A result'
        target=Path(sys.argv[3])
        assert not target.exists()
        target.write_bytes(previous.read_bytes())
else: raise ValueError('Unknown checkpoint operation')
print('H12.3H: exact production build and Sprint A evidence verified')
