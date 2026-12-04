import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { createHash, randomUUID } from 'node:crypto';
import { mkdir, readFile, rename, unlink, writeFile } from 'node:fs/promises';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import { control, coreExe, dataDir, liveSnapshot, physicalInterface, profile } from './lib/windows.mjs';
import { killWorkers, maxLatencyMs, probeDownloads, probeNode } from './lib/probes.mjs';
import { hardNetworkFailure, leadersByPurpose, planNodes, recommend, regionOf } from './lib/ranking.mjs';
import { routeGroups, rulesScript } from './lib/routes.mjs';
import { buildRankings, selectTopK } from './lib/scan-ranking.mjs';

const opts = new Set(process.argv.slice(2));
const port = Number(process.env.CNL_PORT || 8765);
if (!Number.isInteger(port) || port < 1024 || port > 65535) throw Error('CNL_PORT 无效。');
const host = `127.0.0.1:${port}`;
const origin = `http://${host}`;
const session = randomUUID();
const writeEnabled = opts.has('--enable-switch');
const historyFile = path.join(dataDir, 'history.json');
const rollbackFile = path.join(dataDir, 'rollback.json');
const pendingRollbackFile = path.join(dataDir, 'pending-rollback.json');
const controlledGroups = [...new Set(Object.values(routeGroups))];
const supportedPurposes = new Set(['overall','chatgpt','codex','antigravity','google','download']);
const builtins = new Set(['Direct','Reject','RejectDrop','Compatible','Pass','PassRule','DNS']);
const mib = 1024*1024;
const verifyWindow = 60*60*1000;
const recommendationWindow = 45*60*1000;
const lastAuto = new Map();
await mkdir(dataDir, {recursive:true});
let history = await loadHistory();
let run = null;
let batch = null;
let latestAdvice = null;
let auto = false;
let autoCursor = 0;
let updatingRoute = false;
let knownInventory = null;
let knownPhysical = null;

function fault(message, status = 400) {
  return Object.assign(Error(message), {status});
}

async function loadHistory() {
  try {
    const data = JSON.parse(await readFile(historyFile,'utf8'));
    return Array.isArray(data) ? data.slice(0,30) : [];
  } catch (error) {
    if (error.code !== 'ENOENT') console.error('无法读取测速历史。');
    return [];
  }
}

async function writeJson(file, data) {
  const temp = `${file}.${process.pid}.tmp`;
  await writeFile(temp, JSON.stringify(data), 'utf8');
  await rename(temp, file);
}

function nodeId(name, type) {
  return createHash('sha256').update(JSON.stringify([name,type])).digest('hex').slice(0,20);
}

function activeGroup(snapshot, purpose) {
  if (snapshot.config.mode === 'global') return 'GLOBAL';
  return snapshot.config.mode === 'rule' ? routeGroups[purpose] : null;
}

function leaf(proxies, initial) {
  const seen = new Set();
  let key = initial;
  while (key && proxies[key]?.all && !seen.has(key)) {
    seen.add(key);
    key=proxies[key].now;
  }
  return key;
}

function nodesFrom(snapshot, purpose) {
  const {proxies} = snapshot;
  const current = leaf(proxies,activeGroup(snapshot,purpose));
  return Object.values(proxies).filter(proxy => !proxy.all && !builtins.has(proxy.type))
    .map(proxy => ({id:nodeId(proxy.name,proxy.type),name:proxy.name,region:regionOf(proxy.name),type:proxy.type,current:proxy.name===current}))
    .filter(node => node.region !== 'HK');
}

function groupsFrom(snapshot, nodes) {
  const allowed = snapshot.config.mode==='global' ? ['GLOBAL'] : snapshot.config.mode==='rule' ? controlledGroups : [];
  const byName = new Map(nodes.map(node=>[node.name,node]));
  return allowed.flatMap(name => {
    const group = snapshot.proxies[name];
    if (group?.type !== 'Selector') return [];
    const members=group.all.filter(member=>byName.has(member)).map(member=>({id:byName.get(member).id,name:member}));
    return [{name,selected:group.now,members}];
  });
}

