const preferred = ['JP', 'TW', 'SG', 'US'];
const regions = [...preferred, 'OTHER', 'UNKNOWN'];
const transportFailures = new Set(['timeout', 'proxy_connect', 'connection', 'tls']);
const regionPatterns = {
  HK: /🇭🇰|香港|(?<![\p{L}\d])港(?=\d*(?:[^\p{L}\d]|$))|(?<![a-z\d])(?:hong[\s_-]*kong|hkg?)(?=\d*(?:[^a-z\d]|$))/iu,
  JP: /🇯🇵|日本|东京|東京|大阪|名古屋|(?<![\p{L}\d])日(?=\d*(?:[^\p{L}\d]|$))|(?<![a-z\d])(?:japan|tokyo|osaka|jpn?)(?=\d*(?:[^a-z\d]|$))/iu,
  TW: /🇹🇼|台灣|台湾|臺灣|臺湾|台北|臺北|台中|臺中|高雄|(?<![\p{L}\d])[台臺](?=\d*(?:[^\p{L}\d]|$))|(?<![a-z\d])(?:taiwan|taipei|twn?)(?=\d*(?:[^a-z\d]|$))/iu,
  SG: /🇸🇬|新加坡|狮城|獅城|(?<![a-z\d])(?:singapore|sgp?)(?=\d*(?:[^a-z\d]|$))/iu,
  US: /🇺🇸|美国|美國|洛杉矶|洛杉磯|纽约|紐約|西雅图|西雅圖|旧金山|舊金山|(?<![a-z\d])(?:united[\s_-]+states|u\.?s\.?a?|los[\s_-]+angeles|new[\s_-]+york|seattle|san[\s_-]+francisco)(?=\d*(?:[^a-z\d]|$))/iu,
  OTHER: /\p{Regional_Indicator}{2}|韩国|韓國|首尔|首爾|英国|英國|伦敦|倫敦|德国|德國|法国|法國|加拿大|澳大利亚|澳大利亞|澳洲|荷兰|荷蘭|印度|马来西亚|馬來西亞|泰国|泰國|越南|菲律宾|菲律賓|印尼|俄罗斯|俄羅斯|澳门|澳門|中国|中國|(?<![a-z\d])(?:kr|kor|korea|uk|gb|gbr|united[\s_-]+kingdom|london|de|deu|germany|fr|fra|france|ca|canada|au|aus|australia|nl|netherlands|in|india|my|malaysia|th|thailand|vn|vietnam|ph|philippines|id|indonesia|ru|russia|mo|macao|macau|cn|china)(?=\d*(?:[^a-z\d]|$))/iu,
};

export function regionOf(name) {
  const label = typeof name === 'string' ? name.normalize('NFKC') : '';
  if (regionPatterns.HK.test(label)) return 'HK';
  for (const region of [...preferred, 'OTHER']) {
    if (regionPatterns[region].test(label)) return region;
  }
  return 'UNKNOWN';
}

export function hardNetworkFailure(row, purpose) {
  return ['health', purpose].some(key => {
    const samples = row?.samples?.[key];
    return samples?.length >= 3 && samples.every(sample => transportFailures.has(sample.status));
  });
}

function normalizedRegion(value) {
  const region = typeof value === 'string' ? value.trim().toUpperCase() : '';
  return regions.includes(region) || region === 'HK' ? region : regionOf(value);
}

function nodeRegion(node) {
  const declared = normalizedRegion(node.region);
  const named = regionOf(node.name);
  if (declared === 'HK' || named === 'HK') return 'HK';
  return declared === 'UNKNOWN' ? named : declared;
}

function compareNodes(a, b) {
  return Number(Boolean(b.current)) - Number(Boolean(a.current))
    || String(a.name ?? '').localeCompare(String(b.name ?? ''), 'zh-CN', { numeric: true })
    || String(a.id).localeCompare(String(b.id), 'en', { numeric: true });
}

function sampleByRegion(nodes, limit, otherLimit) {
  const buckets = new Map(regions.map(region => [region, []]));
  for (const node of nodes) buckets.get(nodeRegion(node)).push(node);
  const selected = [];
  for (let index = 0; selected.length < limit; index += 1) {
    let added = false;
    for (const region of regions) {
      const node = buckets.get(region)[index];
      if (!node || (region === 'OTHER' && index >= otherLimit)) continue;
      selected.push(node);
      added = true;
      if (selected.length === limit) break;
    }
    if (!added) break;
  }
  return selected;
}

