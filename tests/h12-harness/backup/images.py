"""Select verified local image ancestry; rebuild only DR overlay from pinned artifacts."""
import hashlib,json,pathlib,re,shutil,subprocess,sys,tempfile
from resume import BASE,OLD_KEY,OLD_IMAGE,SOURCE,LATEST_KEY,LATEST_IMAGE

# Nearest ancestor first. Every accepted ID is from protected build/recovery evidence.
ANCESTORS=(
    ('dr',LATEST_IMAGE,'h126.key',LATEST_KEY),
    ('dr',OLD_IMAGE,'h126.key',OLD_KEY),
    ('h125b',BASE,'h125b.key','85547deb6dc6d9c945fc7e9afe7678840a04b2e7fc1f17f43b99b026d11ae6c2'),
    ('h125a','sha256:c61e260f4a74605446f0338a908fd98b519378534c96967c2e7667fcb4c2a1cd','h125a.key','e5474f38f71f85e2a3cf341ca16859e1bf6803ffcb146f1abcf70eecd480a3e7'),
    *tuple(('h125','sha256:'+i,'h125.key','a6f01bfbea52b7a602511e4c2ef4a2f8320e483548a18235bab2d2b172da8678') for i in (
        '4890882d61c111e9e3c3a1be06969fb4dcf7c1d63c8bf5af2317332b0e2b1951',
        '5a990b887b08ff303d866b1e8cdab97ef54100ea3c0d46cee643cd4a3587877b',
        'a890d644378f21c9a2a0ea197a561a450455225136faaa2f4aef3443f5eb5899')),
    ('legacy','sha256:9ef3c47cce2adc543c1a97e68d19cf301696ab82928634e42e6109b5d1806fb2','h123.legacy.key','549e6f52003753cb4412d642c8a5954159441918672f7515b862fb5c2cc65e11'),
)
DLLS={
    'AttendanceSystem.Api.dll':'d553c84362249afe86f38c901673bfb77faa69faba9eda6e5d60dcfab7e55380',
    'AttendanceSystem.Infrastructure.dll':'a20b820c6804bf9aa26240c86d2f7665e19d611d18db45a02d2d3ede88b0cb16',
    'AttendanceSystem.Setup.dll':'a094282e1a964b504324dc6b099313864f4aedf3f936ba26f48630ca7cdfaa4d',
}
APP_HASH='6f20add330af35c1e57b620f56d1396b6f207ddc4db9e9cb44974e06da49b9da'
LEGACY_TREE='4baf555c521c7cb44794f053fab9e34eb874f72976d51cc300d35c2cc34c06b4'
HARNESS=pathlib.Path('tests/h12-harness/backup')

def inspect(d,ref):
    r=subprocess.run([*d,'image','inspect',ref],capture_output=True,text=True)
    if r.returncode:
        # Only genuine absence may trigger fallback; daemon or permission failures stop.
        if 'No such image' in r.stderr or 'No such object' in r.stderr:return None
        raise RuntimeError('Docker image inspection failed (not a missing-image response).')
    items=json.loads(r.stdout);assert len(items)==1
    return items[0]

def valid(info,image,label,value):
    return info is not None and info['Id']==image and info['Os']=='linux' and info['Architecture']=='arm64' and (info['Config'].get('Labels') or {}).get(label)==value

def select(d):
    for mode,image,label,value in ANCESTORS:
        info=inspect(d,image)
        if info is None:continue
        if not valid(info,image,label,value):raise RuntimeError('Verified ancestor identity or labels differ.')
        return mode,image,label,value
    raise RuntimeError('No verified cached runtime ancestor remains; restore the original local image cache before retrying. No network pull attempted.')

def local_ref(d,ancestor):
    mode,image,label,value=ancestor
    # A local digest-qualified alias also handles untagged images. Never overwrite a different image.
    preferred='h126-dr:'+value[:24] if mode=='dr' else 'h126-local-base:'+image.removeprefix('sha256:')
    info=inspect(d,preferred)
    if info is None:
        subprocess.run([*d,'image','tag',image,preferred],check=True,stdout=subprocess.DEVNULL)
    if not valid(inspect(d,preferred),image,label,value):raise RuntimeError('Local base tag does not match verified ancestor.')
    return preferred

def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def checked_copy(src,dest,digest):
    if not src.is_file() or src.is_symlink() or sha(src)!=digest:raise RuntimeError('Cached artifact missing or altered: '+src.name)
    shutil.copyfile(src,dest)
    assert sha(dest)==digest