async function inventory() {
  if (knownInventory && Date.now()-knownInventory.at < 2500) return knownInventory.promise;
  const promise = liveSnapshot();
  knownInventory = {at:Date.now(),promise};
  return promise;
}

async function getPhysical(refresh = false) {
  if (!refresh && knownPhysical && Date.now()-knownPhysical.at < 60000) return knownPhysical.promise;
  const promise = physicalInterface();
  knownPhysical={at:Date.now(),promise};
  return promise;
}

function networkKey(physical, source) {
  return createHash('sha256').update(JSON.stringify([physical,os.hostname(),source.proxies])).digest('hex');
}

function rolloutState(snapshot) {
  if (snapshot.config.mode !== 'rule') return {ready:false,reason:'现网处于全局模式。独立选线需要先加载规则脚本并切到规则模式。'};
  if (!controlledGroups.every(group=>snapshot.proxies[group]?.type==='Selector')) {
    return {ready:false,reason:'当前订阅尚未加载完整的测速策略组。'};
  }
  return {ready:true,reason:writeEnabled ? '独立选线可用。' : '策略组已加载，当前面板以只读方式运行。'};
}

async function state() {
  const [liveResult, physical] = await Promise.allSettled([inventory(),getPhysical()]);
  const live = {mode:null,tun:null,interface:physical.value?.name || '',groups:[],switchesEnabled:false};
  let nodes = [];
  let rollout = {ready:false,reason:'Clash 未连接。'};
  if (liveResult.status==='fulfilled') {
    const snapshot = liveResult.value;
    nodes = nodesFrom(snapshot,run?.purpose);
    rollout=rolloutState(snapshot);
    Object.assign(live,{mode:snapshot.config.mode,tun:snapshot.config.tun?.enable,
      groups:groupsFrom(snapshot,nodes),switchesEnabled:writeEnabled && (snapshot.config.mode==='global' || rollout.ready)});
  } else {
    live.error='无法连接 Clash Verge，请确认它正在运行。';
  }
  if (physical.status==='rejected') live.error=physical.reason.message;
  if (!coreExe) live.error='找不到 Mihomo 程序，请设置 CNL_MIHOMO。';
  if (!writeEnabled && !live.error) live.switchReason='当前以只读方式启动。';
  return {session,live,nodes,run,capabilities:{app:'clash-node-lab',apiVersion:2,fullScan:true,regionScan:true,defaultTopK:12},
    history:history.slice(0,6).map(({network,...value})=>({...value,
      leaders:value.leaders || leadersByPurpose(value.results),rankings:value.rankings || buildRankings(value.results)})),
    advice:latestAdvice,settings:{auto},rollout};
}

function normalizeRequestedRegions(raw) {
  if (raw === undefined || raw === null) return null;
  if (!Array.isArray(raw) || raw.length > 10) throw fault('地区筛选参数无效。');
  const normalized = [];
  for (const item of raw) {
    if (typeof item !== 'string') throw fault('地区筛选参数无效。');
    const code = item.trim().toUpperCase();
    if (!code || code.length > 16 || !/^[A-Z0-9_-]+$/.test(code)) throw fault('地区筛选参数无效。');
    if (code === 'HK') throw fault('香港地区已固定排除，不可选择。');
    if (!normalized.includes(code)) normalized.push(code);
  }
  return normalized.length ? normalized : null;
}