export function planNodes(nodes, { mode, purpose, requestedIds = [], previous = [], quickLimit = 24, verifiedIds = [] } = {}) {
  const requested = new Set(Array.isArray(requestedIds) ? requestedIds : []);
  const eligible = (Array.isArray(nodes) ? nodes : []).filter(node => {
    if (node?.id == null) return false;
    if (requested.size && !requested.has(node.id) && !(mode === 'deep' && node.current)) return false;
    const region = nodeRegion(node);
    return region !== 'HK' && (region !== 'UNKNOWN' || requested.has(node.id));
  });
  const verified = new Set(verifiedIds);
  eligible.sort((a,b) => Number(Boolean(b.current))-Number(Boolean(a.current)) ||
    Number(verified.has(b.id))-Number(verified.has(a.id)) || compareNodes(a,b));

  const ids = new Set();
  const names = new Set();
  const unique = [];
  for (const node of eligible) {
    const name = typeof node.name === 'string' ? node.name.normalize('NFKC').trim().toLowerCase() : '';
    const key = name && JSON.stringify([name, String(node.type ?? '').toLowerCase()]);
    if (ids.has(node.id) || (key && names.has(key))) continue;
    ids.add(node.id);
    if (key) names.add(key);
    unique.push(node);
  }

  if (mode !== 'deep') {
    return sampleByRegion(unique, quickLimit, requested.size ? quickLimit : (quickLimit < 24 ? 1 : 4));
  }

  const baseline = unique.find(node => node.current);
  const candidates = unique.filter(node => node !== baseline && (!requested.size || requested.has(node.id)));
  const selected = baseline ? [baseline] : [];
  const history = new Map(verifiedRows(previous).map(row => [row.id, evidence(row, purpose)]));
  const qualified = candidates.filter(node => history.get(node.id)?.ready);
  qualified.sort((a, b) => history.get(b.id).score - history.get(a.id).score || compareNodes(a, b));
  const otherLimit = requested.size ? 6 : 1;
  let otherSlots = baseline && nodeRegion(baseline) === 'OTHER' ? otherLimit - 1 : otherLimit;
  for (const node of qualified) {
    if (selected.length === 6) break;
    if (nodeRegion(node) === 'OTHER') {
      if (otherSlots === 0) continue;
      otherSlots -= 1;
    }
    selected.push(node);
  }
  const selectedIds = new Set(selected.map(node => node.id));
  const remaining = candidates.filter(node => !selectedIds.has(node.id));
  selected.push(...sampleByRegion(remaining, 6 - selected.length, otherSlots));
  return selected;
}

function number(value) {
  return typeof value === 'number' && Number.isFinite(value) && value >= 0 ? value : null;
}

function rate(metric) {
  const total = number(metric?.total);
  if (total === 0) return null;
  const ok = metric?.ok;
  if (typeof ok === 'boolean') return Number(ok);
  if (number(ok) === null || total === null || ok > total) return null;
  return ok / total;
}

function mainSite(purpose) {
  return ['codex', 'antigravity', 'google'].includes(purpose) ? purpose : 'chatgpt';
}

function evidence(row, purpose) {
  const health = rate(row.health);
  const jitter = number(row.health?.jitter) ?? 0;
  const healthLatency = number(row.health?.p50);
  if (purpose === 'download') {
    const success = rate(row.download);
    const mbps = number(row.download?.mbps);
    return {
      health, success, mbps,
      ready: health !== 0 && success > 0 && mbps > 0,
      score: Math.log1p(mbps ?? 0) * success * (0.8 + 0.2 * (health ?? 0.5)),
    };
  }

  const primary = mainSite(purpose);
  const success = rate(row.sites?.[primary]);
  const latency = number(row.sites?.[primary]?.p50);
  const secondary = ['chatgpt', 'codex', 'antigravity', 'google']
    .filter(site => site !== primary)
    .map(site => rate(row.sites?.[site]))
    .filter(value => value !== null);
  const secondaryRate = secondary.length ? secondary.reduce((sum, value) => sum + value, 0) / secondary.length : 0.5;
  return {
    health, success, latency,
    ready: health !== 0 && success > 0,
    score: 100 * success + 15 * (health ?? 0.5) + 5 * secondaryRate
      + 30 / (1 + (latency ?? 2000) / 250)
      + 5 / (1 + (healthLatency ?? 500) / 100 + jitter / 50),
  };
}

function verifiedRows(rows) {
  const unique = new Map();
  for (const row of Array.isArray(rows) ? rows : []) {
    if (row?.id == null || row.exit?.verified !== true || nodeRegion(row) === 'HK'
      || normalizedRegion(row.exit.region) === 'HK') continue;
    if (!unique.has(row.id)) unique.set(row.id, row);
  }
  return [...unique.values()];
}

export function leadersByPurpose(rows) {
  const verified = verifiedRows(rows);
  return ['chatgpt', 'codex', 'antigravity', 'google', 'download'].map(purpose => {
    const results = verified.map(row => ({row, metrics:evidence(row,purpose)}))
      .filter(item => item.metrics.ready)
      .sort((a,b) => b.metrics.score-a.metrics.score || compareNodes(a.row,b.row));
    const row = results[0]?.row;
    return row ? {purpose,nodeId:row.id,name:row.name,region:row.exit.region || row.region,
      metric:purpose==='download' ? row.download : row.sites[purpose]} : {purpose};
  });
}

