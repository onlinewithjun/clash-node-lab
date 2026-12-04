import { spawn } from 'node:child_process';
import { createHash, randomBytes } from 'node:crypto';
import { addAbortListener, once } from 'node:events';
import { mkdtemp, rm, unlink, writeFile } from 'node:fs/promises';
import http from 'node:http';
import https from 'node:https';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import { performance } from 'node:perf_hooks';
import tls from 'node:tls';
import { setTimeout as pause } from 'node:timers/promises';
import { coreExe, physicalSocket, trackPhysicalNetwork, untrackPhysicalNetwork } from './windows.mjs';

const active = new Set();
const traceUrl = 'https://www.cloudflare.com/cdn-cgi/trace';
const healthUrl = 'https://www.gstatic.com/generate_204';
const downloadUrl = 'https://speed.cloudflare.com/__down';
const mib = 1024 * 1024;
const siteUrls = {
  chatgpt: 'https://chatgpt.com/',
  codex: 'https://chatgpt.com/backend-api/codex/responses',
  antigravity: 'https://daily-cloudcode-pa.googleapis.com/v1internal:loadCodeAssist',
  google: 'https://www.google.com/',
};
const websocketGuid = '258EAFA5-E914-47DA-95CA-C5AB0DC85B11';
export const maxLatencyMs = 1500;

export function killWorkers() {
  for (const child of active) child.kill();
}

async function reservePort() {
  const socket = net.createServer();
  socket.listen(0, '127.0.0.1');
  await once(socket, 'listening');
  const {port} = socket.address();
  await new Promise(resolve => socket.close(resolve));
  return port;
}

export function resolveProxyChain(source, nodeName) {
  const loaded = new Map((source?.proxies || []).map(proxy => [proxy.name, proxy]));
  const chain = [];
  let next = loaded.get(nodeName);
  while (next && !chain.some(proxy => proxy.name === next.name)) {
    chain.push(next);
    if (!next['dialer-proxy']) break;
    next = loaded.get(next['dialer-proxy']);
  }
  if (!chain.length || chain.at(-1)['dialer-proxy']) return null;
  return chain;
}

async function startCore(proxies, source, physical, signal, listenerTargets = [proxies[0].name]) {
  signal.throwIfAborted();
  if (!coreExe) throw Error('找不到 Mihomo 程序。');
  const ports = new Map();
  const listeners = [];
  for (let i = 0; i < listenerTargets.length; i++) {
    const port = await reservePort();
    ports.set(listenerTargets[i], port);
    listeners.push({name:`local-probe-${i}`, type:'http', listen:'127.0.0.1', port, proxy:listenerTargets[i]});
  }
  const firstPort = listeners[0].port;
  const dir = await mkdtemp(path.join(os.tmpdir(), 'clash-node-lab-'));
  const configFile = path.join(dir, 'runner.json');
  const bootstrap = (source.dns?.['default-nameserver'] || []).filter(value => typeof value === 'string' && net.isIP(value) === 4);
  const nameservers = bootstrap.length ? bootstrap : ['223.5.5.5', '119.29.29.29'];
  const config = {
    mode:'rule', 'log-level':'silent', 'allow-lan':false, ipv6:false,
    'interface-name':physical.name, 'geo-auto-update':false,
    profile:{'store-selected':false, 'store-fake-ip':false},
    tun:{enable:false},
    dns:{enable:true, ipv6:false, 'enhanced-mode':'redir-host', 'default-nameserver':nameservers,
      nameserver:nameservers, 'proxy-server-nameserver':nameservers},
    proxies:proxies.map(proxy => ({...proxy, 'interface-name':physical.name})),
    listeners,
    rules:['MATCH,REJECT'],
  };
  let child;
  let exit;
  async function close() {
    if (child) {
      active.delete(child);
      untrackPhysicalNetwork(child.pid);
      if (child.exitCode === null) child.kill();
      await exit;
    }
    if (path.dirname(dir) === path.resolve(os.tmpdir()) && path.basename(dir).startsWith('clash-node-lab-')) {
      await rm(dir, {recursive:true, force:true, maxRetries:4, retryDelay:100});
    }
  }
  try {
    await writeFile(configFile, JSON.stringify(config), {flag:'wx'});
    signal.throwIfAborted();
    child = spawn(coreExe, ['-d', dir, '-f', configFile], {windowsHide:true, stdio:'ignore'});
    exit = new Promise(resolve => child.once('close', resolve));
    child.on('error', () => {});
    active.add(child);
    trackPhysicalNetwork(child.pid, physical.addresses);
    for (let attempt = 0; attempt < 75; attempt++) {
      signal.throwIfAborted();
      if (child.exitCode !== null || !child.pid) break;
      const ready = await new Promise(resolve => {
        const connection = net.connect({host:'127.0.0.1', port:firstPort});
        connection.once('connect', () => { connection.destroy(); resolve(true); });
        connection.once('error', () => resolve(false));
        connection.setTimeout(200, () => { connection.destroy(); resolve(false); });
      });
      if (ready) {
        await unlink(configFile);
        return {port:firstPort, ports, pid:child.pid, close};
      }
      await pause(30, undefined, {signal});
    }
    throw Error('独立 Mihomo 实例未能启动。');
  } catch (error) {
    await close();
    throw error;
  }
}

