"""New image recovery coverage only: no Docker daemon, benchmark or application execution."""
import pathlib,tempfile,unittest,subprocess
from unittest.mock import patch
import images as m

def info(a):
    return {'Id':a[1],'Os':'linux','Architecture':'arm64','Config':{'Labels':{a[2]:a[3]}}}

class ImageTests(unittest.TestCase):
    def test_canonical_tag_and_missing_tag_alias(self):
        a=next(a for a in m.ANCESTORS if a[1]==m.OLD_IMAGE);expected='h126-dr:2e88b57be39a1d7018593245'
        with patch('images.inspect',side_effect=[None,info(a)]) as inspect,patch('images.subprocess.run') as run:
            self.assertEqual(m.local_ref(['docker'],a),expected)
            run.assert_called_once_with(['docker','image','tag',a[1],expected],check=True,stdout=subprocess.DEVNULL)
            self.assertEqual(inspect.call_args_list[0].args[1],expected)
    def test_original_id_missing_uses_nearest_verified_parent(self):
        a=m.ANCESTORS[1]
        with patch('images.inspect',side_effect=[None,info(a)]):self.assertEqual(m.select(['docker']),a)
    def test_missing_all_ancestors_stops(self):
        with patch('images.inspect',return_value=None):
            with self.assertRaisesRegex(RuntimeError,'No verified cached runtime ancestor'):m.select(['docker'])
    def test_wrong_identity_does_not_fall_back(self):
        a=m.ANCESTORS[0];wrong=info(a);wrong['Architecture']='amd64'
        with patch('images.inspect',return_value=wrong):
            with self.assertRaisesRegex(RuntimeError,'identity'):m.select(['docker'])
    def test_daemon_failure_not_treated_as_missing(self):
        with patch('images.subprocess.run',return_value=subprocess.CompletedProcess([],1,'','permission denied')):
            with self.assertRaisesRegex(RuntimeError,'not a missing-image'):m.inspect(['docker'],'missing')
        with patch('images.subprocess.run',return_value=subprocess.CompletedProcess([],1,'','Error: No such image: missing')):
            self.assertIsNone(m.inspect(['docker'],'missing'))
    def test_verified_dll_overlay_and_oldest_benchmark_fallback(self):
        root=pathlib.Path('.config/logs/h12')
        a=next(a for a in m.ANCESTORS if a[0]=='h125')
        with tempfile.TemporaryDirectory() as tmp:
            p=pathlib.Path(tmp);m.context_dockerfile(root,p,a,'local:verified','a'*64)
            text=(p/'Dockerfile').read_text()
            self.assertIn('COPY AttendanceSystem.Application.dll /opt/h125/backend/worker/',text)
            self.assertIn('COPY AttendanceSystem.Infrastructure.dll /opt/h125/backend/setup/',text)
            self.assertIn('COPY AttendanceSystem.Setup.dll /opt/h125/backend/setup/',text)
            for n,h in m.DLLS.items():self.assertEqual(m.sha(p/n),h)
            self.assertEqual(m.sha(p/'AttendanceSystem.Application.dll'),m.APP_HASH)
    def test_tampered_cached_artifact_rejected(self):
        with tempfile.TemporaryDirectory() as tmp:
            p=pathlib.Path(tmp);(p/'bad').write_bytes(b'bad')
            with self.assertRaisesRegex(RuntimeError,'altered'):m.checked_copy(p/'bad',p/'copy','0'*64)
            self.assertFalse((p/'copy').exists())
    def test_valid_cached_overlay_reused_without_parent_lookup(self):
        a=m.ANCESTORS[0];key='a'*64;cached=info(a);cached['Config']['Labels'].update({'h126.key':key,'h126.source':m.SOURCE,'h126.parent':a[1]})
        with patch('images.inspect',return_value=cached),patch('images.select') as select:
            self.assertEqual(m.ensure(['docker'],key,pathlib.Path('.')),cached['Id']);select.assert_not_called()
    def test_offline_build_fallback(self):
        a=m.ANCESTORS[1];key='b'*64;built=info(a);built['Id']='sha256:'+'9'*64;built['Config']['Labels'].update({'h126.key':key,'h126.source':m.SOURCE,'h126.parent':a[1]})
        with tempfile.TemporaryDirectory() as tmp,patch('images.inspect',side_effect=[None,info(a),built]),patch('images.select',return_value=a),patch('images.local_ref',return_value='local:verified'),patch('images.context_dockerfile'),patch('images.subprocess.run',return_value=subprocess.CompletedProcess([],0)) as run:
            self.assertEqual(m.ensure(['docker'],key,pathlib.Path(tmp)),built['Id'])
            command=run.call_args.args[0];self.assertIn('--pull=false',command);self.assertEqual(command[command.index('--network')+1],'none')
            self.assertEqual(command[command.index('--platform')+1],'linux/arm64')
if __name__=='__main__':unittest.main()
