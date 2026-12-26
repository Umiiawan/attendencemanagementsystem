import os, json, urllib.request, uuid, struct, zlib, subprocess, pathlib, sys
base=os.environ['E2E_API']+'/api/v1'
def req(path, method='GET', data=None, token=None):
    headers={'Content-Type':'application/json'}
    if token: headers['Authorization']='Bearer '+token
    r=urllib.request.Request(base+path,method=method,headers=headers,data=json.dumps(data).encode() if data is not None else None)
    with urllib.request.urlopen(r,timeout=20) as result:
        b=result.read()
        return json.loads(b) if b else None
def chunk(t,b): return struct.pack('>I',len(b))+t+b+struct.pack('>I',zlib.crc32(t+b)&0xffffffff)
photo=pathlib.Path(os.environ['E2E_TEST_PHOTO'])
photo.write_bytes(b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',32,32,8,2,0,0,0))+chunk(b'IDAT',zlib.compress((b'\0'+b'\x21\x7d\x83'*32)*32))+chunk(b'IEND',b''))
req('/public/onboarding/activate','POST',{'credential':os.environ['H123_OWNER'],'requestId':str(uuid.uuid4())})
admin=req('/public/onboarding/administrator','POST',{'username':'e2e-admin','fullName':'Synthetic Legacy Administrator','password':os.environ['E2E_ADMIN_PASSWORD']})
token=admin['token']
settings=req('/settings',token=token)
settings.update(companyName='Synthetic Browser Company',timeZone='Asia/Karachi')
req('/settings','PUT',settings,token)
def upload(route,file):
    p=subprocess.run(['curl','--noproxy','*','-fsS','-X','POST','-H','Authorization: Bearer '+token,'-F','file=@'+str(file),base+route],stdout=subprocess.DEVNULL)
    if p.returncode: raise RuntimeError('Synthetic upload failed')
if sys.argv[1]=='sprint-d':
    upload('/license/import','/tmp/h123/fixture.lic')
if sys.argv[1]=='h074-worker-attendance':
    emp=req('/employees','POST',{'empCode':'FIX001','fullName':'Fixture Worker'},token)
    upload('/employees/'+emp['id']+'/photo',str(photo)+';type=image/png')
    dev=req('/devices','POST',{'name':'Fixture ZKTeco Terminal','brand':'zkteco','model':'TEST-FIXTURE','ipAddress':'127.0.0.1','port':14370,'protocol':'tcp','syncIntervalSeconds':5,'timeoutSeconds':5},token)
    pathlib.Path('/tmp/h123/worker-ids').write_text(emp['id']+'\n'+dev['id']+'\n')
print('Synthetic bootstrap completed; no credentials printed.')
