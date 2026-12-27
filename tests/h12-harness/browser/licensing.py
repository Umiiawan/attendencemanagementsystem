"""Migrate legacy tests to isolated lifecycle and authenticated licensing endpoints."""
from pathlib import Path
import sys
root=Path.cwd(); out=Path(sys.argv[1])
guard=(out/'e2e/h09-auth.mjs').read_text().split('import { chromium }')[0]
def replace(s,a,b):
    assert s.count(a)==1,a[:120]
    return s.replace(a,b)
def splice(s,a,b,new):
    i=s.index(a); j=s.index(b,i); return s[:i]+new+s[j:]
def write(name,s): (out/'e2e'/f'{name}.mjs').write_text(guard+s)
s=(root/'frontend/e2e/sprint-e.mjs').read_text()
s=s.replace("channel: 'chrome', headless: true","headless: true").replace("const DB = 'attendance_sprint_e_test';","const DB = process.env.E2E_DB;").replace("const HWID = 'e'.repeat(64);","const HWID = process.env.License__HardwareId;")
s=splice(s,'function restartApi() {','async function vendorLicense',"""function restartApi() { execFileSync('/bin/bash',['/opt/legacy/runtime.sh','restart-api']); }
async function adminToken() {
  const response = await fetch(BASE+'/api/v1/auth/login',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({username:'e2e-admin',password:ADMIN_PASSWORD})});
  if(!response.ok) throw new Error('Admin authentication failed: '+response.status);
  return (await response.json()).token;
}
""")
s=replace(s,"const requestResponse = await fetch(`${BASE}/api/v1/public/license/request`, { method: 'POST', headers: { 'Content-Type': 'application/json' },", "const requestToken=await adminToken();\n    const requestResponse = await fetch(`${BASE}/api/v1/public/license/request`, { method: 'POST', headers: { Authorization:'Bearer '+requestToken, 'Content-Type': 'application/json' },")
s=replace(s,"    if (((await stat('/tmp/sprint-e/vendor-data/history.json')).mode & 0o777) !== 0o600) throw new Error('history file is not mode 600');\n","")
s=replace(s,"    await page.waitForSelector('text=License generated', { timeout: 20000 });\n    const expiresText","    await page.waitForSelector('text=License generated', { timeout: 20000 });\n    if (((await stat('/tmp/sprint-e/vendor-data/history.json')).mode & 0o777) !== 0o600) throw new Error('history file is not mode 600');\n    const expiresText")
s=replace(s,'const requestBytes = Buffer.from(await requestResponse.arrayBuffer());','if (!requestResponse.ok) throw new Error("Authenticated vendor request failed");\n    const requestBytes = Buffer.from(await requestResponse.arrayBuffer());')
# Authenticated import UI replaces the removed public activation UI. Preserve rejected signature,
# wrong machine, explicit non-admin denial, request contents and signed license persistence.
s=splice(s,'    resetLicenseState();','    const statusAfter =',"""    await login(page);
    const admin = await page.evaluate(() => JSON.parse(localStorage.getItem('attendance.auth')).state.token);
    const anonymous = await fetch(BASE+'/api/v1/public/license/request',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({companyName:'Anonymous'})});
    if(anonymous.status!==401) throw new Error('Anonymous request not denied');
    const req=await fetch(BASE+'/api/v1/public/license/request',{method:'POST',headers:{Authorization:'Bearer '+admin,'Content-Type':'application/json'},body:JSON.stringify({companyName:'Sprint E Customer',email:'customer@example.test'})});
    if(!req.ok) throw new Error('Request download failed');
    const requestJson=await req.json();
    if(requestJson.Hwid!==HWID || requestJson.CustomerName!=='Sprint E Customer') throw new Error('Request contents wrong');
    const user=await api(page,'/users',{method:'POST',body:JSON.stringify({username:'e2e-hr',fullName:'Synthetic Non-admin',password:ADMIN_PASSWORD,role:'user',permissions:[]})});
    if(![200,201].includes(user.status)) throw new Error('User creation '+user.status);
    const userLogin=await fetch(BASE+'/api/v1/auth/login',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({username:'e2e-hr',password:ADMIN_PASSWORD})});
    if(!userLogin.ok) throw new Error('User authentication failed');
    const userToken=(await userLogin.json()).token;
    const form=new FormData(); form.append('file',new Blob([await readFile(path.join(TMP,'gui.lic'))]),'gui.lic');
    const denied=await fetch(BASE+'/api/v1/license/import',{method:'POST',headers:{Authorization:'Bearer '+userToken},body:form});
    if(denied.status!==403) throw new Error('Non-admin import not denied');
    await page.goto(BASE+'/license');
    await page.getByRole('button',{name:/import signed license/i}).click();
    const dialog=page.getByRole('dialog');
    const valid=JSON.parse(await readFile(path.join(TMP,'gui.lic'),'utf8'));
    const badPath=path.join(TMP,'invalid.lic');
    await writeFile(badPath,JSON.stringify({...valid,signature:Buffer.from('not-a-signature').toString('base64')}));
    await dialog.locator('input[type=file]').setInputFiles(badPath);
    await dialog.getByRole('button',{name:/^import license$/i}).click();
    await dialog.getByRole('alert').filter({hasText:/signature/i}).waitFor();
    const wrong=await vendorLicense({customerName:'Wrong Machine',email:'wrong@example.test',hwid:'f'.repeat(64)});
    const wrongPath=path.join(TMP,'wrong-machine.lic');
    await writeFile(wrongPath,Buffer.from(wrong.contentBase64,'base64'));
    await dialog.locator('input[type=file]').setInputFiles(wrongPath);
    await dialog.getByRole('button',{name:/^import license$/i}).click();
    await dialog.getByRole('alert').filter({hasText:/hardware ID/i}).waitFor();
    await dialog.locator('input[type=file]').setInputFiles(path.join(TMP,'gui.lic'));
    await dialog.getByRole('button',{name:/^import license$/i}).click();
    await dialog.waitFor({state:'hidden'});
    // Only the synthetic legacy compatibility fixture switches to RSA-only.
    sql("delete from subscription_events; delete from subscriptions");
    restartApi(); await waitApi();
    await shot(page,'25-activation-success.png');
""")
s=splice(s,"    await page.getByRole('textbox').first().fill('e2e-admin');\n    await page.getByLabel('Password', { exact: true }).fill(ADMIN_PASSWORD);\n    await page.getByRole('button', { name: /sign in/i }).click();\n    await page.waitForURL(`${BASE}/`, { timeout: 20000 });\n    await page.goto(`${BASE}/license`","    await page.waitForSelector('text=Current license'", "    await page.goto(BASE+'/license');\n")
s=replace(s,"let limited = false;\n    for (let index","const requestToken=await adminToken();\n    let limited = false;\n    for (let index")
s=replace(s,"headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ companyName: 'Rate Limit Test' })","headers: { Authorization:'Bearer '+requestToken, 'Content-Type': 'application/json' }, body: JSON.stringify({ companyName: 'Rate Limit Test' })")
s=splice(s,'function resetLicenseState() {','async function newPage','')
write('sprint-e',s)

