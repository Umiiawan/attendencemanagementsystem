"""Verify the exact previous recovery source/image and 158 current-source observations."""
import hashlib,json,pathlib,subprocess,sys
root=pathlib.Path.cwd()
here=pathlib.Path(__file__).parent
r=root/'.config/logs/h12/h123j-local.40udaIJs'
previous=root/'tests/h12-harness/browser-recovery'
key='19c98fe8755135c20a2683df4e1a2f417df42b36e1a7f83667702d052872b529'
image='sha256:a806f8e9f1e4cfef9b84ba17590225787c95be85b28cc497bb9d1e9f1be8d1b7'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
subprocess.run([sys.executable,str(previous/'verify.py')],check=True)
h=hashlib.sha256(b'sha256:3c3256d2673189a0c40733469ad13c07e45e2d2a3278bf86212c6fe29065f3ca')
for f in sorted(previous.iterdir()):
    if f.is_file():
        assert not f.is_symlink()
        h.update(f.name.encode()+b'\0'+f.read_bytes())
assert h.hexdigest()==key
assert all(sha(root/f)==expected for f,expected in json.loads((here/'inputs.json').read_text()).items())
assert (r/'image-id').read_text().strip()==image
expected={'current-source':7,'h074-regression':14,'h074-worker-attendance':2,'h09-verified':5,'h094-dahua':14,'phase6':20,'sprint-c':34,'sprint-d':8,'sprint-e':3}
cache=root/'.config/h123j'/key
assert set(f.stem for f in cache.glob('*.json'))==set(expected)
for suite,count in expected.items():
    marker=cache/(suite+'.json')
    subprocess.run([sys.executable,'tests/h12-harness/browser/receipt.py','verify',str(marker),image],check=True)
    data=json.loads(marker.read_text())
    assert data['pass_lines']==count and pathlib.Path(data['path'])==r/suite
    assert f'{suite} PASS' in (r/'results.txt').read_text().splitlines()
assert sum(expected.values())==107
assert 'h09-discovery FAILED/BLOCKED exit=1' in (r/'results.txt').read_text().splitlines()
s=json.loads((r/'h09-discovery/container-state.json').read_text())
assert s['Status']=='exited' and s['ExitCode']==1 and not s['OOMKilled']
assert (r/'h09-discovery/container-config.log').read_text()=='network=none\nprivileged=false\n'
print('107 H12.3J + 51 H12.3I accepted current-source observations; exact prior image/source verified')
