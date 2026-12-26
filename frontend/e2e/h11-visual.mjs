// Isolated browser-only visual fixture. No server, database, device, or real credentials.
// Every HTTP request is fulfilled from the built frontend or this in-memory fixture.
import { chromium } from 'playwright-core';
import { readFile, mkdir } from 'node:fs/promises';
import path from 'node:path';
import assert from 'node:assert/strict';
const origin = 'https://attendance-demo.invalid';
const dist = path.resolve('dist');
const out = path.resolve('../docs/screenshots/h11-synthetic');
await mkdir(out, { recursive: true });
const date = new Date().toISOString().slice(0,10);
const stamp = `${date}T09:12:00+05:00`;
const localDay = (offset) => { const value = new Date(); value.setDate(value.getDate() + offset); return `${value.getFullYear()}-${String(value.getMonth()+1).padStart(2,'0')}-${String(value.getDate()).padStart(2,'0')}`; };
const dept = ['Operations','Engineering','Finance','Customer service'].map((name,i)=>({id:`dept-${i}`,name,isActive:true,employeeCount:[12,9,6,5][i]}));
let holidaySequence = 4;
let calendarSequence = 2;
const calendars = [
  {id:'cal-company',name:'Company holidays',holidays:[
    {id:'holiday-1',date:localDay(-2),name:'Founders Day'},
    {id:'holiday-2',date:localDay(0),name:'Company Day'},
    {id:'holiday-3',date:localDay(7),name:'Winter Holiday'},
    {id:'holiday-4',date:localDay(20),name:'Year End'}
  ]},
  {id:'cal-regional',name:'Regional offices',holidays:[{id:'holiday-r1',date:localDay(14),name:'Regional Day'}]}
];
const shifts = [{id:'shift-1',name:'Day shift',startTime:'09:00:00',endTime:'17:00:00',isActive:true,holidayCalendarId:'cal-company'}];
const employees = ['Amina Shah','Bilal Ahmed','Hira Malik','Kamran Ali','Mariam Khan','Omar Raza','Sara Noor','Zain Iqbal',...Array.from({length:24},(_,i)=>`Demo Staff ${String(i+9).padStart(2,'0')}`)].map((fullName,i)=>({id:`emp-${i}`,empCode:`DEMO-${101+i}`,fullName,departmentId:dept[i%4].id,departmentName:dept[i%4].name,shiftId:'shift-1',shiftName:'Day shift',status:i===6?'inactive':'active',hasPhoto:false,photoUrl:null}));
const daily = employees.map((e,i)=>({summaryId:`sum-${i}`,employeeId:e.id,employeeCode:e.empCode,employeeName:e.fullName,department:e.departmentName,departmentId:e.departmentId,date,firstIn:i===4?null:stamp,lastOut:i===4||i===5?null:`${date}T17:02:00+05:00`,workMinutes:i===4?0:470,breakMinutes:30,lateMinutes:i===1?12:0,earlyOutMinutes:0,overtimeMinutes:0,status:['present','late','present','present','absent','incomplete','holiday','present'][i]??'present'}));
const logs = employees.slice(0,6).map((e,i)=>({id:`log-${i}`,employeeName:e.fullName,employeeCode:e.empCode,employeeId:e.id,departmentName:e.departmentName,punchTime:`${date}T09:${String(30-i*3).padStart(2,'0')}:00+05:00`,direction:'in',verificationType:'face',isProcessed:true,employeeHasPhoto:false,deviceName:'Demo lobby terminal',attendanceStatus:daily[i].status}));
const devices = ['Lobby terminal','Staff entrance','Warehouse reader','Support desk'].map((name,i)=>({id:`dev-${i}`,name,brand:i===2?'dahua':'hikvision',model:'Synthetic model',ipAddress:`192.0.2.${10+i}`,port:80,protocol:'http',status:i===2?'offline':'online',isEnabled:i!==3,lastSyncAt:stamp,lastError:i===2?'Demo connection unavailable':null,capabilities:i===2?'AccessOnly':'Attendance'}));
const fleetDevices=devices.map((d,i)=>({Id:d.id,Name:d.name,Brand:d.brand,Model:d.model,IpAddress:d.ipAddress,Port:d.port,Protocol:d.protocol,Status:i===3?'disabled':d.status,IsEnabled:d.isEnabled,Capabilities:d.capabilities,MiddlewareDependent:false,CanTest:true,CanSync:true,ScheduledSyncEnabled:true,LastSyncAt:stamp,ConnectionLatencyMs:i===2?null:24,Busy:false}));
const fleet={TotalDevices:4,OnlineDevices:2,OfflineDevices:1,ErrorDevices:0,AuthenticationFailedDevices:0,DisabledDevices:1,ActiveSyncs:1,PendingSyncs:2,PendingRecovery:1,InterruptedSyncs:0,SyncToday:12,FailedSyncsWeek:3,QuarantinedToday:0,LastConnection:stamp,LastAttendanceSync:stamp,VendorDistribution:[{Name:'hikvision',Count:3},{Name:'dahua',Count:1}],ProtocolDistribution:[{Name:'http',Count:4}],RecentErrors:[{Id:'dev-2',Name:'Warehouse reader',Code:'demo-offline',Recovery:'Check connection'}]};
const users=[{id:'user-admin',username:'demo-admin',fullName:'Demo Administrator',role:'admin',isActive:true,lastLoginAt:stamp,createdAt:stamp,permissions:[]},{id:'user-operator',username:'demo-operator',fullName:'Demo Operator',role:'user',isActive:true,lastLoginAt:stamp,createdAt:stamp,permissions:['employees.view','reports.view']}];
const notifications=[{id:'notice-1',deviceName:'Warehouse reader',deviceId:'dev-2',category:'device',severity:'warning',title:'Device connection interrupted',message:'Synthetic fixture: retry scheduled locally.',createdAt:stamp,isRead:false},{id:'notice-2',severity:'info',title:'Synchronization completed',message:'Synthetic fixture: attendance records reconciled.',createdAt:stamp,isRead:true}];
const pageOf=(items,u)=>{ const size=Number(u.searchParams.get('pageSize')||20), page=Number(u.searchParams.get('page')||1); return {items:items.slice((page-1)*size,page*size),total:items.length,page,pageSize:size}; };
const license={status:'Active',daysRemaining:93,isReadOnly:false,isActive:true,isExpired:false,graceDays:7,warningDays:15,message:'Synthetic evaluation fixture'};
const onboarding={...license,adminExists:true,setupCompleted:true,companyName:'Synthetic Demo Workspace',productName:'Attendance System',vendor:{providerName:'Demo'},requiresActivation:false};
function response(u){
  const p=u.pathname.replace(/^\/api\/v1/,'');
  if(p==='/license/status') return license;
 if(p==='/license/access-state') return {isRestricted:false,reportingAvailable:true,message:'This operation is currently unavailable. Please contact your system administrator.'};
  if(p==='/public/onboarding') return onboarding;
  if(p==='/public/license') return {...onboarding,hardwareId:'DEMO-ONLY'};
  if(p==='/license/hwid') return {hardwareId:'DEMO-ONLY'};
  if(p==='/license/history') return [];
  if(p==='/settings') return {companyName:'Synthetic Demo Workspace',timeZone:'Asia/Karachi',defaultPunchPolicyId:null,defaultShiftId:'shift-1',dailyFinalizationCron:'0 2 * * *',finalizationCatchUpDays:7,licenseWarningDays:15,backupCron:'0 3 * * *',backupDirectory:'Synthetic only',backupRetentionDays:14,deviceSyncIntervalSeconds:60,initialPunchLookbackHours:24};
  if(p==='/image-privacy/settings') return {snapshotCollectionEnabled:false,snapshotRetentionDays:30};
  // Discovery deliberately exposes no physical interfaces or discovered terminals.
  if(p==='/devices/network/interfaces'||p==='/devices/discovery/results') return [];
  if(p==='/devices/discovery/status') return {state:'Idle',progress:0,startedAt:null,completedAt:null};
  if(p==='/devices/discovery/settings') return {autoDiscoveryEnabled:false,scanOnStartup:false,scanOnNetworkChanges:false,periodicDiscoveryEnabled:false,periodicIntervalSeconds:300,authorizedInterfaceIds:[],updatedAt:stamp,lastCompletedScanAt:null,lastScanState:'Idle',lastScanResultCount:0};
  if(p==='/reports/daily/preview') {
    const from=u.searchParams.get('from'), to=u.searchParams.get('to');
    const rows=daily.filter(r=>r.date>=from&&r.date<=to&&(!u.searchParams.get('dept')||r.departmentId===u.searchParams.get('dept'))&&(!u.searchParams.get('employeeId')||r.employeeId===u.searchParams.get('employeeId'))).map(r=>[r.employeeCode,r.employeeName,r.department,r.date,r.status,String(r.workMinutes)]);
    const result=pageOf(rows,u);
    return {type:'daily',from,to,totalRecords:result.total,page:result.page,pageSize:result.pageSize,totalPages:Math.ceil(result.total/result.pageSize),columns:['Employee code','Employee','Department','Date','Status','Work minutes'],rows:result.items};
  }
  if(p==='/employees') {const rows=employees.filter(e=>!u.searchParams.get('dept')||e.departmentId===u.searchParams.get('dept'));rows.sort((a,b)=>u.searchParams.get('sort')==='name-desc'?b.fullName.localeCompare(a.fullName):u.searchParams.get('sort')==='code'?a.empCode.localeCompare(b.empCode):a.fullName.localeCompare(b.fullName));return pageOf(rows,u);}
  if(p==='/departments') return pageOf(dept,u);
  if(p==='/shifts') return shifts;
  if(p==='/holiday-calendars') return calendars;
  if(p==='/devices') return pageOf(devices,u);
  if(p==='/device-control/dashboard') return fleet;
  if(p==='/device-control/devices') return pageOf(fleetDevices,u);
  if(p==='/device-control/sync-history') return pageOf([{Id:'run-1',DeviceId:'dev-0',DeviceName:'Lobby terminal',Stage:'completed',AttendanceStored:17,AccessStored:0,StartedAt:stamp,CompletedAt:stamp,DurationMs:2400}],u);
  if(p==='/attendance/daily') return pageOf(daily.filter(r=>!u.searchParams.get('employeeId')||r.employeeId===u.searchParams.get('employeeId')),u);
  if(p==='/attendance/logs') return pageOf(logs,u);
  if(p==='/attendance/dashboard'){
    const from=u.searchParams.get('from'),to=u.searchParams.get('to');
    const days=[];for(let d=new Date(from+'T00:00:00Z'),i=0;d<=new Date(to+'T00:00:00Z');d.setUTCDate(d.getUTCDate()+1),i++){ const present=[23,28,24,29,26,30,27][i%7]; days.push({date:d.toISOString().slice(0,10),total:32,present,late:2+i%4,absent:32-present-1,earlyDepartures:1,incomplete:1});}
    return {days,departments:dept.map((d,i)=>({departmentId:d.id,department:d.name,total:d.employeeCount,present:d.employeeCount-(i%2+1)}))};
  }
  if(p==='/attendance/monthly') return {year:2026,month:12,rows:daily.map(x=>({employeeId:x.employeeId,employeeCode:x.employeeCode,employeeName:x.employeeName,department:x.department,recordedDays:20,presentDays:18,absentDays:2,lateDays:3,incompleteDays:1,halfDayDays:0,holidayDays:0,workMinutes:8000,breakMinutes:600,lateMinutes:30,earlyOutMinutes:0,overtimeMinutes:10})),total:daily.length};
  if(p==='/users') return pageOf(users,u);
  if(p==='/notifications/unread-count') return {count:1};
  if(p==='/notifications') return {...pageOf(notifications,u),unreadCount:1};
  if(p==='/door-events/alarms'||p==='/door-events') return pageOf([],u);
  if(['/doors','/punch-policies','/access-levels'].includes(p)) return [];
  return null;
}
const browser=await chromium.launch({channel:'chrome',headless:true});
try {
 const context=await browser.newContext({viewport:{width:1440,height:960},colorScheme:'light',timezoneId:'Asia/Karachi',serviceWorkers:'block'});
 await context.route('**/*',async route=>{
   const u=new URL(route.request().url());
   if(u.origin!==origin) return route.abort();
   if(u.pathname==='/health') return route.fulfill({body:'Healthy',contentType:'text/plain'});
   if(u.pathname.startsWith('/api/')||u.pathname.startsWith('/ws/')){
     const method=route.request().method();
     if(method!=='GET'){
       const p=u.pathname.replace(/^\/api\/v1/,'');
       if(p==='/holiday-calendars'&&method==='POST'){
         const body=route.request().postDataJSON();const created={id:`cal-${calendarSequence++}`,name:String(body.name||'').trim(),holidays:[]};calendars.push(created);
         return route.fulfill({status:201,json:created});
       }
       const holidayRoute=p.match(/^\/holiday-calendars\/([^/]+)\/holidays(?:\/([^/]+))?$/);
       if(holidayRoute){
         const calendar=calendars.find(item=>item.id===holidayRoute[1]);
         if(!calendar) return route.fulfill({status:404,json:{title:'Calendar not found'}});
         if(method==='POST'&&!holidayRoute[2]){
           const body=route.request().postDataJSON();const created={id:`holiday-${holidaySequence++}`,date:String(body.date||''),name:String(body.name||'').trim()};calendar.holidays.push(created);
           return route.fulfill({status:201,json:created});
         }
         const holiday=calendar.holidays.find(item=>item.id===holidayRoute[2]);
         if(!holiday) return route.fulfill({status:404,json:{title:'Holiday not found'}});
         if(method==='PUT'){
           const body=route.request().postDataJSON();holiday.date=String(body.date||holiday.date);holiday.name=String(body.name||'').trim();return route.fulfill({status:200,json:holiday});
         }
         if(method==='DELETE'){calendar.holidays=calendar.holidays.filter(item=>item.id!==holiday.id);return route.fulfill({status:204});}
       }
       return route.fulfill({status:503,body:'Synthetic fixture: this mutation is disabled'});
     }
     const data=response(u);
     return route.fulfill({status:data===null?404:200,json:data??{title:'No synthetic fixture for this route'}});
   }
   const staticFile=u.pathname.startsWith('/assets/')||u.pathname.startsWith('/branding/')||u.pathname==='/favicon.ico'||u.pathname==='/apple-touch-icon.png';
   const file=staticFile?path.resolve(dist,'.'+u.pathname):path.join(dist,'index.html');
   if(!file.startsWith(dist+path.sep)) return route.abort();
   const type=file.endsWith('.js')?'text/javascript':file.endsWith('.css')?'text/css':file.endsWith('.png')?'image/png':file.endsWith('.ico')?'image/x-icon':'text/html';
   return route.fulfill({body:await readFile(file),contentType:type});
 });
 await context.routeWebSocket('**/*', ws=>ws.close());
 await context.addInitScript(()=>{if(!sessionStorage.getItem('fixture-initialized')) {localStorage.setItem('attendance.auth',JSON.stringify({state:{token:'synthetic-ui-fixture-only',expiresAt:new Date(Date.now()+3600000).toISOString(),user:{id:'demo-admin',username:'demo-admin',role:'admin',fullName:'Demo Administrator'}},version:0}));sessionStorage.setItem('fixture-initialized','1');}});
 const page=await context.newPage();
 const errors=[];page.on('pageerror',e=>{errors.push(e.message);console.error('PAGEERROR',e.message);});
 const screenshot=async(name)=>{await page.screenshot({path:path.join(out,name+'.png'),animations:'disabled'});};
 const check=async(name,fn)=>{await fn();console.log('PASS '+name);};
 await page.goto(origin);
 await page.getByRole('heading',{name:'Daily attendance trend'}).waitFor();
 await page.getByRole('img',{name:/Daily present/}).waitFor();
 await page.getByText('Device availability',{exact:true}).waitFor();
 await check('sidebar brand logo renders and desktop header avoids duplicate branding',async()=>{const logo=page.locator('aside img').first();await logo.waitFor();assert.ok(await logo.evaluate(img=>img.complete&&img.naturalWidth>0));const brandLine=page.locator('aside').getByText('AAA Safety & Security',{exact:true}).first();assert.ok(await brandLine.evaluate(el=>el.scrollWidth<=el.clientWidth+1));assert.equal(await page.locator('header img:visible').count(),0);});
 await check('expanded and collapsed sidebar layouts keep the AAA logo and width bounded',async()=>{
   const sidebar=page.locator('aside.app-sidebar').first();
   const initial=await sidebar.boundingBox();
   assert.ok(initial && initial.width>=248 && initial.width<260,`expanded sidebar width: ${initial?.width}px`);
   const waitForWidth=async(label,min,max)=>{
     const handle=await sidebar.elementHandle();
     assert.ok(handle,'desktop sidebar must exist');
     const measure=()=>sidebar.evaluate(el=>({
       width:el.getBoundingClientRect().width,
       cssWidth:getComputedStyle(el).width,
       widthTransitionActive:el.getAnimations().some(a=>a.transitionProperty==='width'&&(a.pending||a.playState==='running'))
     }));
     try {
       console.log(`SIDEBAR ${label} initial ${JSON.stringify(await measure())}`);
       await page.waitForFunction(({el,min,max})=>{
         const width=el.getBoundingClientRect().width;
         return width>=min && width<max &&
           !el.getAnimations().some(a=>a.transitionProperty==='width'&&(a.pending||a.playState==='running'));
       },{el:handle,min,max},{timeout:3000});
       const settled=await measure();
       console.log(`SIDEBAR ${label} settled ${JSON.stringify(settled)}`);
       assert.ok(settled.width>=min&&settled.width<max&&!settled.widthTransitionActive,
         `${label} sidebar width: ${settled.width}px (expected [${min}, ${max}))`);
     } catch(error) {
       console.error(`SIDEBAR ${label} failure ${JSON.stringify(await measure())}`);
       throw error;
     } finally {await handle.dispose();}
   };
   await page.getByRole('button',{name:'Collapse sidebar'}).click();
   await page.getByRole('button',{name:'Expand sidebar'}).waitFor();
   await waitForWidth('collapsed',68,80);
   assert.ok(await sidebar.locator('img').first().isVisible());
   await screenshot('sidebar-collapsed-light');
   await page.getByRole('button',{name:'Expand sidebar'}).click();
   await page.getByRole('button',{name:'Collapse sidebar'}).waitFor();
   await waitForWidth('expanded',248,260);
 });
 await check('dashboard chart and date range',async()=>{const response=page.waitForResponse(r=>r.url().includes('/attendance/dashboard')&&r.ok());await page.getByLabel('Trend period').selectOption('14');await response;});
 await screenshot('dashboard-light');
 await page.getByRole('link',{name:'Holiday calendars',exact:true}).click();
 await page.getByRole('heading',{name:'Holiday calendars',exact:true}).waitFor();
 await page.getByRole('table',{name:/holiday calendar/}).waitFor();
 await check('holiday calendar selection, navigation, today and upcoming details',async()=>{
   await page.getByRole('button',{name:/Regional offices/}).click();
   await page.getByText('Regional Day',{exact:true}).first().waitFor();
   await page.getByRole('button',{name:/Company holidays/}).click();
   await page.getByText('Winter Holiday',{exact:true}).first().waitFor();
   const monthHeading=page.locator('h3[aria-live="polite"]');
   const before=await monthHeading.innerText();
   await page.getByRole('button',{name:'Next month'}).click();
   await page.waitForTimeout(50);
   assert.notEqual(await monthHeading.innerText(),before);
   await page.getByRole('button',{name:'Today'}).click();
   await page.getByRole('button',{name:/today, Company Day/}).click();
   await page.getByText('Holiday details',{exact:true}).waitFor();
   await page.getByText('Company Day',{exact:true}).first().waitFor();
 });
 await check('holiday list view supports create, edit and accessible delete confirmation',async()=>{
   await page.getByRole('tab',{name:/List \(/}).click();
   await page.getByRole('button',{name:'Add holiday',exact:true}).first().click();
   const addDialog=page.getByRole('dialog',{name:'Add holiday'});
   await addDialog.getByLabel('Holiday date').fill('2030-01-15');
   await addDialog.getByLabel('Holiday name').fill('Holiday fixture added');
   await addDialog.getByRole('button',{name:'Add holiday',exact:true}).click();
   await page.getByText('Holiday fixture added',{exact:true}).first().waitFor();
   await page.getByRole('button',{name:'Edit Holiday fixture added'}).click();
   const editDialog=page.getByRole('dialog',{name:'Edit holiday'});
   await editDialog.getByLabel('Holiday name').fill('Holiday fixture updated');
   await editDialog.getByRole('button',{name:'Save holiday',exact:true}).click();
   await page.getByText('Holiday fixture updated',{exact:true}).first().waitFor();
   await page.getByRole('button',{name:'Delete Holiday fixture updated'}).click();
   const confirm=page.getByRole('dialog',{name:'Remove holiday'});
   await confirm.getByText(/Shifts assigned to this calendar/).waitFor();
   await confirm.getByRole('button',{name:'Remove holiday',exact:true}).click();
   await page.getByRole('dialog',{name:'Remove holiday'}).waitFor({state:'hidden'});
   assert.equal(await page.getByText('Holiday fixture updated',{exact:true}).count(),0);
 });
 while(await page.getByRole('button',{name:'Dismiss notification'}).count()) await page.getByRole('button',{name:'Dismiss notification'}).first().click();
 await page.getByRole('tab',{name:'Calendar',exact:true}).click();
 await page.getByRole('button',{name:/today, Company Day/}).click();
 await page.getByText('Holiday details',{exact:true}).waitFor();
 await screenshot('holidays-light');
 await page.getByRole('link',{name:'Dashboard',exact:true}).click();
 await page.getByRole('heading',{name:'Operations dashboard'}).waitFor();
 await check('persistent theme',async()=>{await page.getByRole('button',{name:'Switch to dark theme'}).click();assert.equal(await page.locator('html').getAttribute('data-theme'),'dark');await page.reload();await page.getByRole('heading',{name:'Operations dashboard'}).waitFor();assert.equal(await page.locator('html').getAttribute('data-theme'),'dark');});
 await page.getByRole('img',{name:/Daily present/}).waitFor();await screenshot('dashboard-dark');
 await page.getByRole('link',{name:'Holiday calendars',exact:true}).click();await page.getByRole('heading',{name:'Holiday calendars',exact:true}).waitFor();await page.getByRole('table',{name:/holiday calendar/}).waitFor();await screenshot('holidays-dark');
 await check('notification drawer escape and restored focus',async()=>{const button=page.getByRole('button',{name:/Notifications/});await button.click();await page.getByRole('dialog',{name:'Notifications'}).waitFor();await page.keyboard.press('Escape');await page.getByRole('dialog',{name:'Notifications'}).waitFor({state:'hidden'});assert.equal(await button.evaluate(el=>document.activeElement===el),true);});
 await page.getByRole('link',{name:'Employees',exact:true}).click();await page.getByRole('heading',{name:'Employees',exact:true}).waitFor();await page.getByText('Amina Shah',{exact:true}).waitFor();await screenshot('employees-dark');
 await check('employee department filter',async()=>{const wait=page.waitForResponse(r=>r.url().includes('/employees?')&&r.url().includes('dept=dept-1'));await page.getByLabel('Department',{exact:true}).selectOption('dept-1');await wait;await page.getByText('Bilal Ahmed',{exact:true}).waitFor();assert.equal(await page.getByText('Amina Shah',{exact:true}).count(),0);});
 await page.getByRole('link',{name:'Attendance',exact:true}).click();await page.getByRole('heading',{name:'Attendance',exact:true}).waitFor();await page.getByRole('row').filter({hasText:'Amina Shah'}).first().waitFor();
 await check('daily employee filter reaches API',async()=>{const wait=page.waitForResponse(r=>r.url().includes('/attendance/daily')&&r.url().includes('employeeId=emp-1'));await page.getByLabel('Employee',{exact:true}).selectOption('emp-1');await wait;await page.getByRole('row').filter({hasText:'Bilal Ahmed'}).first().waitFor();assert.equal(await page.getByRole('row').filter({hasText:'Amina Shah'}).count(),0);});
 await screenshot('attendance-dark');
 await page.getByRole('tab',{name:'Monthly',exact:true}).click();
 await page.getByRole('row').filter({hasText:'Amina Shah'}).first().waitFor();await screenshot('monthly-dark');
 await page.getByRole('link',{name:'Device control',exact:true}).click();await page.getByRole('heading',{name:'Device Control Center'}).waitFor();await screenshot('fleet-dark');
 await page.getByRole('tab',{name:'Sync History'}).click();await page.getByRole('row').filter({hasText:'Lobby terminal'}).first().waitFor();await screenshot('sync-history-dark');
 await page.getByRole('tab',{name:'Notifications'}).click();await page.getByText('Device connection interrupted',{exact:true}).waitFor();await screenshot('notifications-dark');
 await page.getByRole('link',{name:'Network discovery',exact:true}).click();await page.getByRole('heading',{name:'Device discovery'}).waitFor();await page.getByText('No active network interfaces',{exact:true}).waitFor();await screenshot('discovery-dark');
 await page.getByRole('link',{name:'Reports',exact:true}).click();await page.getByRole('heading',{name:'Reports',exact:true}).waitFor();
 await page.getByRole('button',{name:'Preview',exact:true}).first().click();await page.getByRole('row').filter({hasText:'Amina Shah'}).first().waitFor();await screenshot('reports-dark');
 assert.equal(await page.getByRole('link',{name:'Reports',exact:true}).getAttribute('aria-current'),'page');
 await page.getByRole('link',{name:'Users and roles',exact:true}).click();await page.getByRole('heading',{name:'Users and roles'}).waitFor();await screenshot('users-dark');
 await page.getByRole('button',{name:'New user',exact:true}).click();await page.getByRole('heading',{name:'New user'}).waitFor();
 await page.getByLabel('Username',{exact:true}).fill('demo-operator');await page.getByLabel('Full name',{exact:true}).fill('Demo Operator');
 await page.getByRole('button',{name:'Select all',exact:true}).first().click();await screenshot('user-permissions-dark');
 await page.getByRole('button',{name:'Cancel',exact:true}).click();await page.getByRole('heading',{name:'Discard unsaved changes'}).waitFor();await page.getByRole('button',{name:'Discard changes',exact:true}).click();
 await page.getByRole('dialog',{name:'New user'}).waitFor({state:'hidden'});
 await page.getByRole('link',{name:'System settings',exact:true}).click();await page.getByLabel('Company name',{exact:true}).waitFor();await screenshot('settings-dark');
 await page.getByRole('link',{name:'License',exact:true}).click();await page.getByText('DEMO-ONLY',{exact:true}).first().waitFor();await screenshot('license-dark');
 await page.getByRole('button',{name:'Renew subscription',exact:true}).click();await page.getByRole('heading',{name:'Subscription Renewal'}).waitFor();await screenshot('renewal-dark');
 await page.goto(origin);await page.getByRole('heading',{name:'Operations dashboard'}).waitFor();
 await page.setViewportSize({width:390,height:844});
 await check('mobile header retains compact AAA branding',async()=>{const logo=page.locator('header img').first();await logo.waitFor();assert.ok(await logo.evaluate(img=>img.complete&&img.naturalWidth>0));});
 await page.getByRole('button',{name:'Open navigation'}).click();await page.getByRole('dialog',{name:'Navigation'}).waitFor();
 await page.getByRole('dialog',{name:'Navigation'}).getByRole('link',{name:'Dashboard'}).click();await page.getByRole('heading',{name:'Operations dashboard'}).waitFor();
 await check('mobile shell has no document horizontal overflow',async()=>{assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=window.innerWidth),true);});
 await screenshot('dashboard-mobile');
 // Synthetic standard User with only two assigned permissions: navigation, direct URLs and licensing visibility.
 await page.setViewportSize({width:1440,height:960});
 await page.evaluate(()=>localStorage.setItem('attendance.auth',JSON.stringify({state:{token:'synthetic-user-fixture-only',expiresAt:new Date(Date.now()+3600000).toISOString(),user:{id:'demo-user',username:'demo-user',role:'user',fullName:'Demo User',permissions:['dashboard.view','reports.view']}},version:0})));
 await page.goto(origin);await page.getByRole('heading',{name:'Operations dashboard'}).waitFor();await screenshot('dashboard-user');
 await check('user navigation follows assigned permissions and hides licensing',async()=>{
   const links=await page.getByRole('navigation',{name:'Main navigation'}).getByRole('link').allTextContents();
   assert.deepEqual(links.map(text=>text.trim()).filter(Boolean).sort(),['Dashboard','Reports']);
   assert.equal(await page.getByRole('button',{name:/Notifications/}).count(),0);
   assert.equal(await page.getByText(/93d licence/).count(),0);
 });
 await page.goto(origin+'/employees');await page.getByRole('heading',{name:'You do not have access to this area'}).waitFor();
 await page.goto(origin+'/reports');await page.getByRole('heading',{name:'Reports',exact:true}).waitFor();
 await check('report export controls require export permission',async()=>{assert.equal(await page.getByRole('button',{name:'XLSX'}).count(),0);assert.equal(await page.getByRole('button',{name:'PDF'}).count(),0);});
 await page.goto(origin+'/license');await page.getByRole('heading',{name:'You do not have access to this area'}).waitFor();
 await page.goto(origin+'/renew');await page.getByRole('heading',{name:'You do not have access to this area'}).waitFor();
 // Clear the synthetic session only; never submit actual credentials to a fixture.
 await page.setViewportSize({width:1440,height:960});
 await page.evaluate(()=>localStorage.removeItem('attendance.auth'));
 await page.goto(origin+'/login');await page.getByRole('heading',{name:'Sign in to your workspace'}).waitFor();await screenshot('login-dark');
 await page.getByRole('button',{name:'Switch to light theme'}).click();await screenshot('login-light');
 assert.deepEqual(errors,[]);console.log('PASS no uncaught page errors');
} finally {await browser.close();}