async function beginRun(body, background = false) {
  if (batch) throw fault('已有测速正在运行。',409);
  if (!['quick','deep','all','region'].includes(body.mode) || !supportedPurposes.has(body.purpose)) throw fault('未知测速模式或用途。');
  if (body.nodeIds !== undefined && (!Array.isArray(body.nodeIds) || body.nodeIds.length>200 ||
    body.nodeIds.some(id=>typeof id!=='string' || id.length!==20))) throw fault('节点列表无效。');
  const regions = normalizeRequestedRegions(body.regions);
  if (body.mode === 'region' && !regions) throw fault('按地区测速需要至少选择一个地区。');
  const controller = new AbortController();
  const request = {id:randomUUID(), mode:body.mode, purpose:body.purpose,status:'running',
    completed:0,total:0,bytes:0,results:[]};
  if (regions) request.regions = regions;
  if (body.mode==='all' || body.mode==='region') {
    const topK=body.topK ?? 12;
    if (!Number.isInteger(topK) || topK<3 || topK>24) throw fault('Top K 必须是 3 到 24 的整数。');
    if (body.nodeIds?.length) throw fault('全地区或按地区测速自动覆盖所选范围的全部候选。');
    request.topK=topK;
  }
  batch = controller;
  run = request;
  latestAdvice=null;
  const deadline=setTimeout(() => {
    if (batch!==controller || request.status!=='running') return;
    request.timeLimit=true;
    controller.abort();
    killWorkers();
  }, request.mode==='quick' ? 30000 : request.mode==='all' ? 240000 : request.mode==='region' ? 180000 : 120000);
  void executeBatch(request,controller,body.nodeIds,background).catch(error => {
    request.status=request.timeLimit ? 'partial' : controller.signal.aborted ? 'cancelled' : 'error';
    if (request.timeLimit) {
      request.leaders=leadersByPurpose(request.results);
      request.rankings=buildRankings(request.results);
    }
    if (!controller.signal.aborted) request.error=error.message;
  }).finally(() => {
    clearTimeout(deadline);
    if (batch === controller) batch=null;
  });
  return {ok:true};
}

