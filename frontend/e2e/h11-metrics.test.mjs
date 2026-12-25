import { test } from 'node:test';
import assert from 'node:assert/strict';
import { attendanceRate, fleetDistribution, trendSegments } from '../src/pages/dashboardMetrics.ts';

const day = (date, total, present, late, absent) => ({date,total,present,late,absent,earlyDepartures:0,incomplete:0});
test('late is not double counted in attendance percentage', () => {
  assert.equal(attendanceRate(day('2026-12-25', 20, 15, 4, 5)),75);
});
test('zero calculated rows and unavailable days yield unknown instead of zero', () => {
  assert.equal(attendanceRate(undefined),null);
  assert.equal(attendanceRate(day('2026-12-25',0,0,0,0)),null);
  assert.equal(attendanceRate(day('2026-12-25',20,0,0,20)),0);
});
test('device distribution separates needs attention from other and disabled devices', () => {
  assert.deepEqual(fleetDistribution({TotalDevices:12,OnlineDevices:7,OfflineDevices:2,ErrorDevices:1,AuthenticationFailedDevices:1}),{total:12,online:7,offline:4,remaining:1});
});
test('trend does not draw a fake zero or bridge an uncalculated date', () => {
  const days=[day('2026-12-21',20,15,4,5),day('2026-12-22',20,17,3,3),day('2026-12-23',0,0,0,0),day('2026-12-24',20,13,2,7),day('2026-12-25',20,18,2,2)];
  assert.deepEqual(trendSegments(days,'present').map(s=>[s.start,s.end,s.from,s.to]),[[0,1,15,17],[3,4,13,18]]);
  assert.deepEqual(trendSegments(days,'late').map(s=>[s.from,s.to]),[[4,3],[2,2]]);
});
