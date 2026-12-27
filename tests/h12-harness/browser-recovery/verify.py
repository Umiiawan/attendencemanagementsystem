import pathlib,hashlib,json,subprocess,sys
r=pathlib.Path('.config/logs/h12/h123i-local.nPkRAUCR')
here=pathlib.Path(__file__).parent
key='a3a26ec5f9b6e0bd151dc15b02a46ba03f6af9bf930ff1235265253c928d68af'
image='sha256:3c3256d2673189a0c40733469ad13c07e45e2d2a3278bf86212c6fe29065f3ca'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
assert subprocess.check_output([sys.executable,'tests/h12-harness/browser/source-key.py'],text=True).strip()==key
m=json.loads((here/'inputs.json').read_text())
assert all(sha(pathlib.Path(f))==h for f,h in m.items())
assert (r/'image-id').read_text().strip()==image
for suite,count in {'h09-auth':14,'h09-fingerprinting':13,'h09-incomplete':2,'sprint-f':22}.items():
    marker=pathlib.Path('.config/h123i')/key/(suite+'.json')
    subprocess.run([sys.executable,'tests/h12-harness/browser/receipt.py','verify',str(marker),image],check=True)
    data=json.loads(marker.read_text())
    assert data['pass_lines']==count and pathlib.Path(data['path'])==pathlib.Path.cwd()/r/suite
    assert f'{suite} PASS' in (r/'results.txt').read_text().splitlines()
print('51 exact current-source checks verified; original image/context and unchanged source key verified')
