import { test } from 'node:test';
import assert from 'node:assert/strict';
import { discoveryPrefill } from '../src/features/devices/discoveryPrefill.ts';
import { errorCodeText } from '../src/lib/format.ts';
test('ZKTeco TCP hint prefills compatible transport without enabling collection', () => {
  assert.deepEqual(discoveryPrefill(new URLSearchParams('ip=192.168.10.200&port=4370&protocol=zkteco-tcp')),
    {ipAddress:'192.168.10.200',port:4370,brand:'zkteco',protocol:'tcp',isEnabled:false});
});
test('other manual hints preserve HTTP(S) vendor defaults', () => {
  assert.equal(discoveryPrefill(new URLSearchParams('port=443&protocol=https')).protocol, 'https');
  assert.equal(discoveryPrefill(new URLSearchParams('port=37777&protocol=dahua-tcp')).brand, 'dahua');
});
test('numeric API reason seven is timeout rather than opaque reason 7', () => {
  assert.equal(errorCodeText(7), errorCodeText('Timeout'));
  assert.equal(errorCodeText('7'), 'Device did not respond in time');
});
