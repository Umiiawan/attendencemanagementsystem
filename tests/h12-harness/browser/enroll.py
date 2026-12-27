import os, pathlib,pty,termios,subprocess,time
w=pathlib.Path('/tmp/h123')
assert (w/'isolation-ok').is_file() and pathlib.Path('/.dockerenv').is_file()
assert os.environ['E2E_DB'].startswith('h123_')
env=dict(os.environ,License__IntegrityRequired='true',License__IntegrityKeyPath=str(w/'integrity/key'),License__IntegrityStatePath=str(w/'integrity/seal'))
master,slave=pty.openpty()
attrs=termios.tcgetattr(slave);attrs[3]&=~termios.ECHO;termios.tcsetattr(slave,termios.TCSANOW,attrs)
logpath=pathlib.Path('/evidence/enrollment.log')
with logpath.open('wb') as log:
    p=subprocess.Popen(['dotnet','/opt/backend/setup/AttendanceSystem.Setup.dll','license-integrity','enroll','--confirm-reviewed-claims'],stdin=slave,stdout=log,stderr=log,env=env)
os.close(slave)
try:
    deadline=time.monotonic()+30
    while b'Owner credential:' not in logpath.read_bytes():
        assert p.poll() is None and time.monotonic()<deadline
        time.sleep(.1)
    os.write(master,os.environ['H123_OWNER'].encode()+b'\r')
    assert p.wait(timeout=30)==0
    (w/'integrity-enrolled').touch()
finally:
    if p.poll() is None: p.kill();p.wait()
    os.close(master)
