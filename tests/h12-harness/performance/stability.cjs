// Real authenticated transport and loopback fixture only; never imports host config.
const fs = require('node:fs');
const { spawn } = require('node:child_process');
const { performance } = require('node:perf_hooks');
const assert = require('node:assert/strict');
const { chromium } = require('/opt/legacy/frontend/node_modules/playwright-core');
const base = 'http://127.0.0.1:5097';
const n = Number(process.argv[2]);
assert([100,500,1000].includes(n));
assert(fs.existsSync('/.dockerenv') && fs.existsSync('/tmp/h125/isolation-ok'));
assert.equal(process.env.E2E_API,base);
const auth=JSON.parse(fs.readFileSync('/tmp/h125/auth.json','utf8'));
const records='/tmp/h125/records.csv';
const fixtureDate=new Date(Date.now()-60_000).toISOString().slice(0,19);
fs.writeFileSync(records,Array.from({length:10},(_,i)=>`PERF${String(i+1).padStart(4,'0')},1,2,0`).join('\n')+'\n');
const resume=process.argv[3]==='--resume';
const prior=resume ? JSON.parse(fs.readFileSync('/evidence/resume-input.json','utf8')) : {completed:[]};
const stages=['worker-scheduled-ingestion-and-dedupe','bounded-recompute','client-abort-and-api-responsive','lazy-route-smoke'];
assert.deepEqual(prior.completed,stages.slice(0,prior.completed.length));
const pending=name=>!prior.completed.includes(name);
const result={employees:n, fixture_records:10, observations:[]};
function record(name,details={}) { result.observations.push({name,...details}); const target=resume?'/evidence/stability-resume.json':'/evidence/stability.json'; fs.writeFileSync(target+'.tmp',JSON.stringify(result,null,2)); fs.renameSync(target+'.tmp',target); }
async function api(path,body,signal){
 const r=await fetch(base+'/api/v1'+path,{headers:{Authorization:`Bearer ${auth.token}`,'Content-Type':'application/json'},method:body===undefined?'GET':'POST',body:body===undefined?undefined:JSON.stringify(body),signal:signal??AbortSignal.timeout(60000)});
 const status=r.status; const payload=await r.json().catch(()=>null); return {status,payload};
}
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
async function waitFor(fn,maxMs=30000) { const start=performance.now(); while(performance.now()-start<maxMs){ if(await fn())return; await sleep(200); } throw Error('bounded observation timeout'); }
let fixture, browser, worker;
let phase='fixture bootstrap';
function startFixture(){ fixture=spawn('python3',['/opt/h125/fixture.py','--host','127.0.0.1','--port','14370','--records-file',records,'--reference-now',fixtureDate],{stdio:'ignore'}); }
async function stopFixture(){ if(!fixture||fixture.exitCode!==null)return; const ended=new Promise(resolve=>fixture.once('exit',resolve)); fixture.kill('SIGTERM'); await ended; }
async function connect(page){
 await page.evaluate(async ({token})=>{
  const r=await fetch('/ws/attendance/negotiate?negotiateVersion=1',{method:'POST',headers:{Authorization:'Bearer '+token}});
  if(!r.ok)throw Error('negotiate rejected'); const info=await r.json();
  const ws=new WebSocket('ws://127.0.0.1:5097/ws/attendance?id='+encodeURIComponent(info.connectionToken)+'&access_token='+encodeURIComponent(token));
  window.h125={ws,events:[],ready:false};
  ws.onopen=()=>ws.send(JSON.stringify({protocol:'json',version:1})+'\u001e');
  ws.onmessage=ev=>{ for(const text of ev.data.split('\u001e').filter(Boolean)){ const data=JSON.parse(text); if(data.type===undefined&&!data.error)window.h125.ready=true; if(data.target==='PunchReceived')window.h125.events.push({at:Date.now(),id:data.arguments[0].id}); } };
 },{token:auth.token});
 await page.waitForFunction(()=>window.h125?.ready,{},{timeout:10000});
}
(async()=>{
 if(!resume||pending(stages[0])) {
 startFixture(); await sleep(500); assert.equal(fixture.exitCode,null);
 const created=await api('/devices',{name:'Synthetic performance device',brand:'zkteco',model:'TEST-FIXTURE',ipAddress:'127.0.0.1',port:14370,protocol:'tcp',timeZone:'UTC',syncIntervalSeconds:3600,timeoutSeconds:5});
 assert.equal(created.status,201,'fixture device registration failed'); const id=created.payload.id;
 const sync=()=>api(`/devices/${id}/sync`,{confirm:true,reason:'Isolated synthetic benchmark'});
 browser=await chromium.launch({headless:true,args:['--no-sandbox']});
 const page=await browser.newPage(); await page.goto(base+'/login'); await connect(page);
 const start=Date.now(); const t=performance.now(); const first=await sync(); const syncMs=performance.now()-t;
 assert.equal(first.status,200); assert.equal(first.payload.succeeded,true); assert.equal(first.payload.punchesStored,10);
 await page.waitForFunction(()=>new Set(window.h125.events.map(e=>e.id)).size===10,{},{timeout:30000});
 const events=await page.evaluate(()=>window.h125.events);
 const initialIds=[...new Set(events.map(e=>e.id))];
 const deliveryMs=[...new Map(events.map(e=>[e.id,e.at-start])).values()].sort((a,b)=>a-b);
 if(!resume) {
 record('initial-sync-and-signalr',{sync_ms:syncMs, delivered_per_second:10/(Math.max(...deliveryMs)/1000),end_to_end_delivery_ms:deliveryMs,p50_ms:(deliveryMs[4]+deliveryMs[5])/2,p95_ms:deliveryMs[Math.ceil(.95*deliveryMs.length)-1],max_ms:deliveryMs.at(-1), unique_punches:deliveryMs.length});
 phase='concurrent replay'; const t2=performance.now(); const concurrent=await Promise.all([sync(),sync()]);
 assert(concurrent.some(x=>x.status===200&&x.payload.succeeded)); assert(concurrent.every(x=>x.status===409||x.status===200));
 assert(concurrent.every(x=>x.status!==200||x.payload.punchesStored===0));
 const raw=await api(`/attendance/logs?deviceId=${id}&pageSize=100`); assert.equal(raw.status,200); assert.equal(raw.payload.total,10);
 record('concurrent-replay-dedupe',{elapsed_ms:performance.now()-t2,statuses:concurrent.map(x=>x.status),persisted:raw.payload.total});
 phase='fixture outage'; await page.evaluate(()=>window.h125.ws.close()); await stopFixture();
 const unavailable=await sync(); assert(unavailable.status!==200||!unavailable.payload.succeeded,'offline fixture must not succeed'); record('fixture-offline',{status:unavailable.status});
 startFixture(); await sleep(500); assert.equal(fixture.exitCode,null); await connect(page);
 const recovered=await sync(); assert.equal(recovered.status,200); assert.equal(recovered.payload.succeeded,true); assert.equal(recovered.payload.punchesStored,0);
 record('fixture-reconnect-and-hub-reconnect',{status:recovered.status,hub_handshake:true});
 } else {
  // The original container was destroyed. Rebuild only the required ten-punch state,
  // not the already measured replay/outage/reconnect stages. Do not record new timings.
  await page.evaluate(()=>window.h125.events=[]);
 }
 phase='worker scheduled ingestion';
 await stopFixture(); fs.appendFileSync(records,'PERF0011,0,2,0\n'); startFixture(); await sleep(500);
 const setSchedule=intervalSeconds=>fetch(base+`/api/v1/device-control/devices/${id}/schedule`,{method:'PUT',headers:{Authorization:`Bearer ${auth.token}`,'Content-Type':'application/json'},body:JSON.stringify({enabled:true,intervalSeconds}),signal:AbortSignal.timeout(10000)});
 if(resume){ for(const invalid of [0,3601]){ const rejected=await setSchedule(invalid); assert.equal(rejected.status,400,'invalid schedule interval must return 400'); }}
 const schedule=await setSchedule(5);
 assert.equal(schedule.status,200,'schedule update failed');
 const workerLog=fs.openSync('/evidence/worker.log','w');
 worker=spawn('dotnet',['/opt/h125/backend/worker/AttendanceSystem.Worker.dll'],{stdio:['ignore',workerLog,workerLog]}); fs.closeSync(workerLog);
 const workerStart=performance.now();
 await waitFor(async()=>{assert.equal(worker.exitCode,null,'worker exited'); const r=await api(`/attendance/logs?deviceId=${id}&pageSize=100`); return r.status===200&&r.payload.total===11;},45000);
 const delivery=await page.waitForFunction(ids=>window.h125.events.some(e=>!ids.includes(e.id)),initialIds,{timeout:30000}); await delivery.dispose();
 await sleep(12000); const final=await api(`/attendance/logs?deviceId=${id}&pageSize=100`); assert.equal(final.payload.total,11); assert.equal(worker.exitCode,null);
 record('worker-scheduled-ingestion-and-dedupe',{elapsed_ms:performance.now()-workerStart,persisted:11,...(resume?{schedule_status:schedule.status,invalid_schedule_statuses:[400,400]}:{})});
 const workerDone=new Promise(resolve=>worker.once('exit',resolve)); worker.kill('SIGTERM'); await workerDone;
 }
 if(!resume||pending(stages[1])) {
 phase='bounded recompute';
 const search=await api('/employees?search=PERF0001&pageSize=1'); assert.equal(search.status,200); const emp=search.payload.items[0].id;
 const recomputeStart=performance.now(); const recomputed=await api('/attendance/recompute',{from:'2026-11-01',to:'2026-11-30',employeeId:emp});
 assert.equal(recomputed.status,200); assert.equal(recomputed.payload.summariesProcessed,30);
 const recomputedMonth=await api(`/attendance/monthly?year=2026&month=11&employeeId=${emp}`); assert.equal(recomputedMonth.status,200); assert.equal(recomputedMonth.payload.rows[0].recordedDays,30);
 record('bounded-recompute',{elapsed_ms:performance.now()-recomputeStart,days:30});
 }
 if(!resume||pending(stages[2])) {
 phase='client cancellation';
 // Client cancellation, followed by a normal authenticated request; not a claim of server-side cancellation propagation.
 const controller=new AbortController(); const pending=api('/reports/daily?from=2026-11-01&to=2026-11-30&format=pdf',undefined,controller.signal); controller.abort();
 await assert.rejects(pending); const responsive=await api('/employees?pageSize=1'); assert.equal(responsive.status,200); record('client-abort-and-api-responsive');
 }
 if(!resume||pending(stages[3])) {
 if(!browser) browser=await chromium.launch({headless:true,args:['--no-sandbox']});
 const page=await browser.newPage(); await page.goto(base+'/login');
 // Browser navigation checks use the candidate bundled SPA, not mocked network data.
 phase='lazy route smoke'; await page.evaluate(({token,expiresAt,user})=>localStorage.setItem('attendance.auth',JSON.stringify({state:{token,expiresAt,user},version:0})),auth);
 await page.goto(base+'/employees'); await page.getByRole('heading',{name:'Employees',exact:true}).waitFor({timeout:20000});
 await page.goto(base+'/reports'); await page.getByRole('heading',{name:'Reports',exact:true}).waitFor({timeout:20000});
 record('lazy-route-smoke');
 }
})().catch(e=>{ console.error('Stability probe failed:',phase,e.name,e.message); process.exitCode=1; }).finally(async()=>{ if(worker&&worker.exitCode===null)worker.kill('SIGTERM'); if(browser)await browser.close(); await stopFixture(); });