function tunnel(host, port, signal) {
  return new Promise((resolve, reject) => {
    const request = http.request({hostname:'127.0.0.1', port, method:'CONNECT', path:host+':443',
      headers:{Host:host+':443'}, agent:false, signal});
    request.on('connect', (response, socket, head) => {
      if (response.statusCode !== 200) {
        socket.destroy();
        reject(Error('proxy_connect'));
        return;
      }
      if (head.length) socket.unshift(head);
      resolve(socket);
    });
    request.on('error', reject);
    request.once('close', () => reject(Error('connection_closed')));
    request.end();
  });
}

export async function requestVia(port, target, options) {
  const {signal:parent, cap, budget, timeout = 6500, websocket = false, evidence, collect = true, body} = options;
  const deadline = AbortSignal.timeout(timeout);
  const signal = AbortSignal.any([parent, deadline]);
  const url = new URL(target);
  const start = performance.now();
  let socket, agent;
  let abortListener;
  const interrupted = new Promise((_, reject) => {
    abortListener = addAbortListener(signal, () => reject(signal.reason));
  });
  async function performRequest() {
    socket = await tunnel(url.hostname, port, signal);
    if (signal.aborted) {
      socket.destroy();
      signal.throwIfAborted();
    }
    agent = new https.Agent({keepAlive:true, maxSockets:1});
    agent.createConnection = () => tls.connect({socket, servername:url.hostname, ALPNProtocols:['http/1.1']});
    const key = websocket ? randomBytes(16).toString('base64') : '';
    const headers = {'User-Agent':'ClashNodeLab/1.0', 'Accept-Encoding':'identity', Accept:'*/*'};
    if (websocket) Object.assign(headers, {Upgrade:'websocket', Connection:'Upgrade', 'Sec-WebSocket-Key':key, 'Sec-WebSocket-Version':'13'});
    if (body) Object.assign(headers, {'Content-Type':'application/json', 'Content-Length':Buffer.byteLength(body)});
    return await new Promise((resolve,reject) => {
      const request = https.request(url, {agent, signal, headers, method:body ? 'POST' : 'GET'}, response => {
        const p50 = performance.now()-start;
        const check = evidence?.().catch(() => false);
        const chunks = [];
        let bytes=0, firstByte=0, finished=false;
        function finish() {
          if (finished) return;
          finished = true;
          resolve(Promise.resolve(check).then(physical => ({
            code:response.statusCode, headers:response.headers, ms:Math.round(p50), bytes, physical,
            body:collect ? Buffer.concat(chunks).toString('utf8') : '',
            transferMs:firstByte ? Math.max(1,performance.now()-firstByte) : 0,
          })));
        }
        response.on('error', reject);
        response.once('close', () => {
          if (!finished) reject(Error('response_closed'));
        });
        response.on('data', chunk => {
          const used=Math.min(chunk.length,cap-bytes,budget.remaining);
          if (used>0) {
            if (!firstByte) firstByte = performance.now();
            budget.remaining -= used;
            bytes += used;
            if (collect) chunks.push(chunk.subarray(0,used));
          }
          if (cap === bytes || !budget.remaining) {
            finish();
            response.destroy();
          }
        });
        response.on('end', finish);
      });
      request.on('upgrade', (response, upgraded) => {
        const expected = createHash('sha1').update(key + websocketGuid).digest('base64');
        const opened = websocket && response.headers['sec-websocket-accept'] === expected;
        upgraded.destroy();
        resolve({code:response.statusCode, opened, ms:Math.round(performance.now()-start)});
      });
      request.on('error', reject);
      request.end(body);
    });
  }
  try {
    return await Promise.race([performRequest(), interrupted]);
  } catch (error) {
    return {status: parent.aborted ? 'cancelled' : deadline.aborted ? 'timeout' :
      error.message === 'proxy_connect' ? 'proxy_connect' : (/CERT|TLS|SSL/.test(error.code || '') ? 'tls' : 'connection')};
  } finally {
    abortListener[Symbol.dispose]();
    agent?.destroy();
    socket?.destroy();
  }
}

function median(values) {
  if (!values.length) return null;
  const numbers = values.toSorted((a,b) => a-b);
  const middle = Math.floor(numbers.length/2);
  return numbers.length % 2 ? numbers[middle] : Math.round((numbers[middle-1]+numbers[middle])/2);
}

