import pathlib,hashlib
root=pathlib.Path.cwd(); paths=set()
for p in ('frontend/src','frontend/public','frontend/e2e','tests/h12-harness/browser'):
    for f in (root/p).rglob('*'):
        if f.is_file() and not f.is_symlink() and not any(x in ('__pycache__','node_modules','dist','bin','obj') for x in f.relative_to(root).parts): paths.add(f)
for p in ('frontend/index.html','frontend/package.json','frontend/package-lock.json','frontend/vite.config.ts','frontend/tsconfig.json','frontend/node_modules/playwright-core/package.json','installer/AttendanceSystem.iss','installer/build-installer.ps1','installer/windows/Install-AttendanceSystem.ps1','.config/h127a/fingerprint.json'):
    f=root/p
    if f.is_file(): paths.add(f)
h=hashlib.sha256()
for f in sorted(paths):h.update(str(f.relative_to(root)).encode()+b'\0'+hashlib.sha256(f.read_bytes()).digest())
print(h.hexdigest())
