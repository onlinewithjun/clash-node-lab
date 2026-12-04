import assert from 'node:assert/strict';
import test from 'node:test';
import { runInNewContext } from 'node:vm';
import { routeGroups, rulesScript } from './routes.mjs';

const japan = 'JP「东京」';
const taiwan = 'TW "Taipei"';
const nodes = [
  { name: japan, region: 'JP', type: 'Shadowsocks' },
  { name: taiwan, region: 'TW', type: 'Trojan' },
  { name: taiwan, region: 'TW', type: 'Trojan' },
  { name: 'HK', region: 'HK', type: 'Trojan' },
  { name: 'Unverified', region: 'UNKNOWN', type: 'Trojan' },
  { name: 'Missing', region: 'US', type: 'Trojan' },
  { name: 'Provider group', region: 'SG', type: 'Selector' },
  { name: 'Pseudo proxy', region: 'SG', type: 'Shadowsocks' },
];
const config = {
  mode: 'global',
  proxies: [japan, taiwan, 'HK', 'Unverified', 'Provider group'].map(name => ({ name, type: 'ss' }))
    .concat({ name: 'Pseudo proxy', type: 'direct' }),
  'proxy-groups': [{ name: 'Default', type: 'select', proxies: ['DIRECT'] }],
  rules: [
    'RULE-SET,private,DIRECT',
    'DOMAIN-SUFFIX,googleapis.com,Default',
    'IP-CIDR,192.168.0.0/16,DIRECT,no-resolve',
    'MATCH,Default',
  ],
};

function apply(input, selectedName = taiwan, candidates = nodes) {
  return runInNewContext(`${rulesScript(candidates, selectedName)}\nmain(config, 'Test');`, { config: input });
}

const plain = value => JSON.parse(JSON.stringify(value));

test('uses existing eligible nodes and prioritizes the requested node and exact Antigravity domains', () => {
  const before = structuredClone(config);
  const result = apply(config);
  const groups = plain(result['proxy-groups'].slice(1));
  assert.equal(routeGroups.codex, routeGroups.chatgpt);
  assert.deepEqual(groups.map(group => group.name), [routeGroups.chatgpt, routeGroups.antigravity, routeGroups.google]);
  for (const group of groups) {
    assert.equal(group.type, 'select');
    assert.deepEqual(group.proxies, [taiwan, japan]);
    assert.equal(group['default-selected'], taiwan);
  }
  assert.notEqual(result['proxy-groups'][1].proxies, result['proxy-groups'][2].proxies);
  assert.notEqual(result.proxies, config.proxies);
  assert.notEqual(result.rules, config.rules);
  assert.deepEqual(config, before);
  assert.equal(result.mode, 'global');
  assert.deepEqual(plain(result.rules.slice(-config.rules.length)), config.rules);
  assert.ok(result.rules.includes(`DOMAIN-SUFFIX,openai.com,${routeGroups.codex}`));
  const daily = result.rules.indexOf(`DOMAIN,daily-cloudcode-pa.googleapis.com,${routeGroups.antigravity}`);
  const google = result.rules.indexOf(`DOMAIN,www.google.com,${routeGroups.google}`);
  assert.ok(daily >= 0 && daily < google);
  assert.ok(!result.rules.includes(`DOMAIN-SUFFIX,googleapis.com,${routeGroups.google}`));
});

test('can rerun after serialization and removes its groups if the active profile loses its candidates', () => {
  const initial = plain(apply(config));
  assert.deepEqual(plain(apply(initial)), initial);
  const newProfile = { ...initial, proxies: config.proxies.filter(proxy => ![japan, taiwan].includes(proxy.name)) };
  assert.deepEqual(plain(apply(newProfile)), { ...config, proxies: newProfile.proxies });
  assert.deepEqual(plain(apply({ mode: 'rule', rules: ['MATCH,DIRECT'] })), { mode: 'rule', rules: ['MATCH,DIRECT'] });
});

test('preserves existing name collisions and falls back when the requested node is missing', () => {
  const existing = { name: routeGroups.chatgpt, type: 'select', proxies: ['DIRECT'] };
  const base = { ...config, proxies: config.proxies.filter(proxy => proxy.name !== taiwan), 'proxy-groups': [existing] };
  const result = apply(base);
  assert.equal(result['proxy-groups'][0], existing);
  assert.equal(result['proxy-groups'][1]['default-selected'], japan);
  assert.ok(!result.rules.some(rule => rule.endsWith(`,${routeGroups.chatgpt}`)));
});
