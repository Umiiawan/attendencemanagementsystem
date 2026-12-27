"""Build a new current-source overlay using the accepted legacy fixture context."""
import hashlib,pathlib,shutil,stat,sys
root=pathlib.Path.cwd()
out=pathlib.Path(sys.argv[1]); dist=pathlib.Path(sys.argv[2])
base=root/'.config/logs/h12/h123c-local.U4sYbPnM/build-context'
old=root/'.config/logs/h12/h123c-local.S29mHQW6/guard-context'
def digest(p):
    h=hashlib.sha256()
    for f in sorted(p.rglob('*')):
        assert not f.is_symlink()
        if f.is_file():
            h.update(str(f.relative_to(p)).encode()+b'\0')
            h.update(str(stat.S_IMODE(f.stat().st_mode)).encode()+b'\0')
            h.update(hashlib.sha256(f.read_bytes()).digest())
    return h.hexdigest()
assert digest(base)=='baa98ada7b014283c46efe81046aaaa7ddaa6c109281817a99354c1cdf9297b8'
h=hashlib.sha256(b'sha256:9ef3c47cce2adc543c1a97e68d19cf301696ab82928634e42e6109b5d1806fb2')
for f in sorted(old.rglob('*')):
    if not f.is_file(): continue
    h.update(str(f.relative_to(old)).encode()+b'\0'+str(stat.S_IMODE(f.stat().st_mode)).encode()+b'\0'+f.read_bytes())
assert h.hexdigest()=='ce636208727f007cf5b59d2fa247067fabf6df0a72840c79812bdb5d1f0d6089'
def replace(s,a,b):
    assert s.count(a)==1, a[:100]
    return s.replace(a,b)
def edit(p,a,b):
    p.write_text(replace(p.read_text(),a,b))
out.mkdir()
shutil.copytree(base/'frontend/e2e',out/'e2e')
for f in (old/'frontend/e2e').glob('*.mjs'): shutil.copy2(f,out/'e2e'/f.name)
for f in ('runtime.sh','seed.py','network_guard.py','fixture_zkteco_server.py'): shutil.copy2(old/f,out/f)
shutil.copytree(dist,out/'dist')
# Fixture's explicit timezone is required by the importer.
edit(out/'seed.py',"'model':'TEST-FIXTURE','ipAddress'","'model':'TEST-FIXTURE','timeZone':'Asia/Karachi','ipAddress'")
# Require the actual dialog success text AND successful HTTP response, not a toast.
p=out/'e2e/h09-auth.mjs'; s=p.read_text()
assert s.count("await dialog.getByText('Authentication verified (read-only).').waitFor({ timeout: 20000 });")==2
s=s.replace("await dialog.getByText('Authentication verified (read-only).').waitFor({ timeout: 20000 });","await dialog.getByText('Protocol response verified (read-only); supplied key used only if challenged.', {exact:true}).waitFor({ timeout: 20000 });")
s=s.replace("await dialog.getByRole('button', { name: /verify authentication/i }).click();\n  await dialog.getByText('Protocol", """const responsePromise = page.waitForResponse(r => new URL(r.url()).pathname === '/api/v1/devices/discovery/authenticate' && r.request().method() === 'POST');
  await dialog.getByRole('button', { name: /verify authentication/i }).click();
  const response = await responsePromise;
  if (!response.ok() || !(await response.json()).succeeded) throw new Error('Read-only authentication did not succeed');
  await dialog.getByText('Protocol""",1)
