"""Curate build context and adapt only environment/process/network bindings."""
import pathlib, shutil, sys
root=pathlib.Path.cwd()
out=pathlib.Path(sys.argv[1])
legacy=root/'.config/h123/legacy'
suites=['sprint-a','sprint-c','sprint-d','phase6','h074-regression','h074-worker-attendance','h09-discovery','h09-auth','h09-fingerprinting','h09-incomplete','h09-verified','h094-dahua']
def copy(src,dst):
    assert src.is_file() and not src.is_symlink(),str(src)
    dst.parent.mkdir(parents=True,exist_ok=True)
    shutil.copy2(src,dst)
def replace(s,old,new):
    if s.count(old)!=1: raise ValueError('unexpected legacy contract: '+old[:90])
    return s.replace(old,new)
for dirname in ['src','tools']:
    for f in (root/dirname).rglob('*'):
        if not f.is_file() or f.is_symlink() or any(x.lower() in {'bin','obj','secrets','logs','employee_photos','attendance_snapshots','backups','publish'} for x in f.relative_to(root).parts): continue
        if f.suffix in {'.cs','.csproj','.resx'} or f==root/'src/Images/Logo.png':
            copy(f,out/'source'/f.relative_to(root))
copy(root/'global.json',out/'source/global.json')
for f in ('Dockerfile','runtime.sh','seed.py'): copy(legacy/f,out/f)
copy(root/'scripts/fixture_zkteco_server.py',out/'fixture_zkteco_server.py')
# Existing frontend production build and installed Playwright Core package; no live config, screenshots, or data.
shutil.copytree(root/'frontend/dist',out/'frontend/dist')
shutil.copytree(root/'frontend/node_modules/playwright-core',out/'frontend/node_modules/playwright-core',ignore=shutil.ignore_patterns('.local-browsers'))
for f in ('test-env.mjs','redact.mjs'): copy(root/'frontend/e2e'/f,out/'frontend/e2e'/f)
for suite in suites:
    s=(root/'frontend/e2e'/f'{suite}.mjs').read_text()
    s=replace(s,"channel: 'chrome', headless: true","headless: true") # exact bundled Chromium
    if suite=='sprint-a':
        s=replace(s,"const BASE = 'http://127.0.0.1:5085';","const BASE = process.env.E2E_BASE;")
    if suite=='sprint-d':
        a=s.index('function restartApi() {')
        b=s.index('\n\nasync function newPage',a)
        s=s[:a]+"""function restartApi() {
  execFileSync('/bin/bash',['/opt/legacy/runtime.sh','restart-api'],{stdio:'ignore'});
}"""+s[b:]
    if suite in ['h09-auth','h09-fingerprinting','h094-dahua']:
        s=replace(s,'interfaces.find((item) => (item.ipv4Addresses ?? []).length > 0)','interfaces.find((item) => (item.ipv4Addresses ?? []).includes("192.168.250.10"))')
    if suite=='h09-verified':
        s=replace(s,'interfaces.find((item) => item.ipv4Addresses?.length)','interfaces.find((item) => item.ipv4Addresses?.includes("192.168.250.10"))')
    if suite=='h09-incomplete':
        s=replace(s,'interfaces.find((item) => item.ipv4Addresses?.length && item.ipv4PrefixLengths?.some((prefix) => prefix <= 24))','interfaces.find((item) => item.ipv4Addresses?.includes("192.168.250.10") && item.ipv4PrefixLengths?.some((prefix) => prefix <= 24))')
    if suite=='h09-discovery':
        s=replace(s,'interfaces.find((item) => (item.ipv4Addresses ?? []).length === 0) ?? interfaces[0]','interfaces.find((item) => item.name==="h123empty" && (item.ipv4Addresses ?? []).length===0)')
        s=replace(s,'interfaces.find((item) => (item.ipv4Addresses ?? []).length > 0)','interfaces.find((item) => (item.ipv4Addresses ?? []).includes("192.168.250.10"))')
        s=replace(s,"check('network interfaces are enumerable',","if(!controlled || !ipv4Interface) throw new Error('Isolated interfaces unavailable');\n  check('network interfaces are enumerable',")
    if suite=='h074-regression':
        s=replace(s,'`'+'192.168.99.${Math.floor(Math.random() * 200) + 10}'+'`','"192.168.250.10"')
        s=replace(s,'interfaces.find((item) => item.ipv4Addresses.length === 0) ?? interfaces[0]','interfaces.find((item) => item.name==="h123empty" && item.ipv4Addresses.length===0)')
        s=replace(s,"await api('PUT', '/devices/discovery/settings', {","if(!controlledInterface) throw new Error('Isolated empty interface unavailable');\nawait api('PUT', '/devices/discovery/settings', {")
    # Namespace guard: never execute staged tests outside the disposable container.
    s="""import { existsSync as h123Exists } from 'node:fs';
if (process.env.H123_LEGACY_ISOLATED!=='1' || !h123Exists('/.dockerenv') ||
    !h123Exists('/tmp/h123/isolation-ok') ||
    process.env.E2E_BASE!=='http://127.0.0.1:5097' ||
    process.env.E2E_API!=='http://127.0.0.1:5097' ||
    process.env.PGHOST!=='127.0.0.1' || process.env.PGPORT!=='5432' ||
    !/^h123_[a-f0-9]{16}$/.test(process.env.E2E_DB??'') ||
    process.env.E2E_DB_NAME!==process.env.E2E_DB) {
  throw new Error('Isolated runner required');
}
"""+s
    (out/'frontend/e2e'/f'{suite}.mjs').write_text(s)
print('Staged 12 suites; original assertions retained; sprint-e/f excluded pending licensing contract migration.')