async function executeBatch(request, controller, requestedIds, background) {
  const {signal} = controller;
  const [snapshot, source, physical] = await Promise.all([liveSnapshot(),profile(),getPhysical(true)]);
  signal.throwIfAborted();
  const {mode,purpose} = request;
  const network = networkKey(physical,source);
  const recent=history.filter(item=>item.network===network && item.purpose===purpose && Date.now()-Date.parse(item.time)<recommendationWindow);
  const recentVerified=history.filter(item=>item.network===network && Date.now()-Date.parse(item.time)<verifyWindow)
    .flatMap(item=>item.results).filter(row=>row.exit?.verified && row.health?.ok>0);
  const allNodes=nodesFrom(snapshot,purpose);
  const regionFilter = Array.isArray(request.regions) && request.regions.length ? new Set(request.regions) : null;
  const nodes = regionFilter ? allNodes.filter(node => regionFilter.has(String(node.region || 'UNKNOWN').toUpperCase())) : allNodes;
  const expectedCurrent=allNodes.find(node=>node.current);
  if (regionFilter && !nodes.length) throw Error('所选地区没有可用节点。');
  if (requestedIds?.length && !requestedIds.some(id=>nodes.some(node=>node.id===id))) throw Error('选择的节点已不可用。');
  const full=mode==='all' || mode==='region';
  const staged=full || (mode==='deep' && Boolean(requestedIds?.length));
  const scope=full ? nodes.map(node=>node.id) : requestedIds;
  const planned=planNodes(nodes,{mode:staged ? 'quick' : mode,purpose,requestedIds:scope,previous:recent[0]?.results,
    quickLimit:staged ? scope.length : requestedIds?.length ? 24 : 8, verifiedIds:recentVerified.map(row=>row.id)});
  if (!planned.length) throw Error('没有符合范围的节点。');
  const maximum=(full ? request.topK+4 : mode==='deep' && !background ? 26 : 3)*mib;
  const budget={remaining:maximum};
  const baselineEvidence=recentVerified.find(row=>row.id===expectedCurrent?.id);
  const context={source,physical,mode,signal,budget,baselineEvidence,background};
  request.total=planned.length;
  request.maxLatencyMs=maxLatencyMs;
  request.queuedIds=planned.map(node=>node.id);
  const byId=new Map(planned.map(node=>[node.id,node]));
  async function measureBatch(items, measure, accept, concurrency = 4) {
    let cursor=0;
    async function worker() {
      while (cursor<items.length && !signal.aborted && budget.remaining>0) {
        const result=await measure(items[cursor++]);
        if (!signal.aborted) accept(result);
        request.bytes=maximum-budget.remaining;
      }
    }
    await Promise.all(Array.from({length:Math.min(concurrency,items.length)},worker));
  }
  if (staged) request.phase='screen';
  await measureBatch(planned,node=>probeNode(node,staged ? {...context,mode:'quick',screenOnly:true} : context), result=>{
    request.results.push(result);
    request.completed++;
  }, full ? 8 : 4);
  if (staged && !signal.aborted) {
    const candidates=request.results.filter(row=>row.exit?.verified && !row.skip)
      .sort((a,b)=>a.health.p50-b.health.p50 || a.id.localeCompare(b.id));
    const priorNetworkRun=history.find(item=>item.network===network && Date.now()-Date.parse(item.time)<verifyWindow);
    const shortlisted=full ? selectTopK(candidates,request.topK,priorNetworkRun?.results) : candidates.slice(0,6);
    const ids=new Set(shortlisted.map(row=>row.id));
    request.shortlistIds=[...ids];
    for (const row of candidates) if (!ids.has(row.id)) row.skip='not_shortlisted';
    request.phase='sites';
    request.siteProgress={completed:0,total:shortlisted.length};
    await measureBatch(shortlisted,seed=>probeNode(byId.get(seed.id),{...context,seed}),result=>{
      const index=request.results.findIndex(row=>row.id===result.id);
      request.results[index]=result;
      request.siteProgress.completed++;
      request.leaders=leadersByPurpose(request.results);
      request.rankings=buildRankings(request.results);
    }, full ? 6 : 4);
  }
  if (!background && !signal.aborted) {
    request.phase='download';
    const available=request.results.filter(row=>row.exit?.verified && row.health.ok>0 && !row.skip)
      .sort((a,b) => b.health.ok/b.health.total - a.health.ok/a.health.total || a.health.p50-b.health.p50 ||
        a.id.localeCompare(b.id));
    const downloadRows=mode==='quick' ? available.slice(0,2) : available;
    request.downloadProgress={completed:0,total:downloadRows.length};
    await probeDownloads(downloadRows.map(row=>({node:byId.get(row.id),row})), context, () => {
      if (!signal.aborted) request.downloadProgress.completed++;
      request.bytes=maximum-budget.remaining;
      request.leaders=leadersByPurpose(request.results);
      request.rankings=buildRankings(request.results);
    });
  }
  if (signal.aborted && !request.timeLimit) {
    request.status='cancelled';
    return;
  }
  const checked=request.timeLimit ? null : await liveSnapshot().catch(()=>null);
  if (signal.aborted && !request.timeLimit) {
    request.status='cancelled';
    return;
  }
  const current=checked && nodesFrom(checked,purpose).find(node=>node.current);
  const baselineValid=checked && current?.id===expectedCurrent?.id && snapshot.config.mode===checked.config.mode;
  const lastComparable=history.find(item=>item.purpose===purpose && item.mode===mode);
  const prior=recent.includes(lastComparable) && lastComparable.baselineId===current?.id ? lastComparable : null;
  if (baselineValid) {
    const measuredForRanking = rows => rows?.map(row => row.id===current?.id && row.baselineFailure
      ? {...row,exit:{verified:true,region:row.baselineFailure}} : row);
    latestAdvice=recommend(measuredForRanking(request.results),
      {purpose,mode,previous:measuredForRanking(prior?.results),liveCurrentId:current?.id});
  }
  if (mode==='quick' && latestAdvice?.status==='switch') {
    latestAdvice={...latestAdvice,status:'retest',reason:'快测候选持续领先，建议进行深测。'};
  }
  const baseline=request.results.find(row=>row.id===current?.id);
  if (latestAdvice?.status==='failover' && (!hardNetworkFailure(baseline,purpose) ||
      !hardNetworkFailure(prior?.results.find(row=>row.id===current?.id),purpose))) {
    latestAdvice={...latestAdvice,status:'retest',reason:'请求失败的证据不足以确认持续线路故障。'+latestAdvice.reason};
  }
  request.leaders=leadersByPurpose(request.results);
  request.rankings=buildRankings(request.results);
  const record={id:request.id,mode,purpose,time:new Date().toISOString(),network,background,
    regions:request.regions,
    leaders:request.leaders,rankings:request.rankings,timeLimit:request.timeLimit,total:request.total,
    completed:request.completed,topK:request.topK,shortlistIds:request.shortlistIds,maxLatencyMs,queuedIds:request.queuedIds,
    baselineId:baselineValid ? current?.id : null,results:request.results};
  history=[record,...history].slice(0,30);
  await writeJson(historyFile,history);
  request.status=request.timeLimit ? 'partial' : 'done';
  if (!request.timeLimit && background && prior?.background && auto && mode==='deep' && latestAdvice?.status==='failover') {
    const group=activeGroup(checked,purpose);
    if (group && controlledGroups.includes(group) && Date.now()-(lastAuto.get(group)||0)>20*60*1000) {
      const target=request.results.find(row=>row.id===latestAdvice.nodeId);
      const targetSite=target?.sites?.[purpose];
      if (target?.health?.ok>=8 && targetSite?.total===3 && targetSite.ok===3) {
        await applySwitch({group,nodeId:target.id,expected:checked.proxies[group].now},true).then(() => {
          lastAuto.set(group,Date.now());
          latestAdvice={...latestAdvice,reason:'已执行故障转移。'+latestAdvice.reason};
        }).catch(error => { latestAdvice={...latestAdvice,reason:'故障转移未执行。'+error.message}; });
      }
    }
  }
}

