"""Only patch the failed suite, keeping the prior successful scripts and app image unchanged."""
import pathlib,sys,hashlib,json
root=pathlib.Path.cwd()
here=pathlib.Path(__file__).parent
source=root/'.config/logs/h12/h123j-local.40udaIJs/context/e2e/h09-discovery.mjs'
assert hashlib.sha256(source.read_bytes()).hexdigest()==json.loads((here/'inputs.json').read_text())[str(source.relative_to(root))]
s=source.read_text()
old="""  await page.getByRole('tab', { name: 'Overview' }).click();
  await page.waitForSelector('text=Quick Actions', { timeout: 15000 });"""
new="""  const overview = page.getByRole('tab', { name: 'Overview', exact: true });
  await overview.click();
  await page.getByRole('tab', { name: 'Overview', exact: true, selected: true }).waitFor({timeout:15000});
  await page.getByRole('heading', { name: 'Fleet availability', exact: true }).waitFor({timeout:15000});
  await page.getByRole('heading', { name: 'Synchronization activity', exact: true }).waitFor({timeout:15000});"""
assert s.count(old)==1
s=s.replace(old,new)
# Cancellation was not reached previously; retain the original expected Cancelled result,
# fail explicitly on any actual cancellation failure instead of swallowing its diagnostic.
old="""    try {
      await cancel.waitFor({ timeout: 5000 });
      await cancel.click();
      await page.getByText('Cancelled',{exact:true}).waitFor({ timeout: 15000 });
      check('scan cancellation is supported', true);
    } catch {
      console.log('SKIP cancellation: scan completed before it could be cancelled on this host.');
    }
  } else {
    console.log('SKIP cancellation: no IPv4 interface is present on this host.');
  }"""
new="""    await cancel.waitFor({ timeout: 5000 });
    const responsePromise = page.waitForResponse(r => new URL(r.url()).pathname === '/api/v1/devices/discovery/cancel' && r.request().method() === 'POST');
    await cancel.click();
    const response = await responsePromise;
    if (!response.ok()) throw new Error('Discovery cancellation HTTP '+response.status());
    await page.getByText('Cancelled',{exact:true}).waitFor({ timeout: 15000 });
    check('scan cancellation is supported', true);
  } else {
    throw new Error('Required isolated IPv4 interface unavailable for cancellation');
  }"""
assert s.count(old)==1
s=s.replace(old,new)
out=pathlib.Path(sys.argv[1])
out.mkdir()
(out/'h09-discovery.mjs').write_text(s)
print('One-suite overlay: selected Overview, actual fleet and synchronization headings, explicit cancellation response and result')
