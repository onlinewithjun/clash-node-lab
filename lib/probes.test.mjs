import assert from 'node:assert/strict';
import { once } from 'node:events';
import net from 'node:net';
import test from 'node:test';
import { requestVia, resolveProxyChain, screeningOutcome } from './probes.mjs';

test('resolveProxyChain handles direct, chained, cyclic and broken relay proxies', () => {
  const source = {
    proxies: [
      { name: 'direct-jp', type: 'ss' },
      { name: 'relay-us', type: 'trojan', 'dialer-proxy': 'direct-jp' },
      { name: 'broken', type: 'trojan', 'dialer-proxy': 'missing' },
      { name: 'cycle-a', type: 'ss', 'dialer-proxy': 'cycle-b' },
      { name: 'cycle-b', type: 'ss', 'dialer-proxy': 'cycle-a' },
    ],
  };
  assert.deepEqual(resolveProxyChain(source, 'direct-jp').map(p => p.name), ['direct-jp']);
  assert.deepEqual(resolveProxyChain(source, 'relay-us').map(p => p.name), ['relay-us', 'direct-jp']);
  assert.equal(resolveProxyChain(source, 'broken'), null);
  assert.equal(resolveProxyChain(source, 'cycle-a'), null);
  assert.equal(resolveProxyChain(source, 'nonexistent'), null);
});

test('screens out repeated high latency and uses the deep-test median', () => {
  const ok = ms => ({ok:true,ms});
  assert.equal(screeningOutcome([ok(2004),ok(2002)]),'high_latency');
  assert.equal(screeningOutcome([{ok:false,ms:null},{ok:false,ms:null}]),'health_unavailable');
  assert.equal(screeningOutcome([ok(2200),ok(915)]),null);
  assert.equal(screeningOutcome([ok(915),ok(2002),ok(2004)],true),'high_latency');
});

async function stalledTunnel(handler) {
  const sockets = new Set();
  const server = net.createServer(socket => {
    sockets.add(socket);
    socket.on('error', () => {});
    socket.once('close', () => sockets.delete(socket));
    socket.once('data', () => {
      socket.write('HTTP/1.1 200 Connection Established\r\n\r\n');
      handler?.();
    });
  });
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  return {
    port:server.address().port,
    async close() {
      for (const socket of sockets) socket.destroy();
      await new Promise(resolve => server.close(resolve));
    },
  };
}

test('a silent tunnel respects the probe timeout', {timeout:2000}, async () => {
  const tunnel=await stalledTunnel();
  try {
    const response=await requestVia(tunnel.port,'https://example.com/',{
      signal:new AbortController().signal, cap:100, budget:{remaining:100}, timeout:100,
    });
    assert.equal(response.status,'timeout');
  } finally {
    await tunnel.close();
  }
});

test('stopping a silent tunnel settles before the probe timeout', {timeout:2000}, async () => {
  const stop=new AbortController();
  const tunnel=await stalledTunnel(() => stop.abort());
  try {
    const response=await requestVia(tunnel.port,'https://example.com/',{
      signal:stop.signal, cap:100, budget:{remaining:100}, timeout:5000,
    });
    assert.equal(response.status,'cancelled');
  } finally {
    await tunnel.close();
  }
});
