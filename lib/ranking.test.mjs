import assert from 'node:assert/strict';
import { test } from 'node:test';
import { hardNetworkFailure, leadersByPurpose, planNodes, recommend, regionOf } from './ranking.mjs';

test('reports a different verified leader for each purpose', () => {
  const fastPage=row('page',{p50:100,mbps:9});
  const fastFile=row('file',{p50:500,mbps:22});
  const excluded=row('hk',{p50:1,mbps:999,region:'HK'});
  const leaders=new Map(leadersByPurpose([fastPage,fastFile,excluded]).map(entry=>[entry.purpose,entry]));
  assert.equal(leaders.get('chatgpt').nodeId,'page');
  assert.equal(leaders.get('download').nodeId,'file');
  assert.equal(leadersByPurpose([]).length,5);
});

test('requires repeated transport errors for automatic recovery', () => {
  const samples = (...statuses) => ({samples:{codex:statuses.map(status=>({status}))}});
  assert.equal(hardNetworkFailure(samples('http_429'), 'codex'), false);
  assert.equal(hardNetworkFailure(samples('http_403','challenge','auth_required'), 'codex'), false);
  assert.equal(hardNetworkFailure(samples('connection','timeout','auth_required'), 'codex'), false);
  assert.equal(hardNetworkFailure(samples('connection','timeout','tls'), 'codex'), true);
});

function node(id, region, current = false) {
  return { id, name: `${region} ${id}`, region, type: 'ss', current };
}

function row(id, { p50 = 200, ok = 3, health = 3, mbps = 20, region = 'JP', verified = true } = {}) {
  return {
    ...node(id, region),
    health: { ok: health, total: 3, p50: 80, jitter: 5 },
    sites: {
      chatgpt: { ok, total: 3, p50 },
      codex: { ok: 3, total: 3, p50: 200 },
    },
    download: { ok: 3, total: 3, mbps },
    exit: { verified, region },
  };
}

test('recognizes region markers and gives Hong Kong precedence over other markers', () => {
  for (const [name, region] of [
    ['🇯🇵 Premium', 'JP'], ['臺灣专线', 'TW'], ['日-02', 'JP'], ['台03', 'TW'],
    ['狮城线路', 'SG'], ['US02 LAX', 'US'], ['日本 / Hong_Kong', 'HK'], ['🇺🇸 🇭🇰', 'HK'],
    ['🇰🇷 首尔', 'OTHER'], ['日本語 JPX', 'JP'], ['ExpressJapan JPCloud gamingSG USDT', 'UNKNOWN'],
    ['每日竞速舞台', 'UNKNOWN'], [null, 'UNKNOWN'],
  ]) assert.equal(regionOf(name), region, name);
});

test('quick planning caps each region fairly, deduplicates and honors explicit unknowns', () => {
  const nodes = ['JP', 'TW', 'SG', 'US', 'OTHER'].flatMap(region =>
    Array.from({ length: 10 }, (_, index) => node(`${region}-${index}`, region)));
  const unknown = node('custom', 'UNKNOWN');
  const disguised = { ...node('hk', 'JP'), name: '日本 via 香港' };
  const plan = planNodes([...nodes, unknown, disguised]);
  assert.equal(plan.length, 24);
  assert.deepEqual(Object.fromEntries(['JP', 'TW', 'SG', 'US', 'OTHER'].map(region =>
    [region, plan.filter(item => item.region === region).length])), { JP: 5, TW: 5, SG: 5, US: 5, OTHER: 4 });
  assert.deepEqual(planNodes([unknown, disguised], { requestedIds: [unknown.id, disguised.id] }), [unknown]);
  const current = node('live', 'JP', true);
  const duplicate = { ...current, id: 'duplicate', current: false };
  assert.deepEqual(planNodes([current, duplicate, current]), [current]);
  assert.deepEqual(planNodes([current, duplicate], { requestedIds: ['duplicate'] }), [duplicate]);
});

test('deep planning retains the eligible baseline and ranks prior purpose data or samples regions', () => {
  const current = node('live', 'SG', true);
  const nodes = [current, node('a', 'JP'), node('aa', 'JP'), node('b', 'TW'), node('c', 'SG'),
    node('d', 'US'), node('e', 'OTHER'), node('ee', 'OTHER')];
  const fallback = planNodes(nodes, { mode: 'deep' });
  assert.equal(fallback.length, 6);
  assert.equal(fallback[0], current);
  assert.deepEqual(fallback.slice(1).map(item => item.region), ['JP', 'TW', 'SG', 'US', 'OTHER']);
  const previous = [row('a', { mbps: 20 }), row('aa', { mbps: 100 }), row('b', { mbps: 900, verified: false }),
    row('e', { mbps: 70, region: 'OTHER' }), row('ee', { mbps: 60, region: 'OTHER' })];
  const ranked = planNodes(nodes, { mode: 'deep', purpose: 'download', previous });
  assert.deepEqual(ranked.slice(0, 4).map(item => item.id), ['live', 'aa', 'e', 'a']);
  assert.equal(ranked.filter(item => item.region === 'OTHER').length, 1);
});

test('uses purpose-specific evidence and requires the same clear advantage in two rounds', () => {
  const results = [row('live'), row('fast', { p50: 120, mbps: 40 })];
  const options = { liveCurrentId: 'live', purpose: 'chatgpt' };
  assert.equal(recommend(results, options).status, 'retest');
  assert.equal(recommend(results, { ...options, previous: results }).status, 'switch');
  const previous = [row('live', { ok: 2 }), row('fast')];
  assert.equal(recommend(results, { ...options, previous }).status, 'retest');
  assert.equal(recommend(results, { ...options, purpose: 'codex', previous: results }).status, 'hold');
  const download = recommend(results, { ...options, purpose: 'download', previous: results });
  assert.equal(download.status, 'switch');
  assert.match(download.reason, /40 Mbps/);
  assert.equal(download.baselineId, 'live');
});

test('only escalates repeated failures with a healthy alternative and defers shared failure', () => {
  const results = [row('live', { ok: 0 }), row('backup')];
  const options = { liveCurrentId: 'live', purpose: 'chatgpt' };
  assert.equal(recommend(results, options).status, 'retest');
  assert.equal(recommend(results, { ...options, previous: results }).status, 'failover');
  assert.equal(recommend([...results, row('shared', { ok: 0 })], { ...options, previous: results }).status, 'hold');
  assert.equal(recommend(results, { ...options, previous: [row('live', { health: 0 })] }).status, 'retest');
  const currentAlsoUnhealthy = [row('live', { ok: 0, health: 0 }), row('backup')];
  assert.match(recommend(currentAlsoUnhealthy, { ...options, previous: results }).reason, /chatgpt连续两轮/);
});

test('filters unverified and Hong Kong exits and tolerates missing metrics', () => {
  const badExit = { ...row('bad-exit', { mbps: 100 }), exit: { verified: true, region: 'HK' } };
  const results = [null, row('unverified', { verified: false }), badExit, row('candidate')];
  const advice = recommend(results, { purpose: 'download' });
  assert.equal(advice.status, 'candidate');
  assert.equal(advice.nodeId, 'candidate');
  assert.equal(recommend([{ id: 'empty', exit: { verified: true }, sites: null }]), null);
  assert.equal(recommend([row('unknown', { verified: null })]), null);
});
