"""Validate accepted evidence without executing any accepted test."""
import hashlib,json,pathlib,sys
root=pathlib.Path.cwd()
key='6eda61bb812b4d56dce3378c2f905232b422e9b54522651003f451867a5f76de'
base=root/'.config/logs/h12'
security=base/'h127a-local'/key
image='sha256:b8294807e3bb1fb42554fb66f67953dd9aa767522e3988c85ef72a9ff0da9350'
def sha(p): return hashlib.sha256(p.read_bytes()).hexdigest()
p=root/'.config/h127a/fingerprint.json'
assert sha(p)==key
assert all(sha(root/f)==h for f,h in json.loads(p.read_text()).items())
expected={'license':{'legacy-enrollment','owner-renewal-idempotent','database-tamper-rejected','machine-binding','database-rollback-rejected'},'backup':{'legacy-enrollment','encrypted-manual','encrypted-scheduled-preserves-history','encrypted-pair','wrong-missing-corrupt-rejected-before-mutation','interrupted-encrypted-restore','external-key-restore-and-encrypted-safety','restore-cannot-rollback-renewal','explicit-legacy-restore'}}
for group, stages in expected.items():
    receipt=json.loads((security/group/'accepted.json').read_text())
    d=security/group/receipt['attempt']
    assert set(receipt['hashes'])=={p.name for p in d.iterdir() if p.is_file()}
    assert all(sha(d/f)==h for f,h in receipt['hashes'].items())
    r=json.loads((d/'results.json').read_text()); s=json.loads((d/'state.json').read_text())
    assert r['mode']==group and set(r['stages'])==stages and all(v is True for v in r['stages'].values())
    assert s['Status']=='exited' and s['ExitCode']==0 and not s['OOMKilled']
    assert (d/'image-id').read_text().strip()==image
    assert (d/'isolation.log').read_text()=='network-none disposable cluster; no attendance_dev\n'
    print(group, len(stages), 'accepted')
# Earlier evidence stays historical; source changes are not ignored for new runs.
old=base/'h123c-local.S29mHQW6'
marker=base/'h123c-passed-658230dd2740e5c872c97ec7a8eae2b22ff98652608aa40fc870c1b07b37f928/sprint-a.json'
m=json.loads(marker.read_text()); d=root/m['path']
assert d==old/'sprint-a'
assert m['image']=='sha256:74bddbbad3e2fb121ac1b2f519c2c4cb3d4560ce9a0f5aa1e0ff5efa52560e6d'
assert all(sha(d/f)==h for f,h in m['hashes'].items())
assert sum(x.startswith('PASS ') for x in (d/'browser.log').read_text().splitlines())==9
assert 'container_exit=0' in (d/'exit-codes.log').read_text().splitlines()
print('Preserved Sprint A nine historical checks')

visual=json.loads((root/'.config/h123/visual-resume.json').read_text())
log=root/visual['log']
assert sha(log)==visual['log_sha256'] and sha(log.parent/'results.txt')==visual['results_sha256']
assert sha(log.parent/'staged/frontend/e2e/h11-visual.mjs')==visual['visual_sha256']
assert sum(x.startswith('PASS ') for x in log.read_text().splitlines())==14
assert 'visual exit=0 explicit-pass-lines=14' in (log.parent/'results.txt').read_text().splitlines()
print('Preserved visual fourteen historical checks; current dist is intentionally different')
dr=json.loads((base/'h127/dr-verified.json').read_text())
drdir=base/'h126-local'/dr['key']
assert all(sha(drdir/f)==h for f,h in dr['file_hashes'].items())
print('Preserved',len(dr['file_hashes']),'historical DR evidence file hashes')
