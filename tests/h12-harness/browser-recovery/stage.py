import pathlib,sys,shutil
root=pathlib.Path.cwd()
base=root/'.config/logs/h12/h123i-local.nPkRAUCR/context'
out=pathlib.Path(sys.argv[1])
out.mkdir()
def replace(s,a,b,n=1):
    assert s.count(a)==n,(a,s.count(a))
    return s.replace(a,b)
def patch(name,fn):
    p=base/'e2e'/f'{name}.mjs'
    dest=out/'e2e'/p.name; dest.parent.mkdir(exist_ok=True)
    dest.write_text(fn(p.read_text()))
# Native Node Fetch Response.ok is a property, not a Playwright APIResponse method.
patch('current-source',lambda s:replace(s,'.ok()','.ok',5))
patch('sprint-c',lambda s:replace(s,'await page.waitForSelector(`text=General`);',"await row(page, `Case Worker ${SUF}`).getByText('General',{exact:true}).waitFor();"))
# Dedicated unauthorized page intentionally has no application header.
patch('sprint-d',lambda s:replace(s,"    await page.getByRole('button', { name: 'User account', exact:true }).click();\n    await page.getByRole('button', { name: /sign out/i }).click();","    await page.getByRole('button', { name: /sign out/i }).click();"))
patch('phase6',lambda s:replace(s,"  await page.getByRole('button', { name: /e2e administrator/i }).click().catch(() => {});\n  await page.getByRole('menuitem', { name: /sign out/i }).click().catch(() => {});","  await page.getByRole('button', { name: 'User account', exact:true }).click();\n  await page.getByRole('button', { name: /sign out/i }).click();"))
# Waiting on the actual visible fields in their specific containers (not arbitrary first matches).
patch('h074-regression',lambda s:replace(replace(s,"dialog.getByText('Employee profile photo', { exact: true })","dialog.locator('dd').filter({hasText:/^Employee profile photo$/})"),"await page.waitForSelector('text=Completed', { timeout: 15000 });","await page.getByText('Completed',{exact:true}).waitFor({timeout:75000});"))
patch('h09-verified',lambda s:replace(s,"await row.getByText('Protocol verified', { exact: true }).waitFor({ timeout: 20000 });","await row.getByText('Protocol verified', { exact: true }).first().waitFor({ timeout: 20000 });\n  if (await row.getByText('Protocol verified',{exact:true}).count() !== 2) throw new Error('Expected candidate and protocol verification badges');"))
def dahua(s):
    old="await dialog.getByRole('button', { name: /verify authentication/i }).click();\n  await dialog.getByText('Authentication verified (read-only).').waitFor({ timeout: 20000 });"
    new="""await Promise.all([
    page.waitForResponse(r=>new URL(r.url()).pathname==='/api/v1/devices/discovery/authenticate' && r.request().method()==='POST').then(async r=>{if(!r.ok() || !(await r.json()).succeeded) throw new Error('Dahua read-only authentication did not succeed');}),
    dialog.getByRole('button', { name: /verify authentication/i }).click()
  ]);
  await dialog.getByText('Protocol response verified (read-only); supplied key used only if challenged.', {exact:true}).waitFor({ timeout: 20000 });"""
    return replace(s,old,new,2)
patch('h094-dahua',dahua)
def discovery(s):
    s=replace(s,"  await controlledCheckbox.click();\n  await page.waitForSelector('text=Selected interfaces: 1', { timeout: 10000 });\n  await page.getByRole('button', { name: /scan devices/i }).click();\n  await page.waitForSelector('text=Completed', { timeout: 20000 });", """  await controlledCheckbox.click();
  await page.waitForSelector('text=Selected interfaces: 1', { timeout: 10000 });
  const saved=page.waitForResponse(r=>new URL(r.url()).pathname==='/api/v1/devices/discovery/settings' && r.request().method()==='PUT');
  await page.getByRole('button',{name:'Save discovery settings'}).click();
  if(!(await saved).ok()) throw new Error('Discovery settings were not saved');
  await page.getByRole('button', { name: /scan devices/i }).click();
  // The real coordinator has a 65-second deadline; wait within that bound plus reporting latency.
  await page.getByText('Completed',{exact:true}).waitFor({timeout:75000});""")
    s=replace(s,"await page.getByText('Cancelled').waitFor({ timeout: 15000 });","await page.getByText('Cancelled',{exact:true}).waitFor({ timeout: 15000 });")
    return s
patch('h09-discovery',discovery)
# Worker proof is scoped to the actual latest attendance spotlight; retain original no-refresh check.
def worker(s):
    return replace(s,"const body = await page.locator('body').innerText();","const spotlight=page.locator('div.surface-card',{has:page.getByRole('heading',{name:'Latest attendance',exact:true})});\nawait spotlight.getByText('Face',{exact:true}).waitFor();\nconst body=await spotlight.innerText();")
patch('h074-worker-attendance',worker)
# Vendor HTML is a known project-owned static asset, copied only into vendor test container.
shutil.copy2(root/'tools/AttendanceSystem.VendorTool/wwwroot/index.html',out/'vendor-index.html')
s=(base/'runtime.sh').read_text()
s=replace(s,'  dotnet /opt/backend/vendor/AttendanceSystem.VendorTool.dll gui --private', '  (cd /opt/backend/vendor; exec dotnet /opt/backend/vendor/AttendanceSystem.VendorTool.dll gui --private')
s=replace(s,'--port 5077 --no-open >/evidence/vendor.log 2>&1 &','--port 5077 --no-open) >/evidence/vendor.log 2>&1 &')
s=replace(s,'  curl -fsS http://127.0.0.1:5077/ >/dev/null','  curl -fsS http://127.0.0.1:5077/ | grep -F "Vendor License Console" >/dev/null')
# Wire status=verification 15 Face, punch=direction 0 in; device-local reference time.
s=replace(s,'  python3 /opt/legacy/fixture_zkteco_server.py --host 127.0.0.1 --port 14370 --employee-code FIX001 --punch-minutes-ago 0', '''  printf 'FIX001,0,0,15\\n' >"$work/face-record"
  python3 /opt/legacy/fixture_zkteco_server.py --host 127.0.0.1 --port 14370 --records-file "$work/face-record" --reference-now "$(TZ=Asia/Karachi date +%Y-%m-%dT%H:%M:%S)"''')
s=replace(s,'  [ "$(psql -X -w -d "$E2E_DB" -Atc "SELECT count(*) FROM attendance_logs WHERE employee_id=\'$emp\' AND device_id=\'$dev\'")" = 1 ]','''  [ "$(psql -X -w -d "$E2E_DB" -Atc "SELECT count(*) FROM attendance_logs WHERE employee_id='$emp' AND device_id='$dev'")" = 1 ]
  [ "$(psql -X -w -d "$E2E_DB" -Atc "SELECT verification_type || ':' || direction FROM attendance_logs WHERE employee_id='$emp' AND device_id='$dev'")" = face:in ]''')
(out/'runtime.sh').write_text(s)
# Sprint E script unchanged; now correct vendor origin. All successful scripts remain byte-identical in base.
print('Staged recovery overlay; only failed-suite scripts, synthetic runtime and vendor HTML')
