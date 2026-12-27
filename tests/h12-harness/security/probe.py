"""H12.7A isolated changed-path probes; no live service, DNS, device or database mounts."""
import hashlib,json,os,pathlib,pty,shutil,struct,subprocess,time,termios,urllib.request,urllib.error,uuid,zlib
from interruptions import interrupt_while_locked
W=pathlib.Path(os.environ['H126_WORK']); OUT=pathlib.Path('/evidence')
SOURCE=os.environ['H126_SOURCE']; DEST=os.environ['H126_DEST']; LEGACY=os.environ['H127_LEGACY']
MODE=os.environ['H127_MODE']; assert MODE in ('license','backup')
assert pathlib.Path('/.dockerenv').exists() and (W/'isolation-ok').is_file()
assert SOURCE.startswith('h125_') and DEST.startswith('h126_') and LEGACY.startswith('h126_')
assert len({SOURCE,DEST,LEGACY})==3 and os.environ['PGHOST']=='127.0.0.1' and os.environ['E2E_API']=='http://127.0.0.1:5097'
SETUP='/opt/h125/backend/setup/AttendanceSystem.Setup.dll'; BASE=os.environ['E2E_API']+'/api/v1'
BACK=W/'backups'; OWNER=os.environ['H125_OWNER']; PASSWORD=os.environ['H125_PASSWORD']
result={'mode':MODE,'stages':{}}
def passed(stage):
    result['stages'][stage]=True
    tmp=OUT/'results.tmp';tmp.write_text(json.dumps(result,indent=2)+'\n');tmp.replace(OUT/'results.json')
    print(stage,flush=True)
def env(db,extra=None):
    assert db in (SOURCE,DEST,LEGACY)
    c=os.environ['ConnectionStrings__Default']; assert c.count('Database='+SOURCE+';')==1 and c.startswith('Host=127.0.0.1;Port=5432;')
    e=dict(os.environ,ConnectionStrings__Default=c.replace('Database='+SOURCE+';','Database='+db+';')); e.update(extra or {}); return e
def sql(db,q):
    assert db in (SOURCE,DEST,LEGACY)
    return subprocess.check_output(['psql','-X','-w','-d',db,'-At','-v','ON_ERROR_STOP=1','-c',q],stderr=subprocess.DEVNULL).decode().strip()
def setup(db,*args,ok=True,extra=None):
    with (OUT/'setup.log').open('ab') as log:
        start=time.monotonic()
        r=subprocess.run(['dotnet',SETUP,*map(str,args)],env=env(db,extra),stdout=log,stderr=log,timeout=120)
    assert (r.returncode==0)==ok, 'Unexpected Setup exit: '+str(args[0])
    return (time.monotonic()-start)*1000
def request(path,token=None,data=None,method=None,status=200):
    headers={'Content-Type':'application/json'}
    if token:headers['Authorization']='Bearer '+token
    req=urllib.request.Request(BASE+path,headers=headers,data=json.dumps(data).encode() if data is not None else None,method=method)
    try:
        with urllib.request.build_opener(urllib.request.ProxyHandler({})).open(req,timeout=85) as r:
            assert r.status==status,(path,r.status,status)
            b=r.read();return json.loads(b) if b else None
    except urllib.error.HTTPError as ex:
        assert ex.code==status,(path,ex.code,status)
def start(db,extra=None):
    with (OUT/'api.log').open('ab') as log:
        p=subprocess.Popen(['dotnet','/opt/h125/backend/api/AttendanceSystem.Api.dll','--contentRoot',str(W/'app')],env=env(db,extra),stdout=log,stderr=log)
    for _ in range(60):
        assert p.poll() is None,'API exited'
        try:
            with urllib.request.urlopen(os.environ['E2E_API']+'/health',timeout=2) as r:
                if r.status==200:return p
        except OSError:pass
        time.sleep(1)
    p.kill();p.wait();raise AssertionError('API startup timeout')
def stop(p):
    p.terminate()
    try:p.wait(timeout=15)
    except subprocess.TimeoutExpired:p.kill();p.wait()
