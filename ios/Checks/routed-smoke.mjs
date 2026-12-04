import http from 'node:http';
import net from 'node:net';
import {spawn} from 'node:child_process';
import {randomUUID} from 'node:crypto';
import {once} from 'node:events';

const connections = new Map();
let scenario = '';
let downloadRequests = 0;
const controller = http.createServer((request, response) => {
  if (request.headers.authorization !== 'Bearer fixture-only') {
    response.writeHead(401).end(); return;
  }
  response.setHeader('Content-Type', 'application/json');
  if (request.url === '/connections') response.end(JSON.stringify({connections:[...connections.values()]}));
  else if (request.url.startsWith('/proxies/')) response.end(JSON.stringify({type:'Selector', now:'Fixture', all:['Fixture']}));
  else response.writeHead(404).end();
});
const proxy = http.createServer((_, response) => response.writeHead(405).end());
proxy.on('connect', (request, client, head) => {
  const host = request.url?.split(':')[0];
  if (!['www.cloudflare.com','speed.cloudflare.com','www.google.com'].includes(host)) {
    client.end('HTTP/1.1 403 Forbidden\r\n\r\n'); return;
  }
  if (host === 'speed.cloudflare.com') {
    downloadRequests++;
    if (scenario === 'broken-download') { client.end('HTTP/1.1 502 Bad Gateway\r\n\r\n'); return; }
  }
  const tunnel = net.connect(443, host);
  const id = randomUUID();
  const cleanup = () => { connections.delete(id); client.destroy(); tunnel.destroy(); };
  client.on('error', cleanup); tunnel.on('error', cleanup);
  client.on('close', cleanup); tunnel.on('close', cleanup);
  tunnel.once('connect', () => {
    connections.set(id,{id,chains:['Fixture','CNL · 独立测速'],
      metadata:{inboundName:'cnl-iphone-probe',inboundPort:'17890',sourceIP:'127.0.0.1',sourcePort:String(client.remotePort),host}});
    client.write('HTTP/1.1 200 Connection established\r\n\r\n');
    if (head.length) tunnel.write(head);
    client.pipe(tunnel);
    tunnel.pipe(client);
  });
});
controller.listen(0,'127.0.0.1');
proxy.listen(17890,'127.0.0.1');
await Promise.all([once(controller,'listening'),once(proxy,'listening')]);
for (scenario of ['download','broken-download','sites-only']) {
  downloadRequests = 0;
  const processTest = spawn(process.argv[2],[String(controller.address().port),scenario],{stdio:'inherit'});
  const [code, signal] = await once(processTest,'exit');
  if (code !== 0 || signal || (scenario === 'sites-only' && downloadRequests !== 0)) {
    process.exitCode = code || 1;
    break;
  }
}
controller.close(); proxy.close();

