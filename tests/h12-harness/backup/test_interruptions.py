"""Focused H12.6C verification; no database, Docker daemon, or live processes used."""
import pathlib,tempfile,unittest
from unittest.mock import Mock,patch
import interruptions as m
from resume import verify,STAGES,verify_original,ORIGINAL_STAGES
from checkpoint import observed_group

class InterruptionTests(unittest.TestCase):
    def test_group_parser_ignores_zombies_and_other_groups(self):
        with tempfile.TemporaryDirectory() as tmp:
            root=pathlib.Path(tmp)
            for pid,name,state,pgid in ((1,'pg_dump','S',51),(2,'pg_restore','Z',51),(3,'other','S',52),(4,'with ) spaces','R',51)):
                d=root/str(pid);d.mkdir();(d/'stat').write_text(f'{pid} ({name}) {state} 1 {pgid} 51')
            self.assertEqual(m.group_members(51,root),{1:'pg_dump',4:'with ) spaces'})
    def exercise(self,mode,client):
        order=[];locker=Mock();locker.poll.return_value=None;locker.wait.return_value=0
        locker.stdin.write.side_effect=lambda text:order.append('release' if 'ROLLBACK' in text else 'lock')
        proc=Mock(pid=51,returncode=-9);proc.poll.return_value=None;proc.wait.side_effect=lambda **kw:order.append('reaped')
        def sql(db,q):
            if 'JOIN pg_locks' in q: return '72'
            if 'pg_blocking_pids' in q:order.append('blocked');return '73'
            assert 'pid=73' in q and 'release' in order;order.append('disconnected');return '0'
        def members(pgid):
            assert pgid==51
            if 'kill' in order:order.append('group-dead');return {}
            return {51:'dotnet',52:client}
        with tempfile.TemporaryDirectory() as tmp,patch('interruptions.subprocess.Popen',side_effect=[locker,proc]),patch('interruptions.group_members',side_effect=members),patch('interruptions.os.killpg',side_effect=lambda *args:order.append('kill')):
            # poll must report exit after successful waits, for cleanup to not terminate them again.
            locker.wait.side_effect=lambda **kw:(setattr(locker.poll,'return_value',0) or 0)
            m.interrupt_while_locked('h126_synthetic',mode,client,sql,{'PGHOST':'127.0.0.1'},['synthetic'],pathlib.Path(tmp)/'log')
            self.assertEqual(order,['lock','blocked','kill','reaped','group-dead','release','disconnected'])
    def test_backup_lock_release_only_after_client_death(self):self.exercise('ACCESS EXCLUSIVE','pg_dump')
    def test_restore_lock_release_only_after_client_death(self):self.exercise('ACCESS SHARE','pg_restore')
    def test_wait_expiration_fails_closed(self):
        with self.assertRaisesRegex(AssertionError,'still live'):
            m.wait_until(lambda:False,1,'still live',clock=Mock(side_effect=[0,2]),sleep=Mock())
    def test_six_stages_and_original_provenance(self):
        root='.config/logs/h12/h126-local';prior=verify_original(root);merged=verify(root)
        self.assertEqual(prior['stages'],dict.fromkeys(ORIGINAL_STAGES,True))
        self.assertEqual(merged['stages'],dict.fromkeys(STAGES,True))
        self.assertTrue(merged['additional']['hashes'])
    def test_historical_stage_never_recorded_as_current(self):
        result={'stages':{'retention':True,'scheduled-backup':True},'historical_stages':['retention','scheduled-backup'],'reused_stages':[]}
        self.assertFalse(observed_group(result,('scheduled-backup','retention')))
        result['historical_stages']=[];self.assertTrue(observed_group(result,('scheduled-backup','retention')))
        result['reused_stages']=['retention'];self.assertFalse(observed_group(result,('scheduled-backup','retention')))
if __name__=='__main__':unittest.main()
