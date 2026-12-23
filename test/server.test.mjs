// The agents' server against a stand-in for Unity, so it can be checked on any system. Needs no Unity.
import { spawn } from 'node:child_process';
import assert from 'node:assert';
import fs from 'node:fs';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const server = path.join(path.dirname(fileURLToPath(import.meta.url)), '..', 'package', 'Server~', 'crew.mjs');
const project = fs.mkdtempSync(path.join(os.tmpdir(), 'crew project '));
fs.mkdirSync(path.join(project, 'ProjectSettings'));
fs.mkdirSync(path.join(project, 'Assets'));
fs.writeFileSync(path.join(project, 'ProjectSettings/ProjectVersion.txt'), 'm_EditorVersion: 6000.0.59f2\n');

// Unity answers one line of JSON per connection.
const heard = [];
const answers = { join: { agent: 'a1' }, leave: {}, playing: { playing: false }, context: {}, status: { agents: [] }, run: { result: 3 }, look: { png: 'AAAA' } };
const unity = net.createServer((s) => {
  let text = '';
  s.setEncoding('utf8');
  s.on('error', () => { });
  s.on('data', (d) => {
    text += d;
    if (!text.endsWith('\n')) return;
    const call = JSON.parse(text);
    heard.push(call);
    s.end(JSON.stringify(call.token === 'secret' ? answers[call.tool] ?? { error: 'unknown' } : { error: 'bad token' }));
  });
});
await new Promise((r) => unity.listen(0, '127.0.0.1', r));
const connect = () => {
  fs.mkdirSync(path.join(project, 'Library/Crew'), { recursive: true });
  fs.writeFileSync(path.join(project, 'Library/Crew/bridge.json'), JSON.stringify({ port: unity.address().port, pid: process.pid, token: 'secret' }));
};
const crew = (args, cwd, env = {}, input) => new Promise((done) => {
  const p = spawn(process.execPath, [server, ...args], { cwd, env: { ...process.env, ...env } });
  let out = '';
  p.stdout.on('data', (d) => { out += d; });
  p.stderr.on('data', (d) => { out += d; });
  p.on('close', (code) => done({ code, out }));
  if (input) { p.stdin.write(input); setTimeout(() => p.stdin.end(), 1500); } else p.stdin.end();
});

const closed = await crew(['status'], project);
assert(closed.code === 1 && /isn't open/.test(closed.out), 'says when Unity is closed: ' + closed.out);
connect();
const inside = path.join(project, 'Assets');
const ways = await Promise.all([
  crew(['status'], inside),                                    // from a folder inside the project
  crew(['--project', project, 'status'], os.tmpdir()),         // told where it is
  crew(['status'], os.tmpdir(), { CREW_PROJECT: project }),    // as the MCP bundle does
]);
for (const w of ways) assert(w.code === 0 && JSON.parse(w.out).agents, w.out);

const line = (id, method, params) => JSON.stringify({ jsonrpc: '2.0', id, method, params }) + '\n';
const mcp = await crew([], project, {}, line(1, 'initialize', {}) + line(2, 'tools/call', { name: 'build', arguments: { name: 'Builder', role: 'builder', steps: [{ doing: 'count', run: 'return 3;' }] } }));
const reply = mcp.out.trim().split('\n').map((l) => JSON.parse(l)).find((m) => m.id === 2).result;
assert(!reply.isError && reply.content[0].type === 'image' && /"count: 3"/.test(reply.content[1].text), mcp.out);
assert(heard.some((c) => c.tool === 'join' && c.args.name === 'Builder') && heard.some((c) => c.tool === 'run' && c.args.agent === 'a1'), 'build joins, then runs as that agent');
unity.close();
fs.rmSync(project, { recursive: true });
console.log(`The server works on ${process.platform}.`);