p.write_text(s)
# Exercise existing deadline with a controlled scheduler interruption of the isolated
# API process; this is synthetic timeout acceptance, not physical LAN acceptance.
p=out/'e2e/h09-incomplete.mjs'; s=p.read_text()
s=s.replace("import { chromium } from 'playwright-core';", "import { chromium } from 'playwright-core';\nimport { execFileSync } from 'node:child_process';")
s=replace(s,"  let state = 'Scanning';", "  const pending = await api('GET', '/devices/discovery/status');\n  if (pending.state !== 'Scanning') throw new Error('No pending real scan at deadline fixture boundary');\n  execFileSync('/bin/bash',['/opt/legacy/runtime.sh','pause-scan-deadline'],{stdio:'ignore',timeout:75000});\n  let state = 'Scanning';")
p.write_text(s)
# Sprint D's previously observed stale selectors and missing RBAC fixtures.
p=out/'e2e/sprint-d.mjs'; s=p.read_text()
s=s.replace("dialog.locator('select').nth(0).selectOption({ label: 'General' })", "dialog.getByLabel('Department',{exact:true}).selectOption({ label: 'General' })")
s=s.replace("dialog.locator('select').nth(1).selectOption({ index: 1 })", "dialog.getByLabel('Shift',{exact:true}).selectOption({ index: 1 })")
s=s.replace('contains(@class,"rounded-2xl")','contains(@class,"surface-card")')
s=s.replace("dialog.locator('select').nth(1).selectOption('https')", "dialog.getByLabel('Protocol',{exact:true}).selectOption('https')")
s=s.replace("Present today","Present")
s=s.replace("name: /e2e hr/i","name: 'User account', exact:true").replace("getByRole('menuitem', { name: /sign out/i })","getByRole('button', { name: /sign out/i })")
for path in ('devices','employees'):
    a=f"await page.goto(`${{BASE}}/{path}`, {{ waitUntil: 'domcontentloaded' }});\n    await page.waitForSelector('h1:has-text(\"Operations dashboard\")', {{ timeout: 15000 }});"
    # original quotes are literal; direct denial Must navigate to the dedicated screen
    a=a.replace('\\"','"')
    s=s.replace(a,f"await page.goto(`${{BASE}}/{path}`, {{ waitUntil: 'domcontentloaded' }});\n    await page.waitForURL('**/unauthorized', {{ timeout: 15000 }});")
p.write_text(s)
p=out/'seed.py'; s=p.read_text()
s=s.replace("    upload('/license/import','/tmp/h123/fixture.lic')",'''    upload('/license/import','/tmp/h123/fixture.lic')
    req('/departments','POST',{'name':'General'},token)
    req('/users','POST',{'username':'e2e-hr','fullName':'Synthetic HR','role':'user','password':os.environ['E2E_ADMIN_PASSWORD'],'permissions':['dashboard.view','employees.view','reports.view']},token)
    req('/users','POST',{'username':'e2e-guard','fullName':'Synthetic Guard','role':'user','password':os.environ['E2E_ADMIN_PASSWORD'],'permissions':['dashboard.view','devices.view']},token)''')
p.write_text(s)
# New checks and licensing migration are isolated under the same namespace guard.
guard=(out/'e2e/h09-auth.mjs').read_text().split("import { chromium }")[0]
for f in ('sprint-e','sprint-f','current-source'):
    source=root/'tests/h12-harness/browser'/f'{f}.mjs'
    if source.exists(): (out/'e2e'/source.name).write_text(guard+source.read_text())
