import { execFile } from 'node:child_process';
import { existsSync } from 'node:fs';
import { readFile, readdir } from 'node:fs/promises';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import { promisify } from 'node:util';
import { fileURLToPath } from 'node:url';

export const exec = promisify(execFile);
export const root = fileURLToPath(new URL('../', import.meta.url));
export const dataDir = path.join(process.env.LOCALAPPDATA || os.homedir(), 'ClashNodeLab');
const pipeDirectory = '\\\\.\\pipe\\';
const vergeHome = path.join(process.env.APPDATA || os.homedir(), 'io.github.clash-verge-rev.clash-verge-rev');
const activeProfile = process.env.CNL_PROFILE || path.join(vergeHome, 'clash-verge.yaml');
export const coreExe = process.env.CNL_MIHOMO || [
  'D:/tools/clash_verge/Clash Verge/verge-mihomo.exe',
  path.join(process.env.ProgramFiles || 'C:/Program Files', 'Clash Verge', 'verge-mihomo.exe'),
].find(existsSync);

export async function productionPipe() {
  const [entries, source] = await Promise.all([readdir(pipeDirectory),readFile(activeProfile,'utf8')]);
  const pipeOption = /^external-controller-pipe:[ \t]*(.+)$/m.exec(source)?.[1] || '';
  const configured = /(?:['"]|\\)(verge-mihomo(?:-(?:sidecar-release|production)-[a-f0-9]{64})?)(?=['"\s]|$)/i.exec(pipeOption)?.[1];
  const fingerprint = /[a-f0-9]{64}$/i.exec(configured || '')?.[0];
  const names = fingerprint ? [`verge-mihomo-production-${fingerprint}`,`verge-mihomo-sidecar-release-${fingerprint}`]
    : configured === 'verge-mihomo' ? [configured] : [];
  const matches=names.filter(name=>entries.includes(name));
  if (matches.length===1) return pipeDirectory+matches[0];
  throw Error('找不到唯一的 Clash Verge 控制管道，请确认 Clash 正在运行。');
}

export function control(pipe, endpoint, method = 'GET', payload) {
  return new Promise((resolve, reject) => {
    const bytes = payload === undefined ? null : Buffer.from(JSON.stringify(payload));
    const request = http.request({
      socketPath: pipe, path: endpoint, method, timeout: 3500,
      headers: bytes ? {'Content-Type': 'application/json', 'Content-Length': bytes.length} : {},
    }, response => {
      const chunks = [];
      let size = 0;
      response.on('data', chunk => {
        size += chunk.length;
        if (size > 8 * 1024 * 1024) request.destroy(Error('Clash 控制响应过大。'));
        else chunks.push(chunk);
      });
      response.on('error', reject);
      response.on('end', () => {
        if (response.statusCode < 200 || response.statusCode >= 300) {
          reject(Error(`Clash 控制接口返回 HTTP ${response.statusCode}。`));
          return;
        }
        try {
          resolve(size ? JSON.parse(Buffer.concat(chunks).toString('utf8')) : null);
        } catch {
          reject(Error('Clash 控制响应格式无效。'));
        }
      });
    });
    request.on('error', reject);
    request.on('timeout', () => request.destroy(Error('Clash 控制接口超时。')));
    request.end(bytes);
  });
}

export async function liveSnapshot() {
  const pipe = await productionPipe();
  const [config, inventory] = await Promise.all([control(pipe, '/configs'), control(pipe, '/proxies')]);
  return {pipe, config, proxies:inventory.proxies};
}

export async function physicalInterface() {
  const command = [
    '[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)',
    '$physical = @(Get-NetAdapter -Physical | Where-Object Status -eq Up | Select-Object -ExpandProperty ifIndex)',
    '$routes = Get-NetRoute -AddressFamily IPv4 -DestinationPrefix 0.0.0.0/0 | Where-Object { $_.InterfaceIndex -in $physical }',
    '$choice = $routes | Sort-Object { $_.RouteMetric + (Get-NetIPInterface -InterfaceIndex $_.InterfaceIndex -AddressFamily IPv4).InterfaceMetric } | Select-Object -First 1',
    'if ($choice) { Get-NetAdapter -InterfaceIndex $choice.InterfaceIndex | Select-Object -ExpandProperty Name }',
  ].join('; ');
  const {stdout} = await exec('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command', command],
    {windowsHide:true, timeout:9000});
  const name = stdout.trim();
  const addresses = [...new Set((os.networkInterfaces()[name] || [])
    .filter(address => !address.internal)
    .map(address => address.address.split('%')[0].toLowerCase()))];
  if (!name || !addresses.length) throw Error('未识别到有默认网关的物理网卡。');
  return {name, addresses};
}

export async function profile() {
  try {
    const {stdout} = await exec(process.env.CNL_PYTHON || 'py.exe', [
      ...(process.env.CNL_PYTHON ? [] : ['-3']), path.join(root, 'lib', 'read_profile.py'),
      activeProfile,
    ], {windowsHide:true, timeout:7000, maxBuffer:8*1024*1024});
    return JSON.parse(stdout);
  } catch {
    throw Error('无法读取生效的 Clash 配置。请确认订阅已加载，并从 Start.ps1 启动。');
  }
}

function socketAddress(value) {
  return value.replace(/:\d+$/, '').replace(/^\[|\]$/g, '').split('%')[0].toLowerCase();
}

const netstatCache = new Map();

function readNetstat(network, minTimestamp = 0) {
  const key = network === 'udp' ? 'udp' : 'tcp';
  const cached = netstatCache.get(key);
  if (cached && cached.at >= minTimestamp && Date.now() - cached.at < 200) {
    return {promise: cached.promise, fromCache: true};
  }
  const at = Date.now();
  const args = key === 'udp' ? ['-ano'] : ['-ano', '-p', 'TCP'];
  const promise = exec('netstat.exe', args, {windowsHide:true, timeout:5000})
    .then(({stdout}) => stdout.split(/\r?\n/))
    .catch(error => {
      if (netstatCache.get(key)?.promise === promise) netstatCache.delete(key);
      throw error;
    });
  netstatCache.set(key, {at, promise});
  return {promise, fromCache: false};
}

function matchesPhysicalSocket(lines, pid, network, addresses) {
  return lines.some(line => {
    const columns = line.trim().split(/\s+/);
    if (columns[0]?.toLowerCase() !== network || Number(columns.at(-1)) !== pid) return false;
    const addr = socketAddress(columns[1] || '');
    if (addresses.includes(addr)) return true;
    // Windows UDP sockets bound via IP_UNICAST_IF (Mihomo interface-name) often report 0.0.0.0 / :: in netstat.
    return network === 'udp' && (addr === '0.0.0.0' || addr === '::');
  });
}

export async function physicalSocket(pid, network) {
  const tracked = networkAddresses.get(pid);
  if (!tracked?.addresses?.length) return false;
  const first = readNetstat(network, tracked.trackedAt);
  const lines = await first.promise;
  if (matchesPhysicalSocket(lines, pid, network, tracked.addresses)) return true;
  if (!first.fromCache) return false;
  const fresh = await readNetstat(network, Date.now()).promise;
  return matchesPhysicalSocket(fresh, pid, network, tracked.addresses);
}

const networkAddresses = new Map();
export function trackPhysicalNetwork(pid, addresses) {
  networkAddresses.set(pid, {addresses, trackedAt: Date.now()});
}
export function untrackPhysicalNetwork(pid) {
  networkAddresses.delete(pid);
}
