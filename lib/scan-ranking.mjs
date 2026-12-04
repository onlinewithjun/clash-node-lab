const SITE_CATEGORIES = ['chatgpt', 'codex', 'antigravity', 'google'];
const PURPOSES = ['overall', ...SITE_CATEGORIES, 'download'];
const CATEGORY_WEIGHTS = { chatgpt: 0.25, codex: 0.25, antigravity: 0.15, google: 0.15, download: 0.2 };
const LATENCY_SCALE_MS = 500;
const BANDWIDTH_SCALE_MBPS = 100;
const REACHABLE_ONLY_DISCOUNT = 0.85;
const UNKNOWN_QUALITY_PRIOR = 0.5;
const MAX_ENTRIES = 3;
const MIN_OVERALL_CATEGORIES = 2;

function rowList(value) {
  return Array.isArray(value) ? value.filter(row => row && typeof row === 'object') : [];
}

function count(value) {
  if (typeof value === 'boolean') return value ? 1 : 0;
  return typeof value === 'number' && Number.isFinite(value) && value >= 0 ? value : null;
}

function finite(value) {
  return typeof value === 'number' && Number.isFinite(value) ? value : null;
}

function stableCompare(a, b) {
  return String(a ?? '').localeCompare(String(b ?? ''), 'en', { numeric: true });
}

function isHongKong(region) {
  if (typeof region !== 'string') return false;
  const label = region.normalize('NFKC').trim();
  if (!label) return false;
  return /^(HK|HKG|HONG\s*KONG)$/i.test(label) || label.includes('香港');
}

function hasSkip(row) {
  return row?.skip != null && row.skip !== '';
}

// Hong Kong exits and unverified exits are never recommended, in any ranking.
function eligibleExit(row) {
  if (row?.exit?.verified !== true) return false;
  return !isHongKong(row.region) && !isHongKong(row.exit?.region);
}

function healthRate(health) {
  const total = count(health?.total);
  const ok = count(health?.ok);
  if (total !== null && total > 0 && ok !== null) return Math.min(1, ok / total);
  return ok !== null && ok > 0 ? 1 : 0;
}

function previousIndex(previousByName) {
  if (!previousByName) return null;
  if (previousByName instanceof Map) return previousByName;
  if (Array.isArray(previousByName)) {
    return new Map(previousByName
      .map(row => [row?.name ?? row?.id, row])
      .filter(([key]) => key != null));
  }
  if (typeof previousByName === 'object') return new Map(Object.entries(previousByName));
  return null;
}

function previousLatency(previous) {
  if (!previous || typeof previous !== 'object') return null;
  const health = previous.health ?? previous;
  const ok = count(health?.ok);
  const p50 = finite(health?.p50);
  return ok !== null && ok > 0 && p50 !== null ? p50 : null;
}

// Consulted only when latency, success rate and jitter all tie: keep the node that
// was already healthy so the shortlist does not churn between scans.
function continuity(a, b, previous) {
  if (!previous) return 0;
  const before = previousLatency(previous.get(a.key));
  const now = previousLatency(previous.get(b.key));
  if (before !== null && now === null) return -1;
  if (before === null && now !== null) return 1;
  if (before === null || now === null) return 0;
  return before - now;
}

// Global latency median first, then success rate, jitter and a stable id.
// The caller already applied the latency threshold, so only eligibility is checked here.
export function selectTopK(rows, k, previousByName) {
  const requested = Number(k);
  const limit = Number.isFinite(requested) ? Math.max(0, Math.floor(requested)) : 0;
  if (!limit) return [];
  const previous = previousIndex(previousByName);
  const seen = new Set();
  const candidates = [];
  for (const row of rowList(rows)) {
    if (row.id == null || seen.has(row.id)) continue;
    seen.add(row.id);
    if (!eligibleExit(row) || hasSkip(row)) continue;
    const health = row.health ?? {};
    const ok = count(health.ok);
    const p50 = finite(health.p50);
    if (ok === null || ok <= 0 || p50 === null) continue;
    candidates.push({
      row,
      key: typeof row.name === 'string' ? row.name : row.id,
      p50,
      rate: healthRate(health),
      jitter: finite(health.jitter),
    });
  }
  candidates.sort((a, b) => a.p50 - b.p50
    || b.rate - a.rate
    || (a.jitter ?? Infinity) - (b.jitter ?? Infinity)
    || continuity(a, b, previous)
    || stableCompare(a.row.id, b.row.id));
  return candidates.slice(0, limit).map(candidate => candidate.row);
}

function latencyQuality(p50) {
  if (p50 === null) return UNKNOWN_QUALITY_PRIOR;
  return 1 / (1 + Math.max(0, p50) / LATENCY_SCALE_MS);
}

function bandwidthQuality(mbps) {
  if (mbps === null) return UNKNOWN_QUALITY_PRIOR;
  return Math.min(1, Math.log1p(Math.max(0, mbps)) / Math.log1p(BANDWIDTH_SCALE_MBPS));
}