function advantage(candidate, baseline, purpose) {
  if (!candidate.ready || candidate.success < 0.8 || baseline.health === 0) return null;
  if (candidate.health !== null && baseline.health !== null && candidate.health < baseline.health) return null;
  if (baseline.success === null || candidate.success < baseline.success) return null;
  if (candidate.success - baseline.success >= 0.2 - Number.EPSILON) return 'success';
  if (purpose === 'download') {
    return baseline.mbps > 0 && candidate.mbps >= baseline.mbps * 1.25 && candidate.mbps - baseline.mbps >= 5
      ? 'speed' : null;
  }
  return baseline.latency > 0 && candidate.latency !== null
    && candidate.latency <= baseline.latency * 0.8 && baseline.latency - candidate.latency >= 30
    ? 'latency' : null;
}

function widespreadFailure(items, key) {
  const observed = items.map(item => item.metrics[key]).filter(value => value !== null);
  return observed.length >= 2 && observed.filter(value => value === 0).length > observed.length / 2;
}

function describe(metrics, purpose) {
  const success = `${Math.round(metrics.success * 100)}%`;
  if (purpose === 'download') return `下载成功率 ${success}，吞吐 ${metrics.mbps ?? '未知'} Mbps`;
  const latency = metrics.latency === null ? '' : `，P50 ${metrics.latency} ms`;
  return `${mainSite(purpose)} 成功率 ${success}${latency}`;
}

export function recommend(results, { purpose, previous = [], liveCurrentId = null } = {}) {
  const items = verifiedRows(results).map(row => ({ row, metrics: evidence(row, purpose) }));
  if (!items.length) return null;

  const current = items.find(item => item.row.id === liveCurrentId);
  const history = new Map(verifiedRows(previous).map(row => [row.id, evidence(row, purpose)]));
  const before = history.get(liveCurrentId);
  const alternatives = items.filter(item => item !== current && item.metrics.ready);
  alternatives.sort((a, b) => b.metrics.score - a.metrics.score || compareNodes(a.row, b.row));
  const best = alternatives[0];
  const metricName = purpose === 'download' ? '下载' : mainSite(purpose);
  const widespread = widespreadFailure(items, 'health') ? '基础健康探测'
    : widespreadFailure(items, 'success') ? metricName : null;

  if (widespread) {
    return current ? { nodeId: current.row.id, status: 'hold', reason: `多数已验证节点的${widespread}探测全部失败，暂缓换线。` } : null;
  }
  if (!current) {
    return best ? { nodeId: best.row.id, status: 'candidate', reason: `${describe(best.metrics, purpose)}。当前线路缺少已验证的对照数据。` } : null;
  }

  const baselineId = current.row.id;
  const hold = reason => ({ nodeId: baselineId, status: 'hold', reason, baselineId });
  const choice = (item, status, reason) => ({ nodeId: item.row.id, status, reason, baselineId });
  const healthFailed = current.metrics.health === 0;
  const siteFailed = purpose !== 'download' && current.metrics.success === 0;
  const repeatedHealth = healthFailed && before?.health === 0;
  const repeatedSite = siteFailed && before?.success === 0;
  const failure = repeatedHealth || (healthFailed && !repeatedSite) ? '基础健康探测' : siteFailed ? metricName : null;
  if (failure) {
    const recovery = alternatives.find(item => item.metrics.health >= 0.8 && item.metrics.success >= 0.8);
    if (!recovery) return hold(`当前线路的${failure}全部失败，尚无可用的已验证替代线路。`);
    const repeated = repeatedHealth || repeatedSite;
    return choice(recovery, repeated ? 'failover' : 'retest',
      `当前线路的${failure}${repeated ? '连续两轮' : '本轮'}全部失败。替代线路${describe(recovery.metrics, purpose)}。`);
  }

  const leaders = alternatives.map(item => ({ item, lead: advantage(item.metrics, current.metrics, purpose) }))
    .filter(entry => entry.lead);
  const repeated = leaders.find(({ item, lead }) => {
    const prior = history.get(item.row.id);
    return before && prior && item.metrics.health >= 0.8 && prior.health >= 0.8
      && advantage(prior, before, purpose) === lead;
  });
  if (repeated) {
    const { item } = repeated;
    return choice(item, 'switch', `连续两轮在同一指标明显领先。本轮候选${describe(item.metrics, purpose)}，当前线路${describe(current.metrics, purpose)}。`);
  }
  if (leaders.length) {
    const { item } = leaders[0];
    return choice(item, 'retest', `本轮候选${describe(item.metrics, purpose)}，当前线路${describe(current.metrics, purpose)}。复测确认领先能否持续。`);
  }
  if (!current.metrics.ready && best) {
    return choice(best, 'retest', `候选${describe(best.metrics, purpose)}。当前线路缺少可用的${metricName}数据，需复测对照。`);
  }
  return hold(current.metrics.ready
    ? `当前线路${describe(current.metrics, purpose)}，继续使用当前线路。`
    : `当前线路缺少可用的${metricName}数据，暂缓换线。`);
}
