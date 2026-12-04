import assert from 'node:assert/strict';
import { test } from 'node:test';
import { buildRankings, selectTopK } from './scan-ranking.mjs';

function row(id, latency, options = {}) {
  const site = {p50:latency,ok:2,total:2,status:'pass'};
  return {
    id,name:id,region:options.region || 'JP',exit:{verified:options.verified!==false,region:options.exit || 'JP'},
    health:{p50:latency,ok:2,total:2,jitter:5},
    sites:{chatgpt:site,codex:site,antigravity:site,google:site},
    download:{mbps:options.mbps || 10,ok:1,total:1},
  };
}

test('chooses latency Top K from verified eligible exits only', () => {
  const skipped={...row('slow-screen-out',10),skip:'high_latency'};
  const samples=[row('b',300),row('a',100),row('c',150),row('fake',1,{verified:false}),
    row('hk',2,{exit:'HK'}),row('proxy-hk',3,{region:'HK'}),skipped];
  assert.deepEqual(selectTopK(samples,2).map(({id})=>id),['a','c']);
});

test('returns three per purpose and excludes missing and unverified samples', () => {
  const samples=[row('a',100),row('b',200,{mbps:30}),row('c',300,{mbps:20}),row('d',400,{mbps:5}),
    row('hk',5,{mbps:900,exit:'HK'}),row('unverified',5,{verified:false}),
    {...row('screen',50),sites:{},download:{},skip:'not_shortlisted'}];
  const ranks=Object.fromEntries(buildRankings(samples).map(item=>[item.purpose,item.entries]));
  assert.equal(Object.keys(ranks).length,6);
  assert.deepEqual(ranks.chatgpt.map(item=>item.nodeId),['a','b','c']);
  assert.deepEqual(ranks.download.map(item=>item.nodeId),['b','c','a']);
  assert.equal(ranks.overall.length,3);
  assert.ok(ranks.overall.every(item=>Number.isFinite(item.metric.score) && item.metric.score>=0 && item.metric.score<=100));
  assert.ok(buildRankings([]).every(item=>item.entries.length===0));
});
