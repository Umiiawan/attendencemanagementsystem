"""Focused offline regression of the confirmed failure and historical reuse gate."""
import pathlib,tempfile,unittest,os,json
import checkpoint,receipt
from unittest.mock import patch
from fixtures import latest,expired_pair
from resume import verify,SOURCE,STAGES

class ResumeTests(unittest.TestCase):
    def test_original_failure_and_fixed_pair(self):
        with tempfile.TemporaryDirectory() as tmp:
            back=pathlib.Path(tmp);source=back/'attendance-source.dump'
            source.write_bytes(b'synthetic dump');pathlib.Path(str(source)+'.assets.zip').write_bytes(b'synthetic media')
            os.utime(source,(2,2))
            # Original second lookup selected the just-copied half-pair.
            half=back/'attendance-20000101-000000.dump';half.write_bytes(source.read_bytes())
            with self.assertRaises(AssertionError):latest(back)
            half.unlink()
            old=expired_pair(back)
            self.assertEqual(old.read_bytes(),source.read_bytes())
            self.assertEqual(pathlib.Path(str(old)+'.assets.zip').read_bytes(),b'synthetic media')
            self.assertEqual(latest(back),source)
            self.assertEqual(old.stat().st_mtime,1)
    def test_exact_historical_source_and_stages(self):
        receipt=verify('.config/logs/h12/h126-local')
        self.assertEqual(receipt['source_key'],SOURCE)
        self.assertEqual(receipt['stages'],dict.fromkeys(STAGES,True))
    def test_source_mismatch_refused(self):
        with patch('resume.source_key',return_value='changed'):
            with self.assertRaises(AssertionError):verify('.config/logs/h12/h126-local')
    def test_missing_or_tampered_evidence_refused(self):
        with tempfile.TemporaryDirectory() as tmp:
            d=pathlib.Path(tmp)/'2e88b57be39a1d70185932458fc35f9a2651e8dcac1b7589f867f6f05a9b3240'/'attempt.au6wNdsp'
            d.mkdir(parents=True);(d/'container-state.json').write_text('{}')
            with self.assertRaises(AssertionError):verify(tmp)
    def test_partial_checkpoint_and_final_receipt(self):
        with tempfile.TemporaryDirectory() as tmp:
            run=pathlib.Path(tmp);out=run/'attempt.fake';out.mkdir()
            def write(name,value): (out/name).write_text(json.dumps(value))
            historical={'synthetic_test':True};image='synthetic-image'
            (out/'image-id').write_text(image+'\n')
            (out/'isolation.log').write_text('network-none disposable cluster; no attendance_dev\n')
            write('prior-stages.json',historical);write('resume-stages.json',{'stages':[],'records':{}})
            write('container-state.json',{'Status':'exited','ExitCode':1,'OOMKilled':False})
            write('results.json',{'stages':{'scheduled-backup':True,'retention':True},'reused_stages':[]})
            record={'attempt':out.name,'hashes':{f:checkpoint.sha(out/f) for f in checkpoint.FILES}}
            (run/'partial.json').write_text(json.dumps({'scheduled-backup+retention':record}))
            with patch('checkpoint.verify',return_value=historical):
                self.assertEqual(checkpoint.reusable(checkpoint.load(run,image)),['retention','scheduled-backup'])
                write('results.json',{'stages':{'scheduled-backup':True},'reused_stages':[]})
                with self.assertRaises(AssertionError):checkpoint.load(run,image)
            (run/'partial.json').unlink()
            write('container-state.json',{'Status':'exited','ExitCode':0,'OOMKilled':False})
            write('results.json',{'stages':dict.fromkeys(receipt.stages,True),'historical_stages':list(STAGES),'reused_stages':[],
                'backup_bytes':1,'media_bytes':1,'backup_ms':1,'restore_ms':1})
            with patch('receipt.verify',return_value=historical):
                self.assertEqual(set(receipt.check(run,out)),set(receipt.files))
                write('results.json',{'stages':{},'historical_stages':list(STAGES),'reused_stages':[]})
                with self.assertRaises(AssertionError):receipt.check(run,out)
if __name__=='__main__':unittest.main()
