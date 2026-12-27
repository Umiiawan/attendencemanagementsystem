"""Bounded, authenticated HTTP benchmark; only runnable inside H12.5 isolated runtime."""
import concurrent.futures, io, json, math, os, pathlib, statistics, subprocess, sys, time, urllib.error, urllib.request, uuid, zipfile

N = int(sys.argv[1])
assert N in (100, 500, 1000)
assert pathlib.Path('/.dockerenv').is_file() and pathlib.Path('/tmp/h125/isolation-ok').is_file()
assert os.environ['E2E_API'] == 'http://127.0.0.1:5097' and os.environ['E2E_DB'].startswith('h125_')
BASE = os.environ['E2E_API'] + '/api/v1'
OUT = pathlib.Path('/evidence')
OPENER = urllib.request.build_opener(urllib.request.ProxyHandler({}))
TOKEN = None

def request(path, data=None, timeout=60, method=None):
    headers = {'Content-Type': 'application/json'}
    if TOKEN: headers['Authorization'] = 'Bearer ' + TOKEN
    r = urllib.request.Request(BASE + path, headers=headers, data=json.dumps(data).encode() if data is not None else None, method=method)
    with OPENER.open(r, timeout=timeout) as response:
        return response.read(64 * 1024 * 1024 + 1)

def obj(path, data=None, method=None): return json.loads(request(path, data, method=method))

def require(ok, message):
    if not ok: raise RuntimeError(message)

def bootstrap():
    global TOKEN
    obj('/public/onboarding/activate', {'credential': os.environ['H125_OWNER'], 'requestId': str(uuid.uuid4())})
    auth = obj('/public/onboarding/administrator', {'username': 'h125-admin', 'fullName': 'Synthetic Benchmark Administrator', 'password': os.environ['H125_PASSWORD']})
    TOKEN = auth['token']
    settings = obj('/settings'); settings.update(companyName='Synthetic Performance', timeZone='Asia/Karachi')
    obj('/settings', settings, method='PUT')
    # Auth material never enters the output directory or logs.
    pathlib.Path('/tmp/h125/auth.json').write_text(json.dumps(auth))

RANGE = 'from=2026-11-01&to=2026-11-30'

def json_check(data, predicate): require(predicate(json.loads(data)), 'incorrect response totals or shape')
def pdf_check(data): require(data.startswith(b'%PDF-') and b'%%EOF' in data[-1024:], 'invalid PDF envelope')
def xlsx_check(data):
    with zipfile.ZipFile(io.BytesIO(data)) as z:
        require('xl/worksheets/sheet1.xml' in z.namelist() and z.testzip() is None, 'invalid XLSX archive')

def page_check(total, count): return lambda data: json_check(data, lambda x: x['total'] == total and len(x['items']) == count)

CASES = {
 'employee-list': ('/employees?page=1&pageSize=25', page_check(N,25)),
 'employee-page-2': ('/employees?page=2&pageSize=25', page_check(N,25)),
 'employee-search': ('/employees?search=PERF0001&pageSize=25', page_check(1,1)),
 'dashboard': ('/attendance/dashboard?'+RANGE, lambda b: json_check(b,lambda x: len(x['days'])==30 and sum(d['total'] for d in x['days'])==30*N)),
 'daily': ('/attendance/daily?date=2026-11-30&pageSize=25', page_check(N,25)),
 'monthly': ('/attendance/monthly?year=2026&month=11', lambda b: json_check(b,lambda x: x['total']==N and len(x['rows'])==N and all(r['recordedDays']==30 and r['presentDays']==24 and r['absentDays']==6 and r['workMinutes']==11520 for r in x['rows']))),
 'monthly-preview': ('/reports/monthly/preview?'+RANGE+'&pageSize=25', lambda b: json_check(b,lambda x: x['totalRecords']==N and len(x['rows'])==25)),
 'daily-preview': ('/reports/daily/preview?'+RANGE+'&pageSize=25', lambda b: json_check(b,lambda x: x['totalRecords']==30*N and len(x['rows'])==25)),
 'monthly-pdf': ('/reports/monthly?'+RANGE+'&format=pdf',pdf_check),
 'monthly-xlsx': ('/reports/monthly?'+RANGE+'&format=xlsx',xlsx_check),
 'daily-xlsx': ('/reports/daily?'+RANGE+'&format=xlsx',xlsx_check),
 'daily-pdf': ('/reports/daily?'+RANGE+'&format=pdf',pdf_check),
}

def measure(name, jobs, workers):
    def one(case):
        path, validate = CASES[case]; start=time.perf_counter()
        try:
            b=request(path, timeout=120 if case.endswith('pdf') else 60); elapsed=(time.perf_counter()-start)*1000
            require(len(b)<=64*1024*1024,'response exceeded 64 MiB limit'); validate(b)
            return elapsed,len(b),None
        except urllib.error.HTTPError as e: return (time.perf_counter()-start)*1000,0,'HTTP '+str(e.code)
        except Exception as e: return (time.perf_counter()-start)*1000,0,type(e).__name__
    start=time.perf_counter()
    with concurrent.futures.ThreadPoolExecutor(max_workers=workers) as pool: rows=list(pool.map(one,jobs))
    wall=time.perf_counter()-start
    times=sorted(row[0] for row in rows); errors=[r[2] for r in rows if r[2]]
    return dict(case=name, employees=N, concurrency=workers, requests=len(rows), errors=len(errors), error_rate=len(errors)/len(rows), error_types=sorted(set(errors)),p50_ms=statistics.median(times),p95_ms=times[math.ceil(.95*len(times))-1],max_ms=max(times),throughput_rps=len(rows)/wall,successful_rps=(len(rows)-len(errors))/wall, max_response_bytes=max(r[1] for r in rows))

def save(results):
    tmp=OUT/'http.tmp'; tmp.write_text(json.dumps(results,indent=2)+'\n'); tmp.replace(OUT/'http.json')

bootstrap()
if sys.argv[2:] == ['--bootstrap-only']:
    print('Fresh synthetic authentication established; historical HTTP measurements not repeated.')
    sys.exit(0)
assert len(sys.argv) == 2
results=[]
for case in CASES:
    # Two warmups for reads; avoid unnecessary large report work. Separate samples from warmups.
    if not case.endswith(('pdf','xlsx')):
        warm=measure(case+'-warmup',[case]*2,1); require(warm['errors']==0,case+' warmup failed')
    count=3 if case.endswith(('pdf','xlsx')) else 20
    if case=='daily-pdf': count=1  # 30k rows at maximum scale; single cold stress observation, not tail estimate.
    results.append(measure(case,[case]*count,1)); save(results)
read_cases=list(CASES)[:8]
for concurrency in (4, 8):
    results.append(measure('mixed-read',read_cases*5,concurrency)); save(results)
require(all(r['errors']==0 for r in results),'benchmark HTTP errors or correctness failures')
print('HTTP samples and correctness checks recorded; no auth or response payloads logged.')
