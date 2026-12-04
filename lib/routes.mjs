export const routeGroups = Object.freeze({
  chatgpt: '测速 · OpenAI',
  codex: '测速 · OpenAI',
  antigravity: '测速 · Antigravity',
  google: '测速 · Google',
});

const rulesByGroup = [
  [routeGroups.chatgpt, [
    'DOMAIN-SUFFIX,chatgpt.com',
    'DOMAIN-SUFFIX,openai.com',
    'DOMAIN-SUFFIX,oaistatic.com',
    'DOMAIN-SUFFIX,oaiusercontent.com',
  ]],
  [routeGroups.antigravity, [
    'DOMAIN,daily-cloudcode-pa.googleapis.com',
    'DOMAIN,cloudcode-pa.googleapis.com',
    'DOMAIN,antigravity.google',
  ]],
  [routeGroups.google, [
    'DOMAIN,google.com',
    'DOMAIN,www.google.com',
    'DOMAIN,www.gstatic.com',
    'DOMAIN,ssl.gstatic.com',
  ]],
].map(([name, rules]) => [name, rules.map(rule => `${rule},${name}`)]);

const eligibleRegions = new Set(['JP', 'TW', 'SG', 'US', 'OTHER']);
const nonNodeTypes = /^(?:selector|select|url-?test|fallback|load-?balance|relay|direct|reject(?:-?drop)?|compatible|pass|block|global|unknown)$/i;
const nonNodeNames = /^(?:DIRECT|REJECT|REJECT-DROP|COMPATIBLE|PASS|GLOBAL)$/;

// Clash Verge evaluates the generated source independently of this module.
function applyRoutes(config, candidates, definitions, excludedTypes) {
  if (!config || typeof config !== 'object' || Array.isArray(config)) return config;

  const proxies = Array.isArray(config.proxies) ? config.proxies.slice() : [];
  const groups = Array.isArray(config['proxy-groups']) ? config['proxy-groups'].slice() : [];
  const rules = Array.isArray(config.rules) ? config.rules.slice() : [];
  const definedNames = new Set(proxies.filter(Boolean).map(proxy => proxy.name));
  const eligibleNames = new Set(proxies.filter(proxy => (
    proxy && typeof proxy.name === 'string' && !excludedTypes.test(proxy.type)
  )).map(proxy => proxy.name));
  const groupNames = new Set(groups.filter(Boolean).map(group => group.name));
  const members = candidates.filter(name => eligibleNames.has(name) && !groupNames.has(name));
  const generatedGroups = [];
  const generatedRules = [];
  const ownedGroups = new Set();
  const ownedRuleIndexes = new Set();

  for (const [name, block] of definitions) {
    const matching = groups.filter(group => group && group.name === name);
    const [previous] = matching;
    // Recognize the group shape and its contiguous rule block together.
    const matchesShape = matching.length === 1 && previous.type === 'select'
      && Object.keys(previous).length === 4 && Array.isArray(previous.proxies)
      && previous.proxies.length > 0 && previous['default-selected'] === previous.proxies[0];
    const start = matchesShape ? rules.findIndex((rule, index) => (
      rule === block[0] && block.every((entry, offset) => rules[index + offset] === entry)
    )) : -1;
    const owned = start >= 0;
    if (owned) {
      ownedGroups.add(previous);
      for (let offset = 0; offset < block.length; offset += 1) ownedRuleIndexes.add(start + offset);
    }
    if (members.length === 0 || definedNames.has(name) || (matching.length && !owned)) continue;

    generatedGroups.push({
      name,
      type: 'select',
      proxies: members.slice(),
      'default-selected': members[0],
    });
    generatedRules.push(...block);
  }

  const result = { ...config };
  if (Array.isArray(config.proxies)) result.proxies = proxies;
  if (Array.isArray(config['proxy-groups']) || generatedGroups.length) {
    result['proxy-groups'] = [...groups.filter(group => !ownedGroups.has(group)), ...generatedGroups];
  }
  if (Array.isArray(config.rules) || generatedRules.length) {
    result.rules = [...generatedRules, ...rules.filter((rule, index) => !ownedRuleIndexes.has(index))];
  }
  return result;
}

export function rulesScript(nodes, selectedName) {
  const candidates = [...new Set((Array.isArray(nodes) ? nodes : [])
    .filter(node => node && eligibleRegions.has(node.region) && typeof node.name === 'string'
      && node.name.trim() && !nonNodeTypes.test(node.type) && !nonNodeNames.test(node.name))
    .map(node => node.name))];
  const preferred = candidates.indexOf(selectedName);
  if (preferred > 0) candidates.unshift(...candidates.splice(preferred, 1));

  // Escape line separators in embedded data for compatibility with script engines.
  const literal = value => JSON.stringify(value).replace(/\u2028/g, '\\u2028').replace(/\u2029/g, '\\u2029');
  return `// Clash Verge 配置扩展脚本。请挂在要使用的配置上。
// 仅当该配置已启用且有合格候选线路时生效。请在 Clash Verge 界面切换到规则模式。
${applyRoutes.toString()}

function main(config, profileName) {
  return applyRoutes(config, ${literal(candidates)}, ${literal(rulesByGroup)}, ${nonNodeTypes});
}
`;
}