async function reconcilePending(snapshot) {
  let pending;
  try { pending=JSON.parse(await readFile(pendingRollbackFile,'utf8')); }
  catch (error) {
    if (error.code==='ENOENT') return;
    throw fault('无法读取待核对的切换记录。',409);
  }
  const group=snapshot.proxies[pending.group];
  if (snapshot.config.mode!==pending.mode || group?.type!=='Selector') {
    throw fault('上次切换结果待核对，当前策略组或模式已改变。',409);
  }
  if (group.now===pending.groupExpected) {
    await rename(pendingRollbackFile,rollbackFile);
  } else if (group.now===pending.selected) {
    await unlink(pendingRollbackFile);
  } else {
    throw fault('上次切换结果待核对，请查看离线恢复记录。',409);
  }
}

async function applySwitch(body, automating = false) {
  if (!writeEnabled) throw fault('当前面板未启用切换。',403);
  if (updatingRoute || (batch && !automating)) throw fault('请等测速或切换完成。',409);
  if (typeof body.group!=='string' || typeof body.nodeId!=='string' || typeof body.expected!=='string') throw fault('请选择有效的策略组和节点。');
  updatingRoute=true;
  try {
    const [snapshot,source,physical]=await Promise.all([liveSnapshot(),profile(),getPhysical(true)]);
    await reconcilePending(snapshot);
    const nodes=nodesFrom(snapshot,run?.purpose);
    const group=groupsFrom(snapshot,nodes).find(entry=>entry.name===body.group);
    if (!group) throw fault('策略组不可切换或当前模式已变化。',409);
    if (group.selected!==body.expected) throw fault('Clash 已被其他操作切换，请刷新后再试。',409);
    const node=group.members.find(candidate=>candidate.id===body.nodeId);
    if (!node) throw fault('此节点不在该策略组中。');
    if (node.name===group.selected) return {ok:true};
    const network=networkKey(physical,source);
    const verified=history.some(item=>item.network===network && Date.now()-Date.parse(item.time)<verifyWindow &&
      item.results.some(row=>row.id===node.id && row.exit.verified && row.exit.region!=='HK' && row.health.ok>0));
    if (!verified) throw fault('请先在当前网络下验证此节点出口和连通性。',409);
    const endpoint='/proxies/'+encodeURIComponent(group.name);
    const [beforeGroup,beforeConfig]=await Promise.all([control(snapshot.pipe,endpoint),control(snapshot.pipe,'/configs')]);
    if (beforeGroup.now!==group.selected || beforeConfig.mode!==snapshot.config.mode) {
      throw fault('切换前发现线路或模式已变化。',409);
    }
    await writeJson(pendingRollbackFile,{scope:'selector',mode:snapshot.config.mode,group:group.name,
      selected:group.selected,groupExpected:node.name});
    await control(snapshot.pipe,endpoint,'PUT',{name:node.name});
    if ((await control(snapshot.pipe,endpoint)).now!==node.name) throw fault('未确认线路切换，请检查 Clash 和离线恢复记录。',409);
    await rename(pendingRollbackFile,rollbackFile);
    knownInventory=null;
    return {ok:true};
  } finally {
    updatingRoute=false;
  }
}

