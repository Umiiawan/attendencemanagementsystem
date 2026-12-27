"""Bind the H12.5B patch to the prior accepted receipt and the two failed attempts."""
import pathlib
import subprocess
from recovery_evidence import ROOT, STAGES, MANIFEST, read, sha

CHECKPOINT = '542c1aaa5fb411d0ac2869dd35feef8eda399957'
PARENT = ROOT / '.config/logs/h12/h125a-local/e5474f38f71f85e2a3cf341ca16859e1bf6803ffcb146f1abcf70eecd480a3e7'
IMAGE = 'sha256:c61e260f4a74605446f0338a908fd98b519378534c96967c2e7667fcb4c2a1cd'
TRACKED = {
    'src/AttendanceSystem.Api/Reporting/ReportFileWriter.cs',
    'src/AttendanceSystem.Application/DTOs/Devices/DeviceManagement.cs',
    'src/AttendanceSystem.Api/Events/OutboxEventDispatcher.cs',
}
NEW = 'src/AttendanceSystem.Api/Events/OutboxBatchDrain.cs'
FAILURES = {500: '500.hWab07O9', 1000: '1000.BywJd9KG'}
FILES = {
    str(PARENT.relative_to(ROOT) / '100.progress.json'),
    '.config/h125b/patch/AttendanceSystem.Api.dll',
    '.config/h125b/patch-build.log',
    '.config/h125b/validation.log',
    '.config/h125b/validation-build.log',
    'tests/h12-harness/performance/outbox-validation/Program.cs',
    'tests/h12-harness/performance/outbox-validation/OutboxValidation.csproj',
    *TRACKED, NEW,
}
for name in FAILURES.values():
    FILES.update(str(PARENT.relative_to(ROOT) / name / f) for f in
                 ('attempt.json','container-state.json','resume-input.json','stability.log','results-status.txt','worker.log','api.log','resources-after.txt','seed.log'))

def verify():
    manifest = read(ROOT / '.config/h125b/evidence.json')
    assert set(manifest) == FILES, 'unexpected evidence manifest'
    assert all(sha(ROOT / f) == h for f, h in manifest.items()), 'reviewed evidence/source/patch changed'
    def git(*args):
        return subprocess.check_output(['git', *args], cwd=ROOT).decode().split('\0')[:-1]
    assert set(git('diff','--name-only','-z',CHECKPOINT,'--','src','tools','global.json')) == TRACKED
    assert set(git('ls-files','--others','--exclude-standard','-z','--','src','tools')) == {NEW}
    receipt = read(PARENT / '100.progress.json')
    assert receipt['image'] == IMAGE and receipt['historical_manifest'] == sha(MANIFEST)
    assert receipt['completed'] == STAGES and receipt['attempts'], 'accepted 100 receipt missing'
    for n, name in FAILURES.items():
        p = PARENT / name
        assert not (PARENT / f'{n}.progress.json').exists(), 'prior large-scale progress exists; review before proceeding'
        assert read(p / 'attempt.json') == {'employees':n, 'image':IMAGE}
        assert read(p / 'resume-input.json') == {'completed':[]}
        state = read(p / 'container-state.json')
        assert state['Status'] == 'exited' and state['ExitCode'] == 1 and not state['OOMKilled']
        assert not (p / 'stability-resume.json').exists()
        assert (p / 'stability.log').read_text().strip() == 'Stability probe failed: worker scheduled ingestion TimeoutError page.waitForFunction: Timeout 30000ms exceeded.'
    print('H12.5B: accepted 100 receipt preserved; both failed large-scale attempts and exact patch verified.')

if __name__ == '__main__':
    verify()