function summarize(samples) {
  const passing = samples.filter(sample=>sample.ok);
  const p50 = median(passing.map(sample=>sample.ms));
  return {ok:passing.length, total:samples.length, p50,
    jitter:median(passing.map(sample=>Math.abs(sample.ms-p50))),
    status: passing.length > 0 ? passing.at(-1).status : samples.at(-1)?.status || 'not_run'};
}

export function screeningOutcome(samples, final = false) {
  const measured=samples.filter(sample=>sample.ok && Number.isFinite(sample.ms)).map(sample=>sample.ms);
  if (!measured.length) return 'health_unavailable';
  const latency=final ? median(measured) : Math.min(...measured);
  return latency>maxLatencyMs ? 'high_latency' : null;
}

function statusFor(kind, response) {
  if (!response.code) return response.status || 'connection';
  if (response.opened) return 'websocket';
  if (response.headers?.['cf-mitigated'] === 'challenge' ||
      /\/sorry\//.test(response.headers?.location || '') ||
      /<title>\s*Just a moment/i.test(response.body || '')) return 'challenge';
  if (kind === 'health' && response.code === 204) return 'pass';
  if (['codex','antigravity'].includes(kind) && [401,405].includes(response.code)) return 'auth_required';
  if (kind !== 'health' && response.code === 200) return 'pass';
  return `http_${response.code}`;
}

export async function probeNode(node, context) {
  const {source, physical, mode, signal, budget, baselineEvidence, screenOnly, seed, background} = context;
  const row = seed ? {...seed} : {id:node.id, name:node.name, region:node.region, health:summarize([]), sites:{},
    download:{ok:0,total:0,mbps:null}, exit:{verified:false,region:null,reason:'未验证'}, samples:{}};
  const chain = resolveProxyChain(source, node.name);
  if (!chain) {
    row.error='生效配置缺少节点定义或可独立复现的中继。';
    row.skip='exit_unverified';
    return row;
  }
  let core;
  const repeat = mode==='deep' ? 3 : (mode==='all' || mode==='region') ? 2 : 1;
  const health = seed ? [...seed.samples.health] : [];
  const siteSamples = Object.fromEntries(Object.keys(siteUrls).map(key=>[key,[]]));
  row.samples = {health, ...siteSamples};
  try {
    core = await startCore(chain,source,physical,signal);
    const fast=mode!=='deep';
    if (!seed) {
      const proxyNetwork = ['tuic','hysteria','hysteria2','wireguard'].includes(chain.at(-1).type) ? 'udp' : 'tcp';
      const evidence = () => physicalSocket(core.pid, proxyNetwork);
      let trace = await requestVia(core.port,traceUrl,{signal,cap:4096,budget,evidence,timeout:6500});
      if (!trace.code && ['connection','timeout','proxy_connect'].includes(trace.status) && !signal.aborted && budget.remaining) {
        trace = await requestVia(core.port,traceUrl,{signal,cap:4096,budget,evidence,timeout:6500});
      }
      const country = /^loc=([A-Z]{2})\r?$/m.exec(trace.body || '')?.[1];
      const exitIP = /^ip=(\S+)\r?$/m.exec(trace.body || '')?.[1];
      if (trace.code !== 200 || !country || !net.isIP(exitIP || '')) {
        row.exit.reason = trace.code ? `出口查询返回 HTTP ${trace.code} 或缺少地区` : `出口查询失败 (${trace.status})`;
        if (baselineEvidence?.id !== node.id || screenOnly) {
          row.skip='exit_unverified';
          return row;
        }
      } else {
        row.exit.region = country;
        if (country === 'HK') {
          row.exit.reason = '实测出口为香港，已排除';
          row.skip='excluded';
          return row;
        }
        if (!trace.physical) {
          row.exit.reason = '未观测到测试内核使用物理网卡的出站套接字';
          row.skip='exit_unverified';
          return row;
        }
        row.exit.verified = true;
        row.exit.reason = '固定节点、物理网卡与出口地区已核对';
      }
    }
    async function healthSample() {
        const response=await requestVia(core.port,healthUrl,{signal,cap:1024,budget,timeout:fast ? 2400 : 3500});
        const status=statusFor('health',response);
        if (status!=='cancelled') health.push({ok:status==='pass',ms:response.ms ?? null,status});
    }
    if (!health.length && !signal.aborted && budget.remaining) await healthSample();
    const screeningAttempts=!row.exit.verified || background ? 3 : 2;
    while (health.length<screeningAttempts && screeningOutcome(health) && !signal.aborted && budget.remaining) await healthSample();
    row.health=summarize(health);
    if (!row.exit.verified && health.length>=3 && health.every(sample=>['timeout','proxy_connect','connection','tls'].includes(sample.status))) {
      row.baselineFailure=baselineEvidence.exit.region;
    }
    row.skip=screeningOutcome(health) || (!row.exit.verified ? 'exit_unverified' : null);
    if (row.skip || screenOnly || signal.aborted) return row;

    const healthTarget=mode==='deep' ? 9 : (mode==='all' || mode==='region') ? 3 : health.length;
    while (health.length<healthTarget && !signal.aborted && budget.remaining) await healthSample();
    row.health=summarize(health);
    row.skip=mode!=='quick' ? screeningOutcome(health, true) : null;
    if (row.skip || signal.aborted) return row;
    for (let round=0; round<repeat && !signal.aborted && budget.remaining; round++) {
      async function measureSite([key,url]) {
        if (signal.aborted || !budget.remaining || siteSamples[key].some(sample=>sample.status==='http_429')) return;
        const response=await requestVia(core.port,url,{signal,cap:16384,budget,timeout:fast ? 3200 : 5500,
          websocket:key==='codex',body:key==='antigravity' ? '{}' : undefined});
        const status=statusFor(key,response);
        if (status!=='cancelled') siteSamples[key].push({ok:['pass','auth_required','websocket'].includes(status),
          ms:response.ms ?? null,status});
      }
      const sites=Object.entries(siteUrls);
      await Promise.all(sites.map(measureSite));
    }
    row.sites = Object.fromEntries(Object.entries(siteSamples).map(([key,samples])=>[key,summarize(samples)]));
    return row;
  } catch (error) {
    if (!signal.aborted) {
      row.error=error.message;
      row.skip='probe_error';
    }
    return row;
  } finally {
    await core?.close();
  }
}