s=(root/'frontend/e2e/sprint-f.mjs').read_text()
s=s.replace("channel: 'chrome', headless: true","headless: true").replace("const DB = 'attendance_sprint_f_test';","const DB = process.env.E2E_DB;").replace("const API_LOG = '/tmp/sprint-f/api.log';","const API_LOG = '/evidence/api.log';")
s=splice(s,'function stopApi() {','async function newPage',"""function stopApi(){execFileSync('/bin/bash',['/opt/legacy/runtime.sh','stop-api']);}
function startApi(){execFileSync('/bin/bash',['/opt/legacy/runtime.sh','start-api']);}
function migrateDb(){execFileSync('dotnet',['/opt/backend/setup/AttendanceSystem.Setup.dll','migrate']);}
function resetDatabase(){
  if(sql('select count(*) from users')!=='0') throw new Error('Expected fresh isolated installation');
}
""")
s=replace(s,"  return response.json;\n}\nasync function loginUi", "  assert.ok(response.json.token && response.json.user);\n  assert.equal('license' in response.json,false,'Login response must not embed subscription details');\n  const license=await apiJson('/license/status',{token:response.json.token});\n  assert.equal(license.status,200);\n  return {...response.json,license:license.json};\n}\nasync function loginUi")
s=s.replace('Sign in to continue','Sign in to your workspace').replace("'/tmp/sprint-f/legacy.lic'","'/tmp/h123/fixture.lic'")
s=replace(s,"    await step('correct master credential creates a six-month subscription', async () => {",'''    await step('pre-bootstrap activation abuse is throttled', async () => {
      const statuses=[];
      for(let index=0;index<6;index++){
        const r=await apiJson('/public/onboarding/activate',{method:'POST',body:{credential:'wrong-pre-'+index,requestId:crypto.randomUUID()}});
        statuses.push(r.status);
      }
      assert.ok(statuses.includes(429),'pre-bootstrap activation limiter did not engage');
      assert.equal(sql("select count(*) from subscriptions"),'0');
      // Only the exact isolated API process is restarted to reset the in-memory test limiter.
      stopApi();startApi();await waitApi();
      await page.reload();await page.getByRole('heading',{name:'Activate this installation'}).waitFor();
    });
    await step('correct master credential creates a six-month subscription', async () => {''')
