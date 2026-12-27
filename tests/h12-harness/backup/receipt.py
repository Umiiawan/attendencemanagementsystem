"""Validate exact successful DR receipt; never treat missing/failed stages as acceptance."""
import hashlib,json,pathlib,sys
from resume import verify, STAGES
from checkpoint import load,reusable
files=('container-state.json','image-id','results.json','isolation.log','prior-stages.json','resume-stages.json')
stages={'manual-admin-backup','anonymous-and-user-denial','static-download-denial','scheduled-backup','retention','backup-and-restore','all-table-integrity','media-integrity','corruption-rejection','missing-archive-rejection','storage-failure','migration-compatibility','restored-auth-and-permissions','backup-pair-integrity','interrupted-backup-recovery','interrupted-restore-recovery','mandatory-safety-backup','restored-license-rbac'}
def sha(p): return hashlib.sha256(p.read_bytes()).hexdigest()
def check(run,out):
    assert out.parent==run and out.name.startswith('attempt.')
    state=json.loads((out/'container-state.json').read_text())
    assert state['Status']=='exited' and state['ExitCode']==0 and not state['OOMKilled']
    assert (out/'isolation.log').read_text()=='network-none disposable cluster; no attendance_dev\n'
    assert json.loads((out/'prior-stages.json').read_text())==verify(run.parent)
    result=json.loads((out/'results.json').read_text())
    resume=json.loads((out/'resume-stages.json').read_text())
    records=load(run,(out/'image-id').read_text().strip())
    assert resume=={'stages':reusable(records),'records':records} and result['reused_stages']==resume['stages']
    assert set(result['historical_stages'])==set(STAGES)
    assert set(result['stages'])==stages and all(v is True for v in result['stages'].values())
    assert result['backup_bytes']>0 and result['media_bytes']>0 and result['backup_ms']>0 and result['restore_ms']>0
    return {f:sha(out/f) for f in files}
if __name__=='__main__':
    run=pathlib.Path(sys.argv[2]).resolve()
    if sys.argv[1]=='record':
        out=pathlib.Path(sys.argv[3]).resolve(); hashes=check(run,out)
        tmp=run/'accepted.tmp'; tmp.write_text(json.dumps({'attempt':out.name,'hashes':hashes},indent=2)+'\n'); tmp.replace(run/'accepted.json')
    else:
        m=json.loads((run/'accepted.json').read_text()); assert check(run,run/m['attempt'])==m['hashes']
