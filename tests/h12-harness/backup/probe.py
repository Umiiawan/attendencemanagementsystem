"""Synthetic DR probes. Only called in verified network-none container; never host DB."""
import hashlib,json,os,pathlib,shutil,subprocess,time,urllib.request,urllib.error,uuid,zipfile,struct,zlib
from fixtures import latest as find_latest, expired_pair
from interruptions import interrupt_while_locked as interrupt_probe
W=pathlib.Path(os.environ['H126_WORK']); OUT=pathlib.Path('/evidence')
SOURCE=os.environ['H126_SOURCE']; DEST=os.environ['H126_DEST']
assert pathlib.Path('/.dockerenv').exists() and SOURCE.startswith('h125_') and DEST.startswith('h126_') and SOURCE!=DEST
assert os.environ['PGHOST']=='127.0.0.1' and os.environ['E2E_API']=='http://127.0.0.1:5097'
assert (W/'isolation-ok').is_file()
BASE=os.environ['E2E_API']+'/api/v1'; BACK=W/'backups'
SETUP='/opt/h125/backend/setup/AttendanceSystem.Setup.dll'
prior=json.loads((OUT/'prior-stages.json').read_text())
assert prior['stages']==dict.fromkeys(('anonymous-and-user-denial','manual-admin-backup','static-download-denial','scheduled-backup','retention','storage-failure'),True)
reused=json.loads((OUT/'resume-stages.json').read_text())['stages']
assert set(reused)<=set(('scheduled-backup','retention','storage-failure'))
assert ('scheduled-backup' in reused)==('retention' in reused)
result={'stages':dict(prior['stages'],**dict.fromkeys(reused,True)), 'historical_stages':list(prior['stages']), 'reused_stages':reused}
def save():
    tmp=OUT/'results.tmp'; tmp.write_text(json.dumps(result,indent=2)+'\n'); tmp.replace(OUT/'results.json')
def passed(name): result['stages'][name]=True; save(); print(name,flush=True)
def env(db):
    assert db in (SOURCE,DEST)
    connection=os.environ['ConnectionStrings__Default']
    assert connection.count('Database='+SOURCE+';')==1 and connection.startswith('Host=127.0.0.1;Port=5432;')
    return dict(os.environ,ConnectionStrings__Default=connection.replace('Database='+SOURCE+';','Database='+db+';'))
def sql(db, statement):
    assert db in (SOURCE,DEST)
    return subprocess.check_output(['psql','-X','-w','-d',db,'-At','-v','ON_ERROR_STOP=1','-c',statement],stderr=subprocess.DEVNULL).decode().strip()
def setup(db,*args,ok=True,expected=None):
    path=OUT/'setup.log'
    offset=path.stat().st_size if path.exists() else 0
    with path.open('ab') as log:
        start=time.monotonic(); r=subprocess.run(['dotnet',SETUP,*args],env=env(db),stdout=log,stderr=log,timeout=120)
    assert (r.returncode==0)==ok, 'setup unexpected exit: '+args[0]
    if not ok:
        assert expected and r.returncode in (1,2)
        with path.open('rb') as log:
            log.seek(offset);assert expected.encode() in log.read(), 'setup rejected for unexpected reason'
    return (time.monotonic()-start)*1000
def interrupt_while_locked(db, mode, client, *args):
    assert db in (SOURCE,DEST)
    interrupt_probe(db,mode,client,sql,env(db),['dotnet',SETUP,*args],OUT/'interruption.log')

def decode_dump(dump):
    subprocess.run(['pg_restore','--file=/dev/null',str(dump)],check=True,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,timeout=60)

def verify_pair(dump):
    archive=pathlib.Path(str(dump)+'.assets.zip')
    decode_dump(dump)
    with dump.open('rb') as f:assert f.read(5)==b'PGDMP'
    with zipfile.ZipFile(archive) as z:
        manifest=json.loads(z.read('manifest.json'))
        assert manifest['Version']==2 and manifest['DumpFileName']==dump.name
        assert manifest['DumpBytes']==dump.stat().st_size and manifest['DumpSha256'].lower()==hashfile(dump)
        assets=manifest['AssetSha256']
        assert set(z.namelist())==set(assets)|{'manifest.json'} and len(z.namelist())==len(assets)+1
        assert all(hashlib.sha256(z.read(name)).hexdigest()==digest.lower() for name,digest in assets.items())
        assert all(not (item.flag_bits & 1) for item in z.infolist()) # documented unencrypted ZIP
    assert dump.stat().st_mode & 0o077 == 0 and archive.stat().st_mode & 0o077 == 0
    result['encryption_status']='application dump and ZIP unencrypted; storage encryption not tested'

