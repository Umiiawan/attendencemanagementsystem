"""Bounded interruption of a synthetic client's process group, not a database server."""
import os,pathlib,signal,subprocess,time,uuid

def group_members(pgid,proc_root=pathlib.Path('/proc')):
    """Linux process-group membership, excluding exited/zombie processes."""
    members={}
    for d in proc_root.iterdir():
        if not d.name.isdecimal():continue
        try:stat=(d/'stat').read_text()
        except (FileNotFoundError,ProcessLookupError):continue
        # comm is parenthesized and can contain spaces or parentheses.
        start=stat.index('(');end=stat.rindex(')');fields=stat[end+2:].split()
        if int(fields[2])==pgid and fields[0] not in ('Z','X','x'):
            members[int(d.name)]=stat[start+1:end]
    return members

def wait_until(predicate,seconds,message,clock=time.monotonic,sleep=time.sleep):
    deadline=clock()+seconds
    while True:
        value=predicate()
        if value:return value
        if clock()>=deadline:raise AssertionError(message)
        sleep(.2)

def interrupt_while_locked(db,mode,client,sql,env,command,logpath):
    assert (mode,client) in (('ACCESS EXCLUSIVE','pg_dump'),('ACCESS SHARE','pg_restore'))
    assert db.startswith(('h125_','h126_')) and env['PGHOST']=='127.0.0.1'
    tag='h126-lock-'+uuid.uuid4().hex
    locker=subprocess.Popen(['psql','-X','-w','-d',db,'-At','-v','ON_ERROR_STOP=1'],
        stdin=subprocess.PIPE,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,text=True,env=dict(env,PGAPPNAME=tag))
    proc=None;group_dead=False
    try:
        locker.stdin.write(f'BEGIN; LOCK TABLE employees IN {mode} MODE;\n');locker.stdin.flush()
        lockmode='AccessExclusiveLock' if mode=='ACCESS EXCLUSIVE' else 'AccessShareLock'
        def lock_pid():
            assert locker.poll() is None,'fixture lock client exited'
            return sql(db,f"SELECT a.pid FROM pg_stat_activity a JOIN pg_locks l ON a.pid=l.pid WHERE a.datname=current_database() AND a.application_name='{tag}' AND l.relation='employees'::regclass AND l.mode='{lockmode}' AND l.granted")
        locker_pid=wait_until(lock_pid,10,'fixture lock unavailable');assert locker_pid.isdecimal()
        with logpath.open('ab') as log:
            proc=subprocess.Popen(command,env=env,stdout=log,stderr=log,start_new_session=True)
        def blocked_pid():
            assert proc.poll() is None,'setup exited before proven interruption point'
            return sql(db,f"SELECT pid FROM pg_stat_activity WHERE datname=current_database() AND application_name='{client}' AND wait_event_type='Lock' AND {locker_pid}=ANY(pg_blocking_pids(pid))")
        backend=wait_until(blocked_pid,45,'expected PostgreSQL lock wait not observed');assert backend.isdecimal()
        # Identify the actual client inside our own process group before killing the group.
        assert client in group_members(proc.pid).values(),'locked client not found in owned process group'
        os.killpg(proc.pid,signal.SIGKILL);proc.wait(timeout=10)
        assert proc.returncode==-signal.SIGKILL
        wait_until(lambda:not group_members(proc.pid),10,'interrupted client group still has live processes')
        group_dead=True
        # PostgreSQL can retain a disconnected client backend during a lock wait.
        # Only after ALL owned client processes died, release the fixture lock so the
        # backend can observe the closed connection. No live client can send COMMIT.
        locker.stdin.write('ROLLBACK;\n\\q\n');locker.stdin.flush()
        assert locker.wait(timeout=10)==0,'fixture lock release failed'
        def disconnected():
            return sql(db,f'SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND pid={backend}')=='0'
        wait_until(disconnected,10,'interrupted PostgreSQL backend did not disconnect after lock release')
        with logpath.open('a') as log:log.write(f'Confirmed {client} fixture lock, owned group SIGKILL, lock release, backend disconnected.\n')
    finally:
        if proc is not None and not group_dead and (proc.poll() is None or group_members(proc.pid)):
            try:os.killpg(proc.pid,signal.SIGKILL)
            except ProcessLookupError:pass
            proc.wait(timeout=10)
        if locker.poll() is None:locker.terminate();locker.wait(timeout=10)
