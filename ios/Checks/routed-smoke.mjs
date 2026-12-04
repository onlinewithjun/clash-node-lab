import http from 'node:http';
import net from 'node:net';
import {spawn} from 'node:child_process';
import {randomUUID} from 'node:crypto';
import {once} from 'node:events';

const connections = new Map();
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
  if (!['www.cloudflare.com','speed.cloudflare.com'].includes(host)) {
    client.end('HTTP/1.1 403 Forbidden\r\n\r\n'); return;
  }
  const tunnel = net.connect(443, host);
  const id = randomUUID();
  const cleanup = () => { connections.delete(id); client.destroy(); tunnel.destroy(); };
  client.on('error', cleanup); tunnel.on('error', cleanup);
  client.on('close', cleanup); tunnel.on('close', cleanup);
  tunnel.once('connect', () => {
    connections.set(id,{id,chains:['Fixture','CNL · 独立测速'],
      metadata:{inboundName:'cnl-iphone-probe',inboundPort:'17890',sourceIP:'127.0.0.1',host}});
    client.write('HTTP/1.1 200 Connection established\r\n\r\n');
    if (head.length) tunnel.write(head);
    client.pipe(tunnel);
    tunnel.pipe(client);
  });
});
controller.listen(0,'127.0.0.1');
proxy.listen(17890,'127.0.0.1');
await Promise.all([once(controller,'listening'),once(proxy,'listening')]);
const processTest = spawn(process.argv[2],[String(controller.address().port)],{stdio:'inherit'});
const [code] = await once(processTest,'exit');
controller.close(); proxy.close();
process.exitCode = code || 0;

