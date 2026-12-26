"""Validate and bind the latest passed browser suites without printing secrets."""
import hashlib,json,pathlib,sys
root=pathlib.Path.cwd()
work=root/'.config/h123/legacy'
run=root/'.config/logs/h12/h123-local.RDqv0LlI'
def sha(p): return hashlib.sha256(p.read_bytes()).hexdigest()
def read_lines(p): return p.read_text().splitlines()
def evidence():
    results=read_lines(run/'results.txt')
    assert 'visual preserved=14 evidence=.config/logs/h12/h123-local.32HKaVUf/visual.log' in results
    for suite,count,fixture in [('onboarding',6,'bootstrap.mjs'),('live-rbac',4,'h117d-live-rbac.mjs')]:
        assert f'{suite} exit=0 explicit-pass-lines={count}' in results
        assert sum(x.startswith('PASS ') for x in read_lines(run/f'{suite}.log'))==count
        assert sha(run/'staged/frontend/e2e'/fixture)==sha(root/'frontend/e2e'/fixture)
    assert (run/'discovery-guard.log').read_text().strip()=='INSERT 0 1'
    assert (run/'cleanup.log').read_text().strip()
    assert not any((run/f).stat().st_mode&0o077 for f in ['results.txt','onboarding.log','live-rbac.log','cleanup.log'])
    return {'source_fingerprint':(root/'.config/h123/fingerprint').read_text().strip(),
      **{f:sha(run/f) for f in ['results.txt','onboarding.log','live-rbac.log','cleanup.log','discovery-guard.log']},
      'onboarding_fixture':sha(root/'frontend/e2e/bootstrap.mjs'),'rbac_fixture':sha(root/'frontend/e2e/h117d-live-rbac.mjs'),
      'visual_manifest':sha(root/'.config/h123/visual-resume.json')}
m=work/'accepted.json'
actual=evidence()
if sys.argv[1]=='record':
    assert not m.exists()
    m.write_text(json.dumps(actual,indent=2)+'\n')
else:
    assert json.loads(m.read_text())==actual,'Accepted suite evidence changed'
print('Preserved visual 14, onboarding 6 and RBAC 4 (24 checks).')