def request(path,token=None,data=None,method=None,status=200,raw=False):
    h={'Content-Type':'application/json'}
    if token: h['Authorization']='Bearer '+token
    req=urllib.request.Request(BASE+path if path.startswith('/api/') is False else os.environ['E2E_API']+path,
        headers=h,data=json.dumps(data).encode() if data is not None else None,method=method)
    try:
        with urllib.request.build_opener(urllib.request.ProxyHandler({})).open(req,timeout=85) as r:
            assert r.status==status,(path,r.status,status)
            b=r.read()
            return b if raw or not b else json.loads(b)
    except urllib.error.HTTPError as ex:
        assert ex.code==status,(path,ex.code,status)
def start_api(db):
    log=(OUT/'api.log').open('ab')
    p=subprocess.Popen(['dotnet','/opt/h125/backend/api/AttendanceSystem.Api.dll','--contentRoot',str(W/'app')],env=env(db),stdout=log,stderr=log)
    log.close()
    for _ in range(60):
        assert p.poll() is None
        try:
            with urllib.request.urlopen(os.environ['E2E_API']+'/health',timeout=2) as r:
                if r.status==200:return p
        except OSError:pass
        time.sleep(1)
    raise RuntimeError('isolated API startup timeout')
def stop(p):
    p.terminate()
    try:p.wait(timeout=15)
    except subprocess.TimeoutExpired:p.kill();p.wait()
def login(name,password):
    return request('/auth/login',data={'username':name,'password':password})['token']