async function undoSwitch() {
  if (!writeEnabled) throw fault('当前面板未启用切换。',403);
  if (updatingRoute || batch) throw fault('请等测速或切换完成。',409);
  updatingRoute=true;
  try {
    const snapshot=await liveSnapshot();
    await reconcilePending(snapshot);
    let restore;
    try { restore=JSON.parse(await readFile(rollbackFile,'utf8')); }
    catch { throw fault('没有可撤回的切换记录。',409); }
    if (snapshot.config.mode!==restore.mode) throw fault('Clash 模式已变化，请通过离线恢复工具检查。',409);
    const group=snapshot.proxies[restore.group];
    if (group?.type!=='Selector' || !group.all.includes(restore.selected) || group.now!==restore.groupExpected) {
      throw fault('当前选线与恢复记录不符，未撤回。',409);
    }
    const endpoint='/proxies/'+encodeURIComponent(restore.group);
    await control(snapshot.pipe,endpoint,'PUT',{name:restore.selected});
    if ((await control(snapshot.pipe,endpoint)).now!==restore.selected) throw fault('未能确认撤回结果。',409);
    knownInventory=null;
    return {ok:true};
  } finally {
    updatingRoute=false;
  }
}

function write(response,status,payload,type='application/json; charset=utf-8',extra={}) {
  response.writeHead(status,{'Content-Type':type,'Cache-Control':'no-store','X-Content-Type-Options':'nosniff',
    'Content-Security-Policy':"default-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'", ...extra});
  response.end(type.startsWith('application/json') ? JSON.stringify(payload) : payload);
}

async function bodyOf(request) {
  if (request.headers['x-lab-session']!==session || request.headers.origin!==origin ||
      !/^application\/json(?:\s*;|$)/i.test(request.headers['content-type']||'')) throw fault('请求来源未获本地授权。',403);
  const chunks=[];
  let length=0;
  for await (const chunk of request) {
    length+=chunk.length;
    if (length>65536) throw fault('请求体过大。',413);
    chunks.push(chunk);
  }
  try {
    const result=JSON.parse(Buffer.concat(chunks));
    if (!result || Array.isArray(result) || typeof result!=='object') throw Error();
    return result;
  } catch { throw fault('请求格式无效。'); }
}

