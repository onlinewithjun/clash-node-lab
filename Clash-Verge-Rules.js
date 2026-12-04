// Clash Verge 配置扩展脚本。请挂在要使用的配置上。
// 仅当该配置已启用且有合格候选线路时生效。请在 Clash Verge 界面切换到规则模式。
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

function main(config, profileName) {
  return applyRoutes(config, ["SG - 新加坡 NF04","ChatGPT & AI 专线","DE - 德国","DE - 德国 - 03","DE - 德国2线","DE - 德国CN2 - 04","FR - 法国02","FR - 法国巴黎","IN - 印度孟买","JP - 东京 - 10","JP - 日本 - 01","JP - 日本 - 06","JP - 日本- 07","JP - 日本东京 - 02","JP - 日本原生 - 05","JP - 日本大阪 - 03","JP - 日本大阪 - 08","KR - 韩国 02","KR - 韩国首尔","MY - 马来西亚","PH - 菲律宾","SG - 新加坡 - 06","SG - 新加坡 01","SG - 新加坡 02","SG - 新加坡- 05","SG - 新加坡NF 03","TW - 台北hinet - 05","TW - 台北hinet - 06","TW - 台湾 04","TW - 台湾01","TW - 台湾ECO - 02","TW - 台湾专线 - 03","UK - 英国 - 01","UK - 英国 - 02","US - 圣何塞 - 04","US - 洛杉矶 - 02","US - 洛杉矶 - 09","US - 洛杉矶 - 13","US - 硅谷 - 12","US - 纽约 - 10","US - 美国 - 01","US - 美国 - NTT - 08","US - 美国BGP - 07","US - 美国原生 - 14","US - 美国西雅图 - 05","US - 美国西雅图 - 15","US - 美国鲨鱼 - 11","US - 美国鲨鱼2 - 06","US - 西雅图 - 03"], [["测速 · OpenAI",["DOMAIN-SUFFIX,chatgpt.com,测速 · OpenAI","DOMAIN-SUFFIX,openai.com,测速 · OpenAI","DOMAIN-SUFFIX,oaistatic.com,测速 · OpenAI","DOMAIN-SUFFIX,oaiusercontent.com,测速 · OpenAI"]],["测速 · Antigravity",["DOMAIN,daily-cloudcode-pa.googleapis.com,测速 · Antigravity","DOMAIN,cloudcode-pa.googleapis.com,测速 · Antigravity","DOMAIN,antigravity.google,测速 · Antigravity"]],["测速 · Google",["DOMAIN,google.com,测速 · Google","DOMAIN,www.google.com,测速 · Google","DOMAIN,www.gstatic.com,测速 · Google","DOMAIN,ssl.gstatic.com,测速 · Google"]]], /^(?:selector|select|url-?test|fallback|load-?balance|relay|direct|reject(?:-?drop)?|compatible|pass|block|global|unknown)$/i);
}