# runtime adds only disposable fixture configuration, no production changes.
p=out/'runtime.sh'; s=p.read_text()
s=s.replace('h094-dahua);; *)','h094-dahua|sprint-e|sprint-f|current-source);; *)')
s=s.replace('if [ "$suite" = sprint-d ]; then','if [[ "$suite" = sprint-d || "$suite" = sprint-e || "$suite" = sprint-f ]]; then')
s=s.replace('start_api\nfor i in', '''export TZ=Asia/Karachi Vendor__ProviderName="Acme Attendance Systems" Vendor__SupportEmail=support@acme.test
export E2E_OWNER_CREDENTIAL="$H123_OWNER"
export Backup__EncryptionKeyPath="$work/keys/backup.key"
start_api
for i in''') # dotted hostname is set via env below, not shell export
s=s.replace('export Devices__AllowedHostnames__0=fixture-reader.test Devices__HostnamePins__fixture-reader.test=127.0.0.1\n','')
s=s.replace('python3 /opt/legacy/seed.py "$suite" >/evidence/seed.log 2>&1','''if [ "$suite" != sprint-f ]; then python3 /opt/legacy/seed.py "$suite" >/evidence/seed.log 2>&1; fi
if [ "$suite" = sprint-e ]; then
  install -d -m 700 /tmp/sprint-e/vendor /tmp/sprint-e/vendor-data
  cp "$work/private.pem" /tmp/sprint-e/vendor/private.pem; chmod 600 /tmp/sprint-e/vendor/private.pem
  dotnet /opt/backend/vendor/AttendanceSystem.VendorTool.dll gui --private /tmp/sprint-e/vendor/private.pem --public "$work/public.pem" --data /tmp/sprint-e/vendor-data --port 5077 --no-open >/evidence/vendor.log 2>&1 &
  for i in $(seq 1 60); do curl -fsS http://127.0.0.1:5077/ >/dev/null 2>&1 && break; sleep 1; done
  curl -fsS http://127.0.0.1:5077/ >/dev/null
fi
if [ "$suite" = current-source ]; then
  dotnet /opt/backend/setup/AttendanceSystem.Setup.dll backup-key create --confirm-new-key >/evidence/backup-key.log 2>&1
fi''')
# exact scoped lifecycle for migration and enrollment after legacy browser checks
s=s.replace('if [ "${1:-}" = restart-api ]; then','''if [ "${1:-}" = pause-scan-deadline ]; then
  [ -f /.dockerenv ] && [ -f "$work/isolation-ok" ] || exit 2
  p=$(cat "$work/api.pid"); [[ "$p" =~ ^[0-9]+$ ]] || exit 2
  tr '\\0' '\\n' <"/proc/$p/cmdline" | grep -Fx "$api_dll" >/dev/null || exit 2
  trap 'kill -CONT "$p" 2>/dev/null || true' EXIT
  kill -STOP "$p"
  # Wait across the unchanged 65-second coordinator deadline.
  sleep 66
  kill -CONT "$p"; trap - EXIT
  echo 'Owned synthetic API process resumed after deadline pause' >/evidence/deadline-fixture.log
  exit 0
fi
if [ "${1:-}" = stop-api ]; then
  [ -f /.dockerenv ] && [ -f "$work/isolation-ok" ] || exit 2
  stop_api; exit 0
fi
if [ "${1:-}" = start-api ]; then
  [ -f /.dockerenv ] && [ -f "$work/isolation-ok" ] || exit 2
  start_api; exit 0
fi
if [ "${1:-}" = restart-api ]; then''')
p.write_text(s)
s=p.read_text()
s=s.replace('{"Serilog":{"MinimumLevel":"Information","WriteTo":[{"Name":"Console"}]}}','{"Serilog":{"MinimumLevel":"Information","WriteTo":[{"Name":"Console"}]},"Devices":{"AllowedHostnames":["fixture-reader.test","unpinned-reader.test"],"HostnamePins":{"fixture-reader.test":"127.0.0.1"}}}')
s=s.replace('(cd "$work/app"; exec dotnet "$api_dll"', '(cd "$work/app"; if [ -f "$work/integrity-enrolled" ]; then export License__IntegrityRequired=true License__IntegrityKeyPath="$work/integrity/key" License__IntegrityStatePath="$work/integrity/seal"; fi; exec dotnet "$api_dll"')
p.write_text(s)
shutil.copy2(root/'tests/h12-harness/browser/enroll.py',out/'enroll.py')
for name in ('AttendanceSystem.iss','build-installer.ps1','windows/Install-AttendanceSystem.ps1'):
    dest=out/'installer'/name; dest.parent.mkdir(parents=True,exist_ok=True); shutil.copy2(root/'installer'/name,dest)
import subprocess
subprocess.run([sys.executable,str(root/'tests/h12-harness/browser/licensing.py'),str(out)],check=True)
print('Historical curated context and overlay hashes verified; new isolated context staged')
