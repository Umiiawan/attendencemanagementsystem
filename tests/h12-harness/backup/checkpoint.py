"""Resume independent gates only; database/media dependent steps need a fresh rehearsal."""
import hashlib,json,pathlib,sys
from resume import verify
GROUPS=(('scheduled-backup','retention'),('storage-failure',))
FILES=('results.json','container-state.json','image-id','isolation.log','prior-stages.json','resume-stages.json')
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def validate(run,record,image):
    name=record['attempt'];assert name.startswith('attempt.') and pathlib.Path(name).name==name
    out=run/name
    assert {f:sha(out/f) for f in FILES}==record['hashes']
    assert (out/'image-id').read_text().strip()==image
    assert (out/'isolation.log').read_text()=='network-none disposable cluster; no attendance_dev\n'
    state=json.loads((out/'container-state.json').read_text())
    assert state['Status']=='exited' and state['ExitCode']==1 and not state['OOMKilled']
    assert json.loads((out/'prior-stages.json').read_text())==verify(run.parent)
    return json.loads((out/'results.json').read_text())
def load(run,image):
    p=run/'partial.json';records=json.loads(p.read_text()) if p.exists() else {}
    for name,record in records.items():
        group=next(g for g in GROUPS if '+'.join(g)==name)
        result=validate(run,record,image)
        assert observed_group(result,group)
    return records
def observed_group(result,group):
    return all(result['stages'].get(s) is True and s not in result['reused_stages'] and s not in result.get('historical_stages',[]) for s in group)
def reusable(records):
    return sorted(s for group in GROUPS if '+'.join(group) in records for s in group)
if __name__=='__main__':
    action,run,out,image=sys.argv[1:];run=pathlib.Path(run).resolve();out=pathlib.Path(out).resolve()
    assert out.parent==run and out.name.startswith('attempt.')
    records=load(run,image)
    if action=='prepare':
        (out/'resume-stages.json').write_text(json.dumps({'stages':reusable(records),'records':records},sort_keys=True)+'\n')
    elif action=='record':
        if not all((out/f).is_file() for f in FILES):sys.exit(0)
        state=json.loads((out/'container-state.json').read_text())
        if state['ExitCode']!=1 or state['OOMKilled']:sys.exit(0)
        record={'attempt':out.name,'hashes':{f:sha(out/f) for f in FILES}}
        result=validate(run,record,image)
        assert result['reused_stages']==reusable(records)
        for group in GROUPS:
            if observed_group(result,group):
                records['+'.join(group)]=record
        tmp=run/'partial.tmp';tmp.write_text(json.dumps(records,sort_keys=True)+'\n');tmp.replace(run/'partial.json')
    else:raise AssertionError('unknown action')
