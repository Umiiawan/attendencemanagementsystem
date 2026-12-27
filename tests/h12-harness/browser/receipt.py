import sys,json,pathlib,hashlib,re
root=pathlib.Path.cwd(); mode,marker,image=sys.argv[1:4];marker=pathlib.Path(marker)
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def receipt(p):
    assert p.resolve()==p and p.is_relative_to(root/'.config/logs/h12')
    s=json.loads((p/'container-state.json').read_text())
    assert s['Status']=='exited' and s['ExitCode']==0 and not s['OOMKilled']
    assert (p/'container-config.log').read_text()=='network=none\nprivileged=false\n'
    assert 'Disposable DB confirmed; no attendance_dev; no default routes.' in (p/'isolation.log').read_text()
    b=(p/'browser.log').read_text()
    assert not re.search(r'^\s*(FAIL|SKIP|BLOCKED)(\s|:)',b,re.M)
    count=len(re.findall(r'^\s*PASS(?:\s|:)',b,re.M));assert count>0
    assert (p/'suite-complete').is_file()
    return {'image':image,'path':str(p),'pass_lines':count,'hashes':{f.name:sha(f) for f in p.iterdir() if f.is_file()}}
if mode=='record':
    assert not marker.exists()
    m=receipt(pathlib.Path(sys.argv[4]));tmp=marker.with_suffix('.tmp');tmp.write_text(json.dumps(m,indent=2)+'\n');tmp.replace(marker)
else:
    m=json.loads(marker.read_text());assert m==receipt(pathlib.Path(m['path']))
print('Verified',m['pass_lines'],'explicit checks')
