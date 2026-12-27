"""Offline restore rejection tests: no pg_restore, DB connection or valid restore input."""
import hashlib,json,os,pathlib,subprocess,sys,tempfile,zipfile
root=pathlib.Path(__file__).resolve().parents[3]
sdk='/opt/homebrew/opt/dotnet@8/bin/dotnet'
dll=root/'tools/AttendanceSystem.Setup/bin/Debug/net8.0/AttendanceSystem.Setup.dll'
logroot=root/'.config/logs/h12/h126'
work=pathlib.Path(tempfile.mkdtemp(prefix='preflight.',dir=logroot))
os.chmod(work,0o700)
env=dict(os.environ,ConnectionStrings__Default='Host=127.0.0.1;Port=1;Database=h126_never_connect;Username=synthetic;Timeout=1',
    EmployeePhotoStorage__Path=str(work/'photos'),AttendanceSnapshotStorage__Path=str(work/'snapshots'))
dump=work/'synthetic.dump';dump.write_bytes(b'Not a database dump; intentionally invalid.')
archive=pathlib.Path(str(dump)+'.assets.zip')
payload=b'synthetic'
key='employee_photos/synthetic.png'
digest=lambda b:hashlib.sha256(b).hexdigest()
manifest={'Version':2,'DumpFileName':dump.name,'DumpBytes':dump.stat().st_size,'DumpSha256':digest(dump.read_bytes()),'AssetSha256':{key:digest(payload)}}
def zip_with(m, entries):
    with zipfile.ZipFile(archive,'w') as z:
        z.writestr('manifest.json',json.dumps(m))
        for name,b in entries:z.writestr(name,b)
def reject(case,expected,confirm=True):
    cmd=[sdk,str(dll),'restore','--file',str(dump),'--safety',str(work/'never-created.dump')]
    if confirm:cmd+=['--confirm']
    p=subprocess.run(cmd,env=env,cwd=work,capture_output=True,text=True,timeout=10)
    (work/(case+'.log')).write_text(p.stdout+p.stderr)
    assert p.returncode!=0 and expected in p.stdout+p.stderr,(case,p.returncode)
    assert not (work/'never-created.dump').exists() and not (work/'photos').exists()
    print(case+': PASS')
reject('confirmation','Restore refused: pass --confirm',False)
reject('missing-sidecar','matching image archive required')
zip_with(dict(manifest,DumpSha256='00'),[(key,payload)])
reject('wrong-dump-hash','database dump hash does not match')
zip_with(manifest,[(key,b'changed')])
reject('wrong-media-hash','payload hash mismatch')
zip_with(manifest,[('employee_photos/../bad.png',payload)])
reject('traversal','unsafe path')
zip_with(manifest,[(key,payload),('employee_photos/SYNTHETIC.png',payload)])
reject('duplicate-case-alias','duplicate destinations')
print('6 offline restore rejection checks PASS; no DB or PostgreSQL tool used.')
