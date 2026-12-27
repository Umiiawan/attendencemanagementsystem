"""Pinned H12.6A evidence and source identity; no protected contents are emitted."""
import hashlib,json,pathlib,subprocess,sys
BASE='sha256:c4fce25044dd449ebbde7f14c30bc6dc73356addba55b7ff571147f26aa2cb22'
OLD_KEY='2e88b57be39a1d70185932458fc35f9a2651e8dcac1b7589f867f6f05a9b3240'
OLD_IMAGE='sha256:82ddf1974666699dbd60fdf2224aa0a8926af45325833914d60c1dcf964044da'
SOURCE='52888e774b171a5c25199ef1b9b383371b0b27381a6ab7c62205e16aec692ab6'
ORIGINAL_STAGES=('anonymous-and-user-denial','manual-admin-backup','static-download-denial')
STAGES=ORIGINAL_STAGES+('scheduled-backup','retention','storage-failure')
LATEST_KEY='7450f0a4593c0b44c4532565fe9932d586852f94bcc70345fe747912868c8cdf'
LATEST_IMAGE='sha256:eea90c9c18fbaef487751fcd300027fbd7835592b26ee41824ba63b74148451e'
HASHES={
 'container-state.json':'0295c51574e9483ead89fe6a369cd2d33f2ad06d79d525225d1871857c80418e',
 'image-id':'f0635492b3f32b9502e523297adf680c2b1b2ac92eefe07d3d1d20af2b9717f7',
 'results.json':'6faeb766c30a06a42d626af52cec4f9e68905e7e5458ae92004a60da87ceae44',
 'isolation.log':'316e9964ff462dfe1b1ee2fc06265bbc5f9f0090d82b3dab22e9c714de079174',
 'container.log':'4f0dd5ae5ae6a8ebbdb34145d3e50bf0313df7ea96c7994d4a889a0436039dd9',
 'seed.log':'0a95fe792bfcac6585a67347e4c0cdaf2fbb0fb33416d3914bd1b43d7de8f2a4',
 'migrate.log':'21544a5a94585adb0f466aa5839c570920baca5c40ff0c450a8ba67a35bbab1c',
 'network.log':'804fe0f9dfc2d72c300050417cf3873b6e5c71fe2fb187dbe4936452e4ef932e',
 'api.log':'b3bb8a84b75afe4e6aa3f3f1f3bcb9840df320e4c48160b6250db65115d7a698',
}
def source_key():
    h=hashlib.sha256(BASE.encode())
    paths=set(subprocess.check_output(['git','ls-files','-z','--','src','tools','global.json']).decode().split('\0'))
    paths.update(subprocess.check_output(['git','ls-files','--others','--exclude-standard','-z','--','src','tools']).decode().split('\0'))
    for name in sorted(paths):
        p=pathlib.Path(name)
        if name and p.is_file() and p.suffix in ('.cs','.csproj','.png','.json','.sh','.py','.psql') and (p.suffix!='.json' or name=='global.json'):
            h.update(name.encode()+b'\0'+hashlib.sha256(p.read_bytes()).digest())
    return h.hexdigest()
def verify_original(logroot):
    assert source_key()==SOURCE, 'Application source changed; historical acceptance cannot be reused.'
    p=pathlib.Path(logroot)/OLD_KEY/'attempt.au6wNdsp'
    assert all(hashlib.sha256((p/f).read_bytes()).hexdigest()==h for f,h in HASHES.items()), 'Historical evidence changed.'
    state=json.loads((p/'container-state.json').read_text())
    assert state['Status']=='exited' and state['ExitCode']==1 and not state['OOMKilled']
    assert json.loads((p/'results.json').read_text())['stages']==dict.fromkeys(ORIGINAL_STAGES,True)
    assert (p/'image-id').read_text().strip()==OLD_IMAGE
    return {'source_key':SOURCE,'image_id':OLD_IMAGE,'attempt':f'{OLD_KEY}/attempt.au6wNdsp','stages':dict.fromkeys(ORIGINAL_STAGES,True),'hashes':HASHES}
