// Synthetic browser onboarding followed by API-seeded least-privilege user.
// Origin and credentials are created by the guarded local runner.
import { chromium } from 'playwright-core';
import assert from 'node:assert/strict';
import { randomBytes, randomUUID } from 'node:crypto';
const origin = process.env.H123_ORIGIN;
const owner = process.env.H123_OWNER;
const password = process.env.H123_ADMIN_PASSWORD;
const userPassword = process.env.H123_USER_PASSWORD;
assert.match(origin ?? '', /^http:\/\/127\.0\.0\.1:\d+$/);
assert.ok(owner?.length === 48 && password && userPassword);
const browser = await chromium.launch({channel:'chrome',headless:true});
try {
  const context = await browser.newContext({viewport:{width:1440,height:900}});
  // Refuse browser access to any destination other than the disposable API.
  await context.route('**/*', r => r.request().url().startsWith(origin+'/') ? r.continue() : r.abort());
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', () => errors.push('uncaught page error'));
  await page.goto(origin);
  await page.waitForURL('**/onboarding');
  await page.getByLabel('Owner activation credential').fill(owner);
  await page.getByRole('button',{name:/Activate subscription/i}).click();
  await page.getByRole('heading',{name:/Create the administrator/i}).waitFor();
  console.log('PASS fresh installation owner activation');
  await page.getByLabel('Full name').fill('Synthetic Browser Administrator');
  await page.getByLabel('Username').fill('e2e-admin');
  await page.getByLabel(/^Password/).fill(password);
  await page.getByLabel(/^Confirm password/).fill(password);
  await page.getByRole('button',{name:/Create administrator account/i}).click();
  await page.getByRole('heading',{name:'Company setup'}).waitFor();
  await page.getByLabel('Company name').fill('Synthetic Browser Company');
  await page.getByLabel('Installation time zone').fill('Asia/Karachi');
  await page.getByRole('button',{name:/Save and open dashboard/i}).click();
  await page.getByRole('heading',{name:'Operations dashboard'}).waitFor();
  console.log('PASS initial administrator signup and company setup');
  const token = await page.evaluate(()=>JSON.parse(localStorage.getItem('attendance.auth')).state.token);
  assert.ok(token);
  const create = await context.request.post(origin+'/api/v1/users',{headers:{Authorization:'Bearer '+token},data:{username:'e2e-user',fullName:'Synthetic Browser User',role:'user',password:userPassword,permissions:['dashboard.view','holiday-calendars.view','reports.view']}});
  assert.equal(create.status(),201);
  console.log('PASS synthetic least-privilege account created');
  const userLogin = await context.request.post(origin+'/api/v1/auth/login',{data:{username:'e2e-user',password:userPassword}});
  assert.equal(userLogin.status(),200);
  const dashboardSession = await userLogin.json();
  assert.ok(dashboardSession.token);
  assert.equal(dashboardSession.user.role,'user');
  assert.deepEqual([...dashboardSession.user.permissions].sort(),['dashboard.view','holiday-calendars.view','reports.view']);
  const adminHeaders = {Authorization:'Bearer '+token};
  // The dashboard User intentionally has EmployeePhotoRead. Create a separate
  // User with no any-of photo permission, leaving the RBAC suite account intact.
  const restrictedPassword = 'Browser-'+randomBytes(18).toString('hex')+'!Aa1';
  const restrictedCreate = await context.request.post(origin+'/api/v1/users',{headers:adminHeaders,data:{
    username:'e2e-media-restricted',fullName:'Synthetic Media Restricted User',role:'user',
    password:restrictedPassword,permissions:['holiday-calendars.view','reports.view']
  }});
  assert.equal(restrictedCreate.status(),201);
  const restrictedLogin = await context.request.post(origin+'/api/v1/auth/login',{data:{
    username:'e2e-media-restricted',password:restrictedPassword
  }});
  assert.equal(restrictedLogin.status(),200);
  const restricted = await restrictedLogin.json();
  assert.ok(restricted.token);
  assert.equal(restricted.user.role,'user');
  assert.deepEqual([...restricted.user.permissions].sort(),['holiday-calendars.view','reports.view']);
  // Create an actual photo using only a generated geometric PNG and the
  // application's public upload contract. Never use a real employee/image.
  const createdEmployee = await context.request.post(origin+'/api/v1/employees',{headers:adminHeaders,data:{
    empCode:'H123-MEDIA',fullName:'Synthetic Media Employee'
  }});
  assert.equal(createdEmployee.status(),201);
  const {id:employeeId} = await createdEmployee.json();
  assert.match(employeeId,/^[a-f0-9-]{36}$/i);
  const png = await page.evaluate(()=>{
    const canvas=document.createElement('canvas');
    canvas.width=32; canvas.height=32;
    const ctx=canvas.getContext('2d');
    ctx.fillStyle='#217d83'; ctx.fillRect(0,0,32,32);
    return canvas.toDataURL('image/png').split(',')[1];
  });
  const uploaded = await context.request.post(origin+'/api/v1/employees/'+employeeId+'/photo',{
    headers:adminHeaders,multipart:{file:{name:'synthetic.png',mimeType:'image/png',buffer:Buffer.from(png,'base64')}}
  });
  assert.equal(uploaded.status(),201);
  const photo = await uploaded.json();
  assert.equal(photo.hasPhoto,true);
  assert.ok(photo.photoUrl?.startsWith('/api/v1/employees/'+employeeId+'/photo/'),'server-generated photo route required');
  const checkPhoto = async(sessionToken,label)=>{
    const response=await context.request.get(origin+photo.photoUrl,{headers:{Authorization:'Bearer '+sessionToken}});
    assert.equal(response.status(),200,label);
    assert.match(response.headers()['content-type'] ?? '',/^image\/png/i,label);
    assert.ok((await response.body()).length>0,label);
  };
  await checkPhoto(token,'Admin can read actual synthetic photo');
  await checkPhoto(dashboardSession.token,'dashboard.view intentionally permits photo reads');
  const deniedPhoto=await context.request.get(origin+photo.photoUrl,{headers:{Authorization:'Bearer '+restricted.token}});
  assert.equal(deniedPhoto.status(),403,'User without any EmployeePhotoRead permission');
  assert.ok(!(deniedPhoto.headers()['content-type'] ?? '').startsWith('image/'));
  // Snapshot operation exists but no device snapshot is manufactured. Admin
  // reaches the action (404 missing resource); both Users lack its policy.
  const snapshotRoute='/api/v1/image-privacy/snapshots/'+randomUUID();
  const absent=await context.request.get(origin+snapshotRoute,{headers:adminHeaders});
  assert.equal(absent.status(),404,'Admin reaches snapshot lookup for absent synthetic ID');
  for(const session of [dashboardSession,restricted]){
    const denied=await context.request.get(origin+snapshotRoute,{headers:{Authorization:'Bearer '+session.token}});
    assert.equal(denied.status(),403,'User without attendance.snapshots.view');
    assert.ok(!(denied.headers()['content-type'] ?? '').startsWith('image/'));
  }
  console.log('PASS actual employee photo role authorization and protected snapshot operation');
  // Exercise server-side logout revocation without printing the token.
  const logout = await context.request.post(origin+'/api/v1/auth/logout',{headers:{Authorization:'Bearer '+token}});
  assert.ok(logout.ok());
  const revoked = await context.request.get(origin+'/api/v1/auth/me',{headers:{Authorization:'Bearer '+token}});
  assert.equal(revoked.status(),401);
  console.log('PASS revoked session rejected by authenticated endpoint');
  assert.deepEqual(errors,[]);
  console.log('PASS no uncaught onboarding page errors');
} finally { await browser.close(); }