def login():return request('/auth/login',data={'username':'h125-admin','password':PASSWORD})['token']
def status(t):return request('/license/status',t)['status']
def renewal(t,requestid=None,credential=OWNER,statuscode=200):
    return request('/license/renew',t,{'credential':credential,'requestId':requestid or str(uuid.uuid4())},status=statuscode)
def enroll():
    # Use a private PTY because production Setup requires an interactive masked owner secret.
    master,slave=pty.openpty()
    attrs=termios.tcgetattr(slave);attrs[3]&=~termios.ECHO;termios.tcsetattr(slave,termios.TCSANOW,attrs)
    logpath=OUT/'enrollment.log'
    with logpath.open('wb') as log:
        p=subprocess.Popen(['dotnet',SETUP,'license-integrity','enroll','--confirm-reviewed-claims'],
            stdin=slave,stdout=log,stderr=log,env=env(SOURCE))
    os.close(slave)
    try:
        deadline=time.monotonic()+30
        while b'Owner credential:' not in logpath.read_bytes():
            assert p.poll() is None and time.monotonic()<deadline,'enrollment prompt unavailable'
            time.sleep(.1)
        os.write(master,OWNER.encode()+b'\r')
        assert p.wait(timeout=30)==0,'owner enrollment failed'
    finally:
        if p.poll() is None:p.kill();p.wait()
        os.close(master)

# Existing valid legacy subscription, then explicitly reviewed enrollment, not silent migration.
p=start(SOURCE)
try:
    request('/public/onboarding/activate',data={'credential':OWNER,'requestId':str(uuid.uuid4())})
    admin=request('/public/onboarding/administrator',data={'username':'h125-admin','fullName':'Synthetic Admin','password':PASSWORD})['token']
    settings=request('/settings',admin)
    settings.update(companyName='Synthetic Protection',backupDirectory=str(BACK),backupCron='* * * * *',backupRetentionDays=1)
    request('/settings',admin,settings,'PUT')
    assert status(admin)=='Active'
finally:stop(p)
expiry=sql(SOURCE,'SELECT expires_at::text FROM subscriptions WHERE id=1')
os.environ['License__IntegrityRequired']='true'
os.environ['License__IntegrityKeyPath']=str(W/'integrity'/'integrity.key')
os.environ['License__IntegrityStatePath']=str(W/'integrity'/'integrity.seal')
enroll()
assert sql(SOURCE,"SELECT count(*) FROM app_settings WHERE key='LicenseIntegrityRequired'")=='1'
p=start(SOURCE)
try:
    admin=login();assert status(admin)=='Active'
    assert sql(SOURCE,'SELECT expires_at::text FROM subscriptions WHERE id=1')==expiry
    passed('legacy-enrollment')
    if MODE=='license':
        renewal(admin,credential='wrong-synthetic-credential',statuscode=400)
        assert sql(SOURCE,'SELECT expires_at::text FROM subscriptions WHERE id=1')==expiry
        req=str(uuid.uuid4());renewal(admin,req)
        actual=sql(SOURCE,'SELECT expires_at::text FROM subscriptions WHERE id=1')
        assert sql(SOURCE,f"SELECT expires_at = ('{expiry}'::timestamptz + interval '6 months') FROM subscriptions WHERE id=1")=='t'
        renewal(admin,req)
        assert sql(SOURCE,'SELECT expires_at::text FROM subscriptions WHERE id=1')==actual
        passed('owner-renewal-idempotent')
        sql(SOURCE,"UPDATE subscriptions SET expires_at=expires_at+interval '10 years' WHERE id=1")
        assert status(admin)=='IntegrityInvalid';renewal(admin,statuscode=503)
        sql(SOURCE,f"UPDATE subscriptions SET expires_at='{actual}'::timestamptz WHERE id=1")
        assert status(admin)=='Active'
        sql(SOURCE,f"UPDATE subscription_events SET new_expires_at=new_expires_at+interval '1 day' WHERE request_id='{req}'")
        assert status(admin)=='IntegrityInvalid'
        sql(SOURCE,f"UPDATE subscription_events SET new_expires_at=new_expires_at-interval '1 day' WHERE request_id='{req}'")
        assert status(admin)=='Active'
        passed('database-tamper-rejected')