def legacy_context(root,context):
    src=root/'h125-local/a6f01bfbea52b7a602511e4c2ef4a2f8320e483548a18235bab2d2b172da8678/build.XmQBePlx/context'
    paths=[]
    for n in ('backend','dist','seed.psql','network_guard.py'):
        p=src/n;paths.extend(p.rglob('*') if p.is_dir() else [p])
    h=hashlib.sha256()
    for p in sorted(paths):
        assert not p.is_symlink()
        if p.is_file():
            assert not p.name.startswith('appsettings')
            h.update(str(p.relative_to(src)).encode()+b'\0'+hashlib.sha256(p.read_bytes()).digest())
    if h.hexdigest()!=LEGACY_TREE:raise RuntimeError('Cached portable runtime content differs.')
    for n in ('backend','dist','seed.psql','network_guard.py'):
        p=src/n
        if p.is_dir():shutil.copytree(p,context/n)
        else:shutil.copyfile(p,context/('performance-seed.psql' if n=='seed.psql' else n))
    return ['COPY backend /opt/h125/backend','COPY dist /opt/h125/dist','COPY performance-seed.psql /opt/h125/seed.psql','COPY network_guard.py /opt/h125/']

def context_dockerfile(root,context,ancestor,ref,key):
    mode,image,_,_=ancestor
    lines=['FROM '+ref]
    if mode=='legacy':lines+=legacy_context(root,context)
    if mode in ('legacy','h125'):
        checked_copy(pathlib.Path('.config/h125a/patch/AttendanceSystem.Application.dll'),context/'AttendanceSystem.Application.dll',APP_HASH)
        for p in ('api','worker','setup'):lines.append('COPY AttendanceSystem.Application.dll /opt/h125/backend/'+p+'/')
    if mode!='dr':
        original=root/'h126-local'/OLD_KEY/'build.TkleI0sN/context'
        for name,digest in DLLS.items():checked_copy(original/name,context/name,digest)
        for p in ('api','worker','setup'):lines.append('COPY AttendanceSystem.Infrastructure.dll /opt/h125/backend/'+p+'/')
        lines+=['COPY AttendanceSystem.Api.dll /opt/h125/backend/api/','COPY AttendanceSystem.Setup.dll /opt/h125/backend/setup/']
    for n in ('runtime.sh','probe.py','seed.psql','fixtures.py','interruptions.py'):shutil.copyfile(HARNESS/n,context/n)
    lines+=['COPY runtime.sh probe.py seed.psql fixtures.py interruptions.py /opt/h126/',f'LABEL h126.key="{key}" h126.parent="{image}" h126.source="{SOURCE}"']
    (context/'Dockerfile').write_text('\n'.join(lines)+'\n')

def final_valid(info,key):
    labels=info['Config'].get('Labels') or {}
    return (re.fullmatch(r'sha256:[0-9a-f]{64}',info['Id']) and info['Os']=='linux' and info['Architecture']=='arm64'
            and labels.get('h126.key')==key and labels.get('h126.source')==SOURCE and labels.get('h126.parent') in {a[1] for a in ANCESTORS})

def ensure(d,key,run):
    assert re.fullmatch('[0-9a-f]{64}',key)
    tag='h126-dr:'+key[:24]
    info=inspect(d,tag)
    if info is not None:
        if not final_valid(info,key):raise RuntimeError('Existing DR overlay tag is incompatible; no overwrite.')
        return info['Id']
    ancestor=select(d);ref=local_ref(d,ancestor)
    stage=pathlib.Path(tempfile.mkdtemp(prefix='build.',dir=run));ctx=stage/'context';ctx.mkdir()
    context_dockerfile(run.parent.parent,ctx,ancestor,ref,key)
    # Recheck the local base immediately before building; no pull or networked RUN.
    if not valid(inspect(d,ref),*ancestor[1:]):raise RuntimeError('Verified ancestor changed before build.')
    with (stage/'image.log').open('wb') as log:
        r=subprocess.run([*d,'build','--network','none','--pull=false','--platform','linux/arm64','-t',tag,str(ctx)],stdout=log,stderr=log)
    if r.returncode:raise RuntimeError('Isolated DR image build failed; inspect protected image.log.')
    info=inspect(d,tag)
    if info is None or not final_valid(info,key) or info['Config']['Labels']['h126.parent']!=ancestor[1]:raise RuntimeError('Built DR image identity/labels mismatch.')
    (stage/'image-provenance.json').write_text(json.dumps({'mode':ancestor[0],'parent':ancestor[1],'image':info['Id'],'key':key,'source':SOURCE})+'\n')
    print('Verified local DR ancestor: '+ancestor[0],file=sys.stderr)
    return info['Id']

if __name__=='__main__':
    try:print(ensure(['docker','--context',sys.argv[1]],sys.argv[2],pathlib.Path(sys.argv[3])))
    except (RuntimeError,AssertionError,OSError,subprocess.SubprocessError,ValueError) as e:
        print('STOP: '+str(e),file=sys.stderr);sys.exit(2)