function siteEvidence(row, category) {
  const site = row?.sites?.[category];
  if (!site || typeof site !== 'object') return null;
  const ok = count(site.ok);
  if (ok === null || ok <= 0) return null;
  const rawTotal = count(site.total);
  // Historic rows may lack the sample total; the successful samples are the best evidence available.
  const total = rawTotal !== null && rawTotal > 0 ? rawTotal : ok;
  const p50 = finite(site.p50);
  const status = typeof site.status === 'string' ? site.status : null;
  // auth_required only proves the endpoint was reachable, not that an account works.
  const discount = status === 'auth_required' ? REACHABLE_ONLY_DISCOUNT : 1;
  return {
    rate: Math.min(1, ok / total),
    ok,
    total,
    failures: Math.max(0, total - ok),
    p50,
    status,
    quality: Math.min(1, ok / total) * latencyQuality(p50) * discount,
  };
}

function downloadEvidence(row) {
  const download = row?.download;
  if (!download || typeof download !== 'object') return null;
  const ok = count(download.ok);
  if (ok === null || ok <= 0) return null;
  const rawTotal = count(download.total);
  const total = rawTotal !== null && rawTotal > 0 ? rawTotal : ok;
  const mbps = finite(download.mbps);
  return {
    rate: Math.min(1, ok / total),
    ok,
    total,
    failures: Math.max(0, total - ok),
    mbps,
    quality: Math.min(1, ok / total) * bandwidthQuality(mbps),
  };
}

function metricOf(values) {
  const metric = {};
  if (values.p50 !== null && values.p50 !== undefined) metric.p50 = values.p50;
  if (values.ok !== null && values.ok !== undefined) metric.ok = values.ok;
  if (values.total !== null && values.total !== undefined) metric.total = values.total;
  if (values.status) metric.status = values.status;
  if (values.mbps !== null && values.mbps !== undefined) metric.mbps = values.mbps;
  return metric;
}

function entryOf(row, metric) {
  return {
    nodeId: row.id,
    name: typeof row.name === 'string' ? row.name : String(row.id),
    region: row.exit?.region || row.region || 'UNKNOWN',
    metric,
  };
}

function siteEntries(rows, category) {
  const scored = [];
  for (const row of rows) {
    const evidence = siteEvidence(row, category);
    if (!evidence) continue;
    scored.push({ row, evidence });
  }
  scored.sort((a, b) => b.evidence.rate - a.evidence.rate
    || (a.evidence.p50 ?? Infinity) - (b.evidence.p50 ?? Infinity)
    || b.evidence.total - a.evidence.total
    || b.evidence.ok - a.evidence.ok
    || stableCompare(a.row.id, b.row.id));
  return scored.slice(0, MAX_ENTRIES).map(({ row, evidence }) => entryOf(row, metricOf(evidence)));
}

function downloadEntries(rows, category) {
  const scored = [];
  for (const row of rows) {
    const evidence = downloadEvidence(row);
    if (!evidence) continue;
    scored.push({ row, evidence });
  }
  scored.sort((a, b) => b.evidence.rate - a.evidence.rate
    || (b.evidence.mbps ?? -Infinity) - (a.evidence.mbps ?? -Infinity)
    || b.evidence.total - a.evidence.total
    || b.evidence.ok - a.evidence.ok
    || stableCompare(a.row.id, b.row.id));
  return scored.slice(0, MAX_ENTRIES).map(({ row, evidence }) => entryOf(row, metricOf(evidence)));
}

function overallEntries(rows) {
  const scored = [];
  for (const row of rows) {
    const qualities = {};
    let coverage = 0;
    let siteCoverage = 0;
    for (const category of SITE_CATEGORIES) {
      const evidence = siteEvidence(row, category);
      qualities[category] = evidence ? evidence.quality : 0;
      if (evidence) {
        coverage += 1;
        siteCoverage += 1;
      }
    }
    const download = downloadEvidence(row);
    qualities.download = download ? download.quality : 0;
    if (download) coverage += 1;
    // Sufficient evidence: two usable categories and at least one measured site.
    if (coverage < MIN_OVERALL_CATEGORIES || siteCoverage < 1) continue;
    const raw = PURPOSES.slice(1).reduce((sum, category) =>
      sum + CATEGORY_WEIGHTS[category] * qualities[category], 0);
    scored.push({
      row,
      coverage,
      score: Math.round(Math.min(100, Math.max(0, raw * 100)) * 100) / 100,
    });
  }
  scored.sort((a, b) => b.score - a.score
    || b.coverage - a.coverage
    || stableCompare(a.row.id, b.row.id));
  return scored.slice(0, MAX_ENTRIES).map(item => entryOf(item.row, {
    score: item.score,
    coverage: item.coverage,
  }));
}

export function buildRankings(rows) {
  const seen = new Set();
  const eligible = [];
  for (const row of rowList(rows)) {
    if (row.id == null || seen.has(row.id)) continue;
    seen.add(row.id);
    if (!eligibleExit(row) || hasSkip(row)) continue;
    eligible.push(row);
  }
  return PURPOSES.map(purpose => ({
    purpose,
    entries: purpose === 'overall' ? overallEntries(eligible)
      : purpose === 'download' ? downloadEntries(eligible)
        : siteEntries(eligible, purpose),
  }));
}
