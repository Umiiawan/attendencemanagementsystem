"""Observe actual loss/recovery of the disposable cluster, never the host DB."""
import json, os, pathlib, sys, time, urllib.request, urllib.error
assert pathlib.Path('/.dockerenv').is_file() and pathlib.Path('/tmp/h125/isolation-ok').is_file()
assert os.environ['E2E_DB'].startswith('h125_') and os.environ['E2E_API']=='http://127.0.0.1:5097'
phase=sys.argv[1]; n=int(sys.argv[2]); assert phase in ('down','up') and n in (100,500,1000)
token=json.loads(pathlib.Path('/tmp/h125/auth.json').read_text())['token']; opener=urllib.request.build_opener(urllib.request.ProxyHandler({}))
start=time.perf_counter(); statuses=[]
while True:
    try:
        req=urllib.request.Request('http://127.0.0.1:5097/api/v1/employees?pageSize=1',headers={'Authorization':'Bearer '+token})
        with opener.open(req,timeout=6) as response: data=json.loads(response.read()); status=response.status
        statuses.append(status)
        ok=status==200 and data['total']==n and len(data['items'])==1
    except urllib.error.HTTPError as e: statuses.append(e.code); ok=False
    except Exception as e: statuses.append(type(e).__name__); ok=False
    if phase=='down' or ok or time.perf_counter()-start>=35: break
    time.sleep(.5)
print(json.dumps({'phase':phase,'elapsed_ms':(time.perf_counter()-start)*1000,'observations':statuses,'authorized_data_available':ok}))
if phase=='down':
    # Reject stale-success or malformed HTTP success while DB is offline.
    sys.exit(0 if not ok and 200 not in statuses else 1)
sys.exit(0 if ok else 1)