async function measureDownloadVia(port, row, {signal, budget, mode}) {
  const fast = mode !== 'deep';
  const chunkBytes = (fast ? 1 : 2) * mib;
  const samples = [];
  for (let attempt = 0; attempt < (fast ? 1 : 2) && !signal.aborted && budget.remaining >= chunkBytes; attempt++) {
    const response = await requestVia(port, `${downloadUrl}?bytes=${chunkBytes}`,
      {signal, cap:chunkBytes, budget, timeout:fast ? 5000 : 10000, collect:false});
    if (response.status === 'cancelled') break;
    const ok = response.code === 200 && response.bytes === chunkBytes && response.transferMs > 0;
    samples.push({ok, mbps:ok ? Math.round(response.bytes * 8 / response.transferMs / 100) / 10 : null,
      bytes:response.bytes || 0, status:ok ? 'pass' : (response.status || `http_${response.code}`)});
    const rates = samples.filter(sample => sample.ok).map(sample => sample.mbps);
    row.download = {ok:rates.length, total:samples.length, mbps:rates.length === 2 ? Math.round((rates[0] + rates[1]) * 5) / 10 : rates[0] ?? null};
    row.samples.download = samples;
  }
}

export async function probeDownload(node, row, context) {
  const {source, physical, signal} = context;
  const chain = resolveProxyChain(source, node.name);
  if (!chain || !row.exit.verified || signal.aborted) return;
  let core;
  try {
    core = await startCore(chain, source, physical, signal);
    await measureDownloadVia(core.port, row, context);
  } catch (error) {
    if (!signal.aborted) row.error = error.message;
  } finally {
    await core?.close();
  }
}

export async function probeDownloads(items, context, onProgress) {
  const {source, physical, signal, budget, mode} = context;
  const minBytes = (mode === 'deep' ? 2 : 1) * mib;
  const runnable = [];
  const allProxies = new Map();
  for (const item of items) {
    if (!item?.node || !item?.row?.exit?.verified) continue;
    const chain = resolveProxyChain(source, item.node.name);
    if (!chain) continue;
    for (const proxy of chain) if (!allProxies.has(proxy.name)) allProxies.set(proxy.name, proxy);
    runnable.push(item);
  }
  if (!runnable.length || signal.aborted || budget.remaining < minBytes) return;
  let core;
  try {
    core = await startCore([...allProxies.values()], source, physical, signal, runnable.map(item => item.node.name));
    for (const {node, row} of runnable) {
      if (signal.aborted || budget.remaining < minBytes) break;
      const port = core.ports.get(node.name);
      if (!port) continue;
      try {
        await measureDownloadVia(port, row, context);
      } catch (error) {
        if (!signal.aborted) row.error = error.message;
      }
      onProgress?.(row);
    }
  } catch (error) {
    // Fallback to per-node download if a single proxy definition breaks the combined core
    for (const {node, row} of runnable) {
      if (signal.aborted || budget.remaining < minBytes) break;
      await probeDownload(node, row, context);
      onProgress?.(row);
    }
  } finally {
    await core?.close();
  }
}