def hashfile(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def fingerprint(db):
    tables=sql(db,"SELECT tablename FROM pg_tables WHERE schemaname='public' ORDER BY tablename").splitlines()
    counts={}; hashes={}
    for t in tables:
        assert all(c.isalnum() or c=='_' for c in t)
        # Backup result metadata is written after the dump, and is deliberately not compared.
        where=" WHERE key NOT LIKE 'LastBackup%'" if t=='app_settings' else ''
        q=f'SELECT to_jsonb(x)::text FROM (SELECT * FROM "{t}"{where}) x ORDER BY 1'
        data=sql(db,q)
        counts[t]=int(sql(db,f'SELECT count(*) FROM "{t}"{where}'))
        hashes[t]=hashlib.sha256(data.encode()).hexdigest()
    return counts,hashes
def latest():return find_latest(BACK)

# Synthetic non-biometric media; use valid PNG and a structural JPEG storage fixture.
subprocess.run(['psql','-X','-w','-d',SOURCE,'-f','/opt/h126/seed.psql'],check=True,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
photo_key=sql(SOURCE,"SELECT photo_storage_key FROM employees WHERE emp_code='PERF0001'")
snapshot_key=sql(SOURCE,"SELECT storage_key FROM attendance_snapshots")
def chunk(kind,data):
    return struct.pack('>I',len(data))+kind+data+struct.pack('>I',zlib.crc32(kind+data)&0xffffffff)
png=b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',1,1,8,2,0,0,0))+chunk(b'IDAT',zlib.compress(b'\x00\x20\x80\xc0'))+chunk(b'IEND',b'')
assert len(pathlib.PurePosixPath(photo_key).parts)==2 and not pathlib.PurePosixPath(photo_key).is_absolute() and '..' not in pathlib.PurePosixPath(photo_key).parts
assert len(pathlib.PurePosixPath(snapshot_key).parts)==1 and snapshot_key not in ('.','..') and not pathlib.PurePosixPath(snapshot_key).is_absolute()
photo=W/'storage/photos'/photo_key
photo.parent.mkdir(parents=True);photo.write_bytes(png)
sql(SOURCE,f"UPDATE employees SET photo_size_bytes={len(png)} WHERE emp_code='PERF0001'")
snapshot=W/'storage/snapshots'/snapshot_key
snapshot.write_bytes(b'\xff\xd8\xff\xd9')
api=start_api(SOURCE)
try:
    request('/public/onboarding/activate',data={'credential':os.environ['H125_OWNER'],'requestId':str(uuid.uuid4())})
    admin=request('/public/onboarding/administrator',data={'username':'h125-admin','fullName':'Synthetic DR Admin','password':os.environ['H125_PASSWORD']})['token']
    settings=request('/settings',admin)
    settings.update(companyName='Synthetic DR',backupDirectory=str(BACK),backupCron='* * * * *',backupRetentionDays=1)
    request('/settings',admin,settings,'PUT')
    request('/users',admin,{'username':'h126-user','fullName':'Synthetic DR User','role':'user','password':os.environ['H126_USER_PASSWORD'],'permissions':['reports.view']},status=201)
    # New disposable state is required; accepted API authorization/static probes are not rerun.
finally:stop(api)
save()
if 'retention' not in result['stages']:
    # Establish a fresh retention prerequisite using the same backup service via Setup.
    setup(SOURCE,'backup')

    # Worker runs in the isolated namespace, disabled device and discovery settings; schedule is every minute.
    old=expired_pair(BACK)
    before=set(BACK.glob('attendance-*.dump'))
    with (OUT/'worker.log').open('ab') as log:
        worker=subprocess.Popen(['dotnet','/opt/h125/backend/worker/AttendanceSystem.Worker.dll','--contentRoot',str(W/'app')],env=env(SOURCE),stdout=log,stderr=log)
    try:
        deadline=time.monotonic()+95
        while time.monotonic()<deadline:
            assert worker.poll() is None
            if set(BACK.glob('attendance-*.dump'))-before and not old.exists() and sql(SOURCE,"SELECT value FROM app_settings WHERE key='LastBackupStatus'")=='success':break
            time.sleep(1)
        else:raise AssertionError('scheduled backup did not complete')
    finally:stop(worker)
    passed('scheduled-backup')
    assert not old.exists() and not pathlib.Path(str(old)+'.assets.zip').exists();passed('retention')

if 'storage-failure' not in result['stages']:
    # Deterministic filesystem failure, NOT an actual disk-full test.
    blocked=W/'not-directory';blocked.write_text('synthetic')
    sql(SOURCE,f"UPDATE app_settings SET value='{blocked}' WHERE key='BackupDirectory'")
    setup(SOURCE,'backup',ok=False,expected='Backup failed: storage or PostgreSQL client tool unavailable.')
    assert sql(SOURCE,"SELECT value FROM app_settings WHERE key='LastBackupStatus'")=='failed'
    sql(SOURCE,f"UPDATE app_settings SET value='{BACK}' WHERE key='BackupDirectory'")
    passed('storage-failure')

# Real process interruption before publication, while pg_dump is blocked by a synthetic lock.
published_before=set(BACK.glob('attendance-*.dump*'))
interrupt_while_locked(SOURCE,'ACCESS EXCLUSIVE','pg_dump','backup')
assert set(BACK.glob('attendance-*.dump*'))==published_before
# Subsequent canonical backup proves recovery; hidden hard-kill staging is not counted as published.

# Capture a quiescent database image; metadata keys are the only intentional post-backup difference.
counts,hashes=fingerprint(SOURCE)
required=('employees','departments','shifts','holiday_calendars','holidays','attendance_logs','attendance_summaries','employee_device_sync','devices','users','attendance_snapshots','device_notifications','audit_logs','app_settings','subscriptions','installation_state','__EFMigrationsHistory')
assert all(counts.get(t,0)>0 for t in required), 'missing required populated synthetic table'
result['table_counts']=counts
before=set(BACK.glob('attendance-*.dump'))
result['backup_ms']=setup(SOURCE,'backup')
assert sql(SOURCE,"SELECT value FROM app_settings WHERE key='LastBackupStatus'")=='success'
dump=pathlib.Path(sql(SOURCE,"SELECT value FROM app_settings WHERE key='LastBackupPath'"))
assert dump.parent==BACK and set(BACK.glob('attendance-*.dump'))-before=={dump} and dump==latest()
archive=pathlib.Path(str(dump)+'.assets.zip')
assert pathlib.Path(sql(SOURCE,"SELECT value FROM app_settings WHERE key='LastBackupAssetsPath'"))==archive
result['backup_bytes']=dump.stat().st_size;result['media_bytes']=archive.stat().st_size
verify_pair(dump);passed('backup-pair-integrity');passed('interrupted-backup-recovery')
expected_media={p:hashfile(p) for root in (W/'storage/photos',W/'storage/snapshots') for p in root.rglob('*') if p.is_file()}
assert set(expected_media)=={photo,snapshot}
subprocess.run(['createdb',DEST],check=True,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
# No other database exists outside this disposable cluster.
assert sql(DEST,'SELECT current_database()')==DEST
dest_before=fingerprint(DEST)
setup(DEST,'restore','--file',str(dump),'--confirm',ok=False,expected='provide a new --safety')
assert fingerprint(DEST)==dest_before
setup(DEST,'restore','--file',str(dump),'--safety',str(W/'unused-safety.dump'),ok=False,expected='pass --confirm')
assert fingerprint(DEST)==dest_before and not (W/'unused-safety.dump').exists()
bad=W/'bad';bad.mkdir();bad_dump=bad/dump.name;shutil.copyfile(dump,bad_dump)
setup(DEST,'restore','--file',str(bad_dump),'--safety',str(W/'unused-safety.dump'),'--confirm',ok=False,expected='matching image archive required')
assert fingerprint(DEST)==dest_before and not (W/'unused-safety.dump').exists();passed('missing-archive-rejection')
with zipfile.ZipFile(archive) as original,zipfile.ZipFile(str(bad_dump)+'.assets.zip','w') as changed:
    assert 'employee_photos/'+photo_key in original.namelist()
    for item in original.infolist():
        payload=original.read(item)
        if item.filename=='employee_photos/'+photo_key:payload=b'corrupt'
        changed.writestr(item,payload)
setup(DEST,'restore','--file',str(bad_dump),'--safety',str(W/'unused-safety.dump'),'--confirm',ok=False,expected='payload hash mismatch')
assert fingerprint(DEST)==dest_before and not (W/'unused-safety.dump').exists()
shutil.copyfile(archive,str(bad_dump)+'.assets.zip')
with bad_dump.open('r+b') as f:f.truncate(128)
setup(DEST,'restore','--file',str(bad_dump),'--safety',str(W/'unused-safety.dump'),'--confirm',ok=False,expected='archive manifest does not match this database dump')
assert fingerprint(DEST)==dest_before and not (W/'unused-safety.dump').exists();passed('corruption-rejection')
# Safety path that already exists must be rejected without touching destination.
occupied=W/'occupied-safety.dump';occupied.write_bytes(b'synthetic sentinel')
setup(DEST,'restore','--file',str(dump),'--safety',str(occupied),'--confirm',ok=False,expected='provide a new --safety')
assert occupied.read_bytes()==b'synthetic sentinel' and fingerprint(DEST)==dest_before
# A preexisting synthetic table makes transactional DROP/restore wait after the safety dump.
sql(DEST,'CREATE TABLE employees (sentinel integer); INSERT INTO employees VALUES (42)')
interrupted_before=fingerprint(DEST)
interrupted_safety=W/'interrupted-safety.dump'
interrupt_while_locked(DEST,'ACCESS SHARE','pg_restore','restore','--file',str(dump),'--safety',str(interrupted_safety),'--confirm')
assert fingerprint(DEST)==interrupted_before
assert {p:hashfile(p) for p in expected_media}==expected_media
decode_dump(interrupted_safety)
sql(DEST,'DROP TABLE employees')
assert fingerprint(DEST)==dest_before
# Simulate source loss: exact synthetic source name only, in verified network-none cluster.
assert SOURCE.startswith('h125_') and SOURCE!=DEST
subprocess.run(['dropdb',SOURCE],check=True,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
for p in expected_media:p.unlink()
result['restore_ms']=setup(DEST,'restore','--file',str(dump),'--safety',str(W/'target-safety.dump'),'--confirm')
decode_dump(W/'target-safety.dump')
assert (W/'target-safety.dump').stat().st_mode & 0o077 == 0
passed('mandatory-safety-backup');passed('interrupted-restore-recovery');passed('backup-and-restore')
assert fingerprint(DEST)==(counts,hashes);passed('all-table-integrity')
assert {p:hashfile(p) for root in (W/'storage/photos',W/'storage/snapshots') for p in root.rglob('*') if p.is_file()}==expected_media
passed('media-integrity')
setup(DEST,'migrate')
assert fingerprint(DEST)==(counts,hashes);passed('migration-compatibility')
api=start_api(DEST)
try:
    admin=login('h125-admin',os.environ['H125_PASSWORD']);user=login('h126-user',os.environ['H126_USER_PASSWORD'])
    request('/diagnostics',admin);request('/diagnostics',user,status=403)
    request('/license/status',admin);request('/license/status',user,status=403)
    request('/license/hwid',user,status=403);request('/license/history',user,status=403)
    request('/license/access-state',user);passed('restored-license-rbac')
    # Reports permission remains functional; matching monthly totals are based on canonical rows.
    monthly=request('/attendance/monthly?year=2026&month=11',admin)
    assert monthly['total']==100 and len(monthly['rows'])==100 and all(r['recordedDays']==30 and r['presentDays']==24 and r['absentDays']==6 and r['workMinutes']==11520 for r in monthly['rows'])
    request('/reports/monthly/preview?from=2026-11-01&to=2026-11-30&pageSize=25',user)
    result['monthly_totals']={'employees':100,'recorded_days':3000,'present_days':2400,'absent_days':600,'work_minutes':1152000}
    passed('restored-auth-and-permissions')
finally:stop(api)
save()