finally:stop(p)
if MODE=='license':
    p=start(SOURCE,{'License__HardwareId':'b'*64})
    try:assert status(login())=='IntegrityInvalid'
    finally:stop(p)
    passed('machine-binding')
    # Current state must fail closed when an old DB claims snapshot is replayed.
    assert expiry!=actual
    sql(SOURCE,f"UPDATE subscriptions SET expires_at='{expiry}'::timestamptz WHERE id=1")
    p=start(SOURCE)
    try:assert status(login())=='IntegrityInvalid'
    finally:stop(p)
    passed('database-rollback-rejected')
    raise SystemExit(0)

# Backup group: paired media fixture, actual encrypted manual/scheduled/CLI paths.
subprocess.run(['psql','-X','-w','-d',SOURCE,'-f','/opt/h126/seed.psql'],check=True,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
photo_key=sql(SOURCE,"SELECT photo_storage_key FROM employees WHERE emp_code='PERF0001'")
snapshot_key=sql(SOURCE,"SELECT storage_key FROM attendance_snapshots")
def chunk(kind,data):return struct.pack('>I',len(data))+kind+data+struct.pack('>I',zlib.crc32(kind+data)&0xffffffff)
png=b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',1,1,8,2,0,0,0))+chunk(b'IDAT',zlib.compress(b'\x00\x20\x80\xc0'))+chunk(b'IEND',b'')
assert len(pathlib.PurePosixPath(photo_key).parts)==2 and not pathlib.PurePosixPath(photo_key).is_absolute() and '..' not in pathlib.PurePosixPath(photo_key).parts
assert len(pathlib.PurePosixPath(snapshot_key).parts)==1 and snapshot_key not in ('.','..')
photo=W/'storage/photos'/photo_key;photo.parent.mkdir(parents=True);photo.write_bytes(png)
snapshot=W/'storage/snapshots'/snapshot_key;snapshot.write_bytes(b'\xff\xd8\xff\xd9')
sql(SOURCE,f"UPDATE employees SET photo_size_bytes={len(png)} WHERE emp_code='PERF0001'")
def sha(f):return hashlib.sha256(f.read_bytes()).hexdigest()
expected_media={photo:sha(photo),snapshot:sha(snapshot)}
def fingerprint(db):
    tables=sql(db,"SELECT tablename FROM pg_tables WHERE schemaname='public' ORDER BY tablename").splitlines()
    result={}
    for t in tables:
        assert all(c.isalnum() or c=='_' for c in t)
        where=" WHERE key NOT LIKE 'LastBackup%'" if t=='app_settings' else ''
        result[t]=hashlib.sha256(sql(db,f'SELECT to_jsonb(x)::text FROM (SELECT * FROM "{t}"{where}) x ORDER BY 1').encode()).hexdigest()
    return result
def archive_check(f):
    assert f.parent==BACK and f.name.endswith('.dump.enc')
    with f.open('rb') as stream:assert stream.read(8)==b'ATTBKP01'
    assert f.stat().st_mode&0o077==0
def last():
    f=pathlib.Path(sql(SOURCE,"SELECT value FROM app_settings WHERE key='LastBackupPath'"));archive_check(f);return f
setup(SOURCE,'backup-key','create','--confirm-new-key')
key=pathlib.Path(os.environ['Backup__EncryptionKeyPath'])
assert key.stat().st_mode&0o077==0
historical=BACK/'attendance-20000101-000000-historical.dump';historical.write_bytes(b'historical sentinel')
os.utime(historical,(1,1))
p=start(SOURCE)
try:
    admin=login();request('/diagnostics/backup',admin,{'confirm':True,'reason':'Synthetic encryption rehearsal'})
    first=last()
finally:stop(p)
passed('encrypted-manual')
with (OUT/'worker.log').open('ab') as log:
    worker=subprocess.Popen(['dotnet','/opt/h125/backend/worker/AttendanceSystem.Worker.dll','--contentRoot',str(W/'app')],env=env(SOURCE),stdout=log,stderr=log)
try:
    before=set(BACK.glob('*.dump.enc'));deadline=time.monotonic()+100
    while time.monotonic()<deadline:
        assert worker.poll() is None
        if set(BACK.glob('*.dump.enc'))-before and sql(SOURCE,"SELECT value FROM app_settings WHERE key='LastBackupStatus'")=='success':break
        time.sleep(1)
    else:raise AssertionError('encrypted scheduled backup did not complete')
    archive_check(last());assert historical.read_bytes()==b'historical sentinel' and first.exists()
finally:stop(worker)
passed('encrypted-scheduled-preserves-history')
expected=fingerprint(SOURCE)
result['backup_ms']=setup(SOURCE,'backup');canonical=last();result['encrypted_bytes']=canonical.stat().st_size
assert fingerprint(SOURCE)==expected
passed('encrypted-pair')
for db in (DEST,LEGACY):subprocess.run(['createdb',db],check=True,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
before=fingerprint(DEST); safety=W/'safety';safety.mkdir(mode=0o700)
def restore(db,f,s,ok=True,extra=None,flags=()):
    return setup(db,'restore','--file',f,'--safety',s,'--confirm',*flags,ok=ok,extra=extra)
alternate=W/'incorrect'/'key'
setup(SOURCE,'backup-key','create','--confirm-new-key',extra={'Backup__EncryptionKeyPath':str(alternate)})
restore(DEST,canonical,safety/'wrong.dump.enc',ok=False,extra={'Backup__EncryptionKeyPath':str(alternate)})
restore(DEST,canonical,safety/'missing.dump.enc',ok=False,extra={'Backup__EncryptionKeyPath':str(W/'missing'/'key')})
corrupt=BACK/'corrupt.dump.enc';shutil.copyfile(canonical,corrupt)
with corrupt.open('r+b') as f:f.seek(-1,2);b=f.read(1);f.seek(-1,2);f.write(bytes([b[0]^1]))
restore(DEST,corrupt,safety/'corrupt.dump.enc',ok=False)
assert fingerprint(DEST)==before and not list(safety.iterdir())
passed('wrong-missing-corrupt-rejected-before-mutation')
# Simulate an authorized replacement key location, retaining exact original bytes.
external=W/'external';external.mkdir(mode=0o700);recovery=external/'recovery.key'
shutil.copyfile(key,recovery);recovery.chmod(0o600);key.unlink()
os.environ['Backup__EncryptionKeyPath']=str(recovery)
sql(DEST,'CREATE TABLE employees (sentinel integer); INSERT INTO employees VALUES (42)')
interrupted=fingerprint(DEST)
interrupt_while_locked(DEST,'ACCESS SHARE','pg_restore',sql,env(DEST),
    ['dotnet',SETUP,'restore','--file',str(canonical),'--safety',str(safety/'interrupted.dump.enc'),'--confirm'],OUT/'interruption.log')
assert fingerprint(DEST)==interrupted and all(sha(f)==h for f,h in expected_media.items())
assert (safety/'interrupted.dump.enc').read_bytes()[:8]==b'ATTBKP01'
sql(DEST,'DROP TABLE employees')
passed('interrupted-encrypted-restore')
for f in expected_media:f.unlink()
result['restore_ms']=restore(DEST,canonical,safety/'target.dump.enc')
assert fingerprint(DEST)==expected and all(sha(f)==h for f,h in expected_media.items())
assert (safety/'target.dump.enc').read_bytes()[:8]==b'ATTBKP01'
passed('external-key-restore-and-encrypted-safety')
p=start(DEST)
try:
    admin=login();assert status(admin)=='Active'
    renewal(admin);assert status(admin)=='Active'
finally:stop(p)
restore(DEST,canonical,safety/'rollback.dump.enc')
p=start(DEST)
try:assert status(login())=='IntegrityInvalid'
finally:stop(p)
passed('restore-cannot-rollback-renewal')
# Existing plaintext DB-only archives require deliberate legacy opt-in; no fallback on invalid encrypted containers.
legacy=BACK/'legacy.dump'
subprocess.run(['pg_dump','--format=custom','--file',str(legacy),SOURCE],check=True,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
restore(LEGACY,legacy,safety/'legacy-denied.dump.enc',ok=False,flags=('--database-only',))
assert not (safety/'legacy-denied.dump.enc').exists()
restore(LEGACY,legacy,safety/'legacy-accepted.dump.enc',flags=('--database-only','--allow-legacy-plaintext'))
assert fingerprint(LEGACY)==fingerprint(SOURCE)
passed('explicit-legacy-restore')
