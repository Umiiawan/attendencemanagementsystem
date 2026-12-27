"""Independent retention fixture helpers, shared by runtime and offline regression."""
import pathlib,shutil,os

def latest(back):
    dumps=sorted(back.glob('attendance-*.dump'),key=lambda p:p.stat().st_mtime_ns)
    assert dumps and pathlib.Path(str(dumps[-1])+'.assets.zip').is_file()
    return dumps[-1]

def expired_pair(back):
    # Resolve the pair before creating either destination. Never select a half-copied fixture.
    source=latest(back)
    old=back/'attendance-20000101-000000.dump'
    sidecar=pathlib.Path(str(old)+'.assets.zip')
    assert not old.exists() and not sidecar.exists()
    shutil.copyfile(str(source)+'.assets.zip',sidecar)
    shutil.copyfile(source,old)
    os.utime(old,(1,1));os.utime(sidecar,(1,1))
    return old