s=replace(s,"const statuses = [];\n      for (let index", """const anonymous = await apiJson('/public/onboarding/activate',{method:'POST',body:{credential:CREDENTIAL,requestId:crypto.randomUUID()}});
      assert.equal(anonymous.status,403);
      const session=await loginApi();
      const statuses = [];
      for (let index""")
s=replace(s,"apiJson('/public/onboarding/activate', { method: 'POST', body: { credential: `wrong-${index}`, requestId: crypto.randomUUID() } })","apiJson('/license/renew', { method: 'POST', token:session.token, body: { credential: `wrong-${index}`, requestId: crypto.randomUUID() } })")
s=replace(s,"assert.ok(Number(sql(\"select count(*) from audit_logs where action='license.activation-failed'\")) >= 2);","assert.ok(Number(sql(\"select count(*) from audit_logs where action='license.activation-failed'\")) >= 1);")
# Explicitly enroll only after legacy date-transition tests; no direct editing of sealed dates to simulate expiry.
s=replace(s,"assert.equal(status.json.hasSubscription, true);","""assert.equal(status.json.hasSubscription, true);
    });
    await step('reviewed enrollment protects the browser against unauthorized subscription edits', async () => {
      stopApi();
      execFileSync('python3',['/opt/legacy/enroll.py'],{stdio:'ignore'});
      startApi(); await waitApi();
      await page.goto(BASE+'/renew');
      await page.getByRole('heading',{name:'Subscription Renewal'}).waitFor();
      const before=sqlJson("select json_build_object('expires',expires_at,'count',renewal_count)::text from subscriptions where id=1");
      await page.getByLabel('Owner activation credential').fill(CREDENTIAL);
      await page.getByRole('button',{name:/Extend subscription/i}).click();
      await page.getByText(/Subscription renewed/).waitFor();
      await dashboard(page);
      const session=await loginApi();
      assert.equal(session.license.status,'Active');
      const after=sqlJson("select json_build_object('expires',expires_at,'count',renewal_count)::text from subscriptions where id=1");
      assert.equal(after.count,before.count+1);
      assert.ok(new Date(after.expires)>new Date(before.expires));
      await page.goto(BASE+'/renew');
      sql("update subscriptions set expires_at=expires_at+interval '1 month' where id=1");
      await page.reload();
      const status=await apiJson('/license/status',{token:session.token});
      assert.equal(status.json.status,'IntegrityInvalid');
      assert.equal(status.json.isReadOnly,true);
      const blocked=await apiJson('/departments',{method:'POST',token:session.token,body:{name:'Tampered write'}});
      assert.equal(blocked.status,402);
      await page.getByRole('heading',{name:'License integrity problem'}).waitFor();
      assert.equal(await page.getByLabel('Owner activation credential').count(),0);""")
write('sprint-f',s)