LATEST_HASHES={
 'attempt.sNGxS6Gr/api.log':'3f05bc161cc0406072e60d074eb36168b3d3eb153b2ebd8d6037805a65720c3f',
 'attempt.sNGxS6Gr/container-state.json':'24f62dae9d053d610bda38b4302785869fec34c8ec1971219eb12ce1f5e41624',
 'attempt.sNGxS6Gr/container.log':'7fe8040f9b8410def8a60699f00ed67c10becc7fc2657dcfbb19458f957340ba',
 'attempt.sNGxS6Gr/discovery-disabled.log':'2344f06a3effe34d8d7acd1c967f579fbc2a25060cc9b1424c6367b34a3de777',
 'attempt.sNGxS6Gr/image-id':'ac356c22d5453de5fa67ea4cce41ef064f0da9392254ba3eac7dfbcb2667a9c6',
 'attempt.sNGxS6Gr/interruption.log':'c3e95f7c9f1e8e0e647e6c3df0ab9f809de5ab40bdaafaab29bc897e2f090b3a',
 'attempt.sNGxS6Gr/isolation.log':'316e9964ff462dfe1b1ee2fc06265bbc5f9f0090d82b3dab22e9c714de079174',
 'attempt.sNGxS6Gr/migrate.log':'d07023b37ef30c9dc6b6c71c6a1dbdd3174ef2fa07b938fd6fe7538f4886a32c',
 'attempt.sNGxS6Gr/network.log':'6394d2eb4217d1095975490757bd25733194798467261104e46a530d1432a9c0',
 'attempt.sNGxS6Gr/postgres.log':'ec5f72d2cacc40f7813b662dfec0b2481b7e3bc774a52e3b7ef0eee6f2101a3c',
 'attempt.sNGxS6Gr/prior-stages.json':'6e2d17d8585c779d5912b23d18ea6c18614e2dbc39312e97f178e986f6c98972',
 'attempt.sNGxS6Gr/results.json':'c4314e186e6925e209d6526d5477f2061a8c2d55b91901c67d96a27f58ed8d08',
 'attempt.sNGxS6Gr/resume-stages.json':'e1f700e1f137ee92bc8d3ea95465808cc091f51be7c0a7daa401ccdac7a1e1e4',
 'attempt.sNGxS6Gr/seed.log':'0a95fe792bfcac6585a67347e4c0cdaf2fbb0fb33416d3914bd1b43d7de8f2a4',
 'attempt.sNGxS6Gr/setup.log':'e0eab81d2f604af28ad14c935e211866c7597839aa7956b21dd92f829e7f4273',
 'attempt.sNGxS6Gr/worker.log':'603bfae4b59a842a90de7f2a7575196dee389ac0b271616db8523581fc5a7f63',
 'partial.json':'a440d970876fd1485cdd3e8b2592909656e4d9353e5e29cce74a0563e1f329ed',
 'build.y8k2vynb/image-provenance.json':'f9edbf73fb4ba8726fd3dfc53040d5d8b08decbabc5d9d136eb202b2d4c42e85',
 'build.y8k2vynb/image.log':'3fbdf5bc4a7474fcb892d501e32964aaee06248dac0ab4ac35b73dcdaf073c11',
 'build.y8k2vynb/context/seed.psql':'38fb4bf47e1f4fc1d39340c0e7d265241814605595b0f2ddd36234f92f53f711',
 'build.y8k2vynb/context/Dockerfile':'5ac81767740fff4598a1e5451fd51fdc7bb5b0aea3a33441e1c2dee5c9237242',
 'build.y8k2vynb/context/probe.py':'ee8b5024ab3594543f4655e4b1a13e5ca53c5be38bf21fe8697226b57e78551c',
 'build.y8k2vynb/context/runtime.sh':'014e4a7ebd2b0f2627223c88d89d42bddc2b001802fab83600c05aed15d1e971',
 'build.y8k2vynb/context/fixtures.py':'76af64eb68e3947957d32c0fa75cb38713aec04139a7ff4e6adf5e6967fe2a64',
}
def verify(logroot):
    original=verify_original(logroot)
    root=pathlib.Path(logroot)/LATEST_KEY
    assert all(hashlib.sha256((root/f).read_bytes()).hexdigest()==h for f,h in LATEST_HASHES.items()), 'H12.6B evidence changed.'
    p=root/'attempt.sNGxS6Gr'
    assert json.loads((p/'prior-stages.json').read_text())==original
    state=json.loads((p/'container-state.json').read_text())
    assert state['Status']=='exited' and state['ExitCode']==1 and not state['OOMKilled']
    assert (p/'isolation.log').read_text()=='network-none disposable cluster; no attendance_dev\n'
    assert (p/'image-id').read_text().strip()==LATEST_IMAGE
    result=json.loads((p/'results.json').read_text())
    assert result=={'stages':dict.fromkeys(STAGES,True),'historical_stages':list(ORIGINAL_STAGES),'reused_stages':[]}
    assert json.loads((root/'build.y8k2vynb/image-provenance.json').read_text())=={'mode':'dr','parent':OLD_IMAGE,'image':LATEST_IMAGE,'key':LATEST_KEY,'source':SOURCE}
    partial=json.loads((root/'partial.json').read_text())
    assert set(partial)=={'scheduled-backup+retention','storage-failure'}
    for record in partial.values():
        assert record['attempt']==p.name and all(LATEST_HASHES[p.name+'/'+f]==h for f,h in record['hashes'].items())
    return dict(original,stages=dict.fromkeys(STAGES,True),additional={'attempt':f'{LATEST_KEY}/{p.name}','image_id':LATEST_IMAGE,'hashes':LATEST_HASHES})
if __name__=='__main__':
    print(json.dumps(verify(sys.argv[1]),sort_keys=True))