const server=http.createServer(async (req,res) => {
  try {
    if (req.headers.host!==host || req.headers['sec-fetch-site']==='cross-site') throw fault('仅允许本机访问。',403);
    const pathname=new URL(req.url,origin).pathname;
    if (req.method==='GET' && pathname==='/api/state') return write(res,200,await state());
    if (req.method==='GET' && pathname==='/api/rules-preview') {
      const [snapshot,source,physical]=await Promise.all([liveSnapshot(),profile(),getPhysical()]);
      const network=networkKey(physical,source);
      const exits=new Map();
      for (const item of history) {
        if (item.network!==network || Date.now()-Date.parse(item.time)>verifyWindow) continue;
        for (const row of item.results) if (row.exit?.region && !exits.has(row.id)) exits.set(row.id,row.exit);
      }
      const nodes=nodesFrom(snapshot,'codex').map(node => {
        const exit=exits.get(node.id);
        if (exit?.region==='HK') return {...node,region:'HK'};
        if (node.region==='UNKNOWN' && exit?.verified) {
          return {...node,region:['JP','TW','SG','US'].includes(exit.region) ? exit.region : 'OTHER'};
        }
        return node;
      });
      const script=rulesScript(nodes,leaf(snapshot.proxies,'GLOBAL'));
      return write(res,200,script,'text/javascript; charset=utf-8',{'Content-Disposition':'attachment; filename="clash-node-lab-rules.js"'});
    }
    if (req.method!=='POST') throw fault('路径不存在。',404);
    const body=await bodyOf(req);
    if (pathname==='/api/run') return write(res,202,await beginRun(body));
    if (pathname==='/api/stop') {
      if (body.runId && body.runId!==run?.id) throw fault('这轮测速已更换，请刷新后再试。',409);
      if (batch && ['running','stopping'].includes(run.status)) {
        run.status='stopping';
        batch.abort();
        killWorkers();
      }
      return write(res,200,{ok:true,status:run?.status});
    }
    if (pathname==='/api/switch') return write(res,200,await applySwitch(body));
    if (pathname==='/api/undo') return write(res,200,await undoSwitch());
    if (pathname==='/api/settings') {
      if (typeof body.auto!=='boolean') throw fault('动态设置无效。');
      if (body.auto && (!writeEnabled || !rolloutState(await liveSnapshot()).ready)) {
        throw fault('动态选线需要规则模式、完整策略组和写入权限。',409);
      }
      auto=body.auto;
      return write(res,200,{ok:true});
    }
    throw fault('路径不存在。',404);
  } catch (error) {
    const status=error.status || 500;
    if (!res.headersSent) write(res,status,{ok:false,error:status===500 ? '本地操作失败，请查看启动窗口。' : error.message});
    if (status===500) console.error(error.message);
  }
});

const autoscan=setInterval(async () => {
  if (!auto || batch || updatingRoute) return;
  try {
    const snapshot=await liveSnapshot();
    if (!rolloutState(snapshot).ready) { auto=false; return; }
    const purpose=['codex','antigravity','google'][autoCursor++%3];
    await beginRun({mode:'deep',purpose},true);
  } catch (error) { console.error('动态巡检：'+error.message); }
},10*60*1000);
autoscan.unref();

server.on('error',error => {
  console.error(error.code==='EADDRINUSE' ? `${host} 端口已被占用。可设置 CNL_PORT 更换端口。` : error.message);
  process.exitCode=1;
});
server.listen(port,'127.0.0.1',() => {
  console.log(`Clash 节点测速本机服务  ${host}`);
  if (opts.has('--open-desktop')) {
    const executable = fileURLToPath(new URL('./ClashNodeLab.exe', import.meta.url));
    const desktop = spawn(executable, {detached:true, stdio:'ignore'});
    desktop.on('error', error => console.error('无法打开 Windows 客户端：'+error.message));
    desktop.unref();
  }
});
for (const signal of ['SIGINT','SIGTERM']) process.once(signal,() => {
  batch?.abort();
  killWorkers();
  server.close();
});
process.on('exit',killWorkers);
