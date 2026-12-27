"""Fail-closed H12.5A historical/partial evidence validation; no runtime/network access."""
import hashlib, json, math, pathlib, sys

ROOT=pathlib.Path(__file__).resolve().parents[3]
OLD=ROOT/'.config/logs/h12/h125-local/a6f01bfbea52b7a602511e4c2ef4a2f8320e483548a18235bab2d2b172da8678'
MANIFEST=ROOT/'.config/h125a/evidence.json'
SCALES={100:'100.S51nxoRK',500:'500.4izVXpHR',1000:'1000.xA5cA8YA'}
HIST=['initial-sync-and-signalr','concurrent-replay-dedupe','fixture-offline','fixture-reconnect-and-hub-reconnect']
STAGES=['worker-scheduled-ingestion-and-dedupe','bounded-recompute','client-abort-and-api-responsive','lazy-route-smoke']
FILES=['api.log','container-state.json','results-status.txt','seed.log','migrate.log','query-plans.log','isolation.log','http.json','http.log','stability.json','stability.log','db-down.log','db-recovery.log','network.log','resources-before.txt','resources-after-http.txt','resources-after.txt']
CASES=['employee-list','employee-page-2','employee-search','dashboard','daily','monthly','monthly-preview','daily-preview','monthly-pdf','monthly-xlsx','daily-xlsx','daily-pdf','mixed-read','mixed-read']

def sha(p): return hashlib.sha256(p.read_bytes()).hexdigest()
def read(p): return json.loads(p.read_text())
def write(p,m):
    tmp=p.with_suffix('.tmp'); tmp.write_text(json.dumps(m,indent=2)+'\n'); tmp.replace(p)

def validate_history():
    m=read(MANIFEST); assert set(m['scenarios'])==set(map(str,SCALES))
    for n,name in SCALES.items():
        p=OLD/name; hashes=m['scenarios'][str(n)]; assert set(hashes)==set(FILES)
        assert all(sha(p/f)==h for f,h in hashes.items()), f'historical evidence changed: {n}'
        state=read(p/'container-state.json'); assert state['Status']=='exited' and state['ExitCode']==1 and not state['OOMKilled']
        assert (p/'results-status.txt').read_text().splitlines()==['http_exit=0','stability_exit=1','db_recovery_exit=0']
        rows=read(p/'http.json'); assert [r['case'] for r in rows]==CASES
        assert [r['requests'] for r in rows]==[20]*8+[3,3,3,1,40,40]
        assert [r['concurrency'] for r in rows]==[1]*12+[4,8]
        assert all(r['employees']==n and r['errors']==0 and r['error_rate']==0 and all(math.isfinite(r[k]) and r[k]>=0 for k in ('p50_ms','p95_ms','max_ms','throughput_rps')) for r in rows)
        obs=read(p/'stability.json'); assert obs['employees']==n and [x['name'] for x in obs['observations']]==HIST
        a,b,c,d=obs['observations']; assert a['unique_punches']==10 and b['persisted']==10 and d['hub_handshake'] is True
        assert read(p/'db-down.log')['authorized_data_available'] is False and read(p/'db-recovery.log')['authorized_data_available'] is True
        assert 'validation metadata defined on property \'IntervalSeconds\'' in (p/'api.log').read_text()
        assert 'schedule update failed' in (p/'stability.log').read_text()
    assert sha(OLD/'build.XmQBePlx/image-build.log')==m['build_log_sha256']
    assert sha(ROOT/'.config/h125a/patch/AttendanceSystem.Application.dll')==m['patch_sha256']
    assert sha(ROOT/'.config/h125a/validation.log')==m['validation_sha256']
    assert sha(ROOT/'src/AttendanceSystem.Application/DTOs/Devices/DeviceManagement.cs')==m['dto_sha256']
    assert sha(ROOT/'src/AttendanceSystem.Api/Reporting/ReportFileWriter.cs')==m['writer_sha256']
    return m

def observation_check(observations,start):
    assert [o['name'] for o in observations]==STAGES[start:start+len(observations)] and start+len(observations)<=len(STAGES)
    for o in observations:
        if o['name']==STAGES[0]: assert o['persisted']==11 and math.isfinite(o['elapsed_ms']) and o['elapsed_ms']>=0 and o['schedule_status']==200 and o['invalid_schedule_statuses']==[400,400]
        elif o['name']==STAGES[1]: assert o['days']==30 and math.isfinite(o['elapsed_ms']) and o['elapsed_ms']>=0

def check_attempt(p,n,image,completed,receipt=None):
    state=read(p/'container-state.json'); assert state['Status']=='exited' and not state['OOMKilled']
    assert read(p/'attempt.json')=={'employees':n,'image':image}
    assert read(p/'resume-input.json')=={'completed':completed}
    assert (p/'isolation.log').read_text()=='fresh disposable DB; discovery off; synthetic row counts verified\n'
    assert 'historical HTTP measurements not repeated' in (p/'bootstrap.log').read_text()
    result=read(p/'stability-resume.json'); assert result['employees']==n and result['fixture_records']==10
    obs=result['observations']; observation_check(obs,len(completed)); assert obs
    names=['container-state.json','attempt.json','resume-input.json','isolation.log','seed.log','bootstrap.log','stability-resume.json','stability.log']
    if len(completed)+len(obs)==4:
        assert state['ExitCode']==0
    if state['ExitCode']==0:
        assert (p/'complete').is_file() and len(completed)+len(obs)==4
        names+=['complete','results-status.txt']
    hashes={f:sha(p/f) for f in names}
    if receipt is not None: assert receipt==hashes, 'recovery evidence changed'
    return completed+[o['name'] for o in obs],hashes

def validate_progress(run,n,image):
    p=run/f'{n}.progress.json'; completed=[]; attempts=[]
    if p.exists():
        m=read(p); assert m['image']==image and m['historical_manifest']==sha(MANIFEST)
        for entry in m['attempts']:
            attempt=run/entry['name']; assert attempt.resolve().parent==run.resolve() and attempt.name.startswith(f'{n}.')
            completed,_=check_attempt(attempt,n,image,completed,entry['hashes']); attempts.append(entry)
        assert completed==m['completed']
    return completed,attempts

def main():
    validate_history()
    mode=sys.argv[1]
    if mode=='verify': print('Historical evidence verified: 42 HTTP cases, 750 requests, 12 stability observations, 3 DB recovery checks'); return
    run=pathlib.Path(sys.argv[2]).resolve(); n=int(sys.argv[3]); image=sys.argv[4]; assert n in SCALES
    completed,attempts=validate_progress(run,n,image)
    if mode=='status': print(len(completed)); return
    out=pathlib.Path(sys.argv[5]).resolve(); assert out.parent==run and out.name.startswith(f'{n}.')
    if mode=='prepare': write(out/'resume-input.json',{'completed':completed}); write(out/'attempt.json',{'employees':n,'image':image}); return
    assert mode=='record'
    if not (out/'stability-resume.json').exists(): print('No new completed stage'); return
    completed,hashes=check_attempt(out,n,image,completed)
    attempts.append({'name':out.name,'hashes':hashes})
    write(run/f'{n}.progress.json',{'image':image,'historical_manifest':sha(MANIFEST),'completed':completed,'attempts':attempts})
    print(f'{n}: {len(completed)} of 4 remaining stages accepted')

if __name__=='__main__': main()
