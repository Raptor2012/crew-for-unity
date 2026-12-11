#!/usr/bin/env node
// Connects one AI agent to the Crew package in a running Unity Editor.
//
// Unity keeps a copy at <project>/Library/Crew/crew.mjs, which finds its own project.
//
//   node crew.mjs [--project <unity project>]                 MCP server on stdio
//   node crew.mjs [--project <unity project>] <tool> k=v ...   one call from a shell
//                                                              (k=@file reads the value from a file)
import fs from 'node:fs';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import readline from 'node:readline';
import { fileURLToPath } from 'node:url';

const VERSION = '0.2.0';
const argv = process.argv.slice(2);
let project = process.env.CREW_PROJECT;
const flag = argv.indexOf('--project');
if (flag >= 0) project = argv.splice(flag, 2)[1];
if (!project) {
  const own = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
  for (let d = fs.existsSync(path.join(own, 'ProjectSettings')) ? own : process.cwd(); ; d = path.dirname(d)) {
    if (fs.existsSync(path.join(d, 'ProjectSettings', 'ProjectVersion.txt'))) { project = d; break; }
    if (d === path.dirname(d)) break;
  }
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const alive = (pid) => { try { process.kill(pid, 0); return true; } catch (e) { return e.code === 'EPERM'; } };

function once(info, tool, args) {
  return new Promise((resolve, reject) => {
    const s = net.connect(info.port, '127.0.0.1');
    let sent = false, out = '';
    s.setEncoding('utf8');
    s.on('connect', () => { sent = true; s.write(JSON.stringify({ token: info.token, tool, args }) + '\n'); });
    s.on('data', (d) => { out += d; });
    s.on('error', (e) => reject(Object.assign(e, { sent })));
    s.on('close', () => {
      try { resolve(JSON.parse(out)); } catch { reject(Object.assign(new Error('connection lost'), { sent })); }
    });
  });
}

// Unity drops the socket on every domain reload and comes back on a new port.
async function call(tool, args = {}) {
  if (!project) throw new Error('No Unity project here. Run this from one, or pass --project <folder>.');
  const file = path.join(project, 'Library', 'Crew', 'bridge.json');
  for (const end = Date.now() + 180000; ;) {
    let info;
    try { info = JSON.parse(fs.readFileSync(file, 'utf8')); } catch { throw new Error(`Unity isn't open on ${project}, or the Crew package isn't in it.`); }
    if (!alive(info.pid)) throw new Error(`Unity isn't open on ${project}.`);
    try {
      const reply = await once(info, tool, args);
      if (!reply.retry) return reply;
    } catch (e) {
      const safe = ['join', 'run', 'edit_file', 'play', 'stop', 'compile'].indexOf(tool) < 0;
      if (e.sent && !safe) return { error: 'The Editor reloaded during this call, so it may or may not have happened. Check before repeating it.' };
    }
    if (Date.now() > end) throw new Error('Unity stopped answering.');
    await sleep(300);
  }
}

async function invoke(tool, args) {
  const reply = await call(tool, args);
  if (tool !== 'compile' || reply.error) return reply;
  for (const end = Date.now() + 240000; Date.now() < end; await sleep(300)) {
    const st = await call('compile_status', { ticket: reply.ticket });
    if (!st.pending) return reply.notices ? { ...st, notices: reply.notices } : st;
  }
  return { error: 'Still compiling after 4 minutes.' };
}

const str = (description) => ({ type: 'string', description });
const agent = str('Your id, from join.');
const vec = (description) => ({ type: 'array', items: { type: 'number' }, minItems: 3, maxItems: 3, description });
const targets = { type: 'array', items: { type: 'string' }, description: 'Hierarchy paths ("Arena/Rock"), "id:<number>", or files ("Assets/...").' };
const tool = (name, description, properties, required) => ({ name, description, inputSchema: { type: 'object', properties, required } });

const tools = [
  tool('join', 'Start here. You share one live Unity Editor with other agents and the user. Returns your agent id, who else is here and what they hold. Each subagent joins under its own name.',
    { name: str('A short name people will see in the Editor, such as "Lighting".'), task: str('What you are here to do, in a few words.') }, ['name']),
  tool('status', 'Who is here, what each agent holds, and whether the Editor is compiling or in Play Mode.', {}, []),
  tool('claim', 'Reserve existing scene objects (with their children) or files before longer work. Anything you change is also held for you until 90 seconds after your last edit to it. Others can still add things under objects you only hold that way, but not under ones you claimed.', { agent, targets }, ['agent', 'targets']),
  tool('release', 'Give back what you hold. Leave out targets to give back everything.', { agent, targets }, ['agent']),
  tool('run', 'Run C# in the Editor: anything the Editor API can do. The code is a method body; use return to get a value back. Changing an object someone else holds undoes the whole run. Find objects by name or EditorUtility.InstanceIDToObject, never by Selection. Keep runs short. Do not save scenes unless asked to.',
    { agent, code: str('C# statements. UnityEngine, UnityEditor, System and Linq are imported.'), doing: str('What this does in 2 to 6 words, shown to the user, such as "moving the sofa".') }, ['agent', 'code', 'doing']),
  tool('edit_file', 'Create or edit a script or text asset. Pass content for the whole file, or old and new to replace one passage. Nothing compiles until you call compile.',
    { agent, path: str('Such as Assets/Scripts/Door.cs'), content: str('The whole file.'), old: str('Text to replace. Must occur once.'), new: str('Its replacement.') }, ['agent', 'path']),
  tool('compile', 'Import changed files and compile. Waits for other agents who are mid-edit, then compiles once for everyone and returns the errors.', { agent }, ['agent']),
  tool('look', 'See the scene from your own camera, without moving the user\'s view.', { agent, target: str('Object to frame.'), from: vec('Camera position.'), to: vec('Point to look at.') }, ['agent']),
  tool('play', 'Enter Play Mode once nobody is mid-edit. Other agents wait until you call stop.', { agent }, ['agent']),
  tool('stop', 'Leave Play Mode.', { agent }, ['agent']),
  tool('leave', 'Give back everything and disconnect. Call it when you are done.', { agent }, ['agent']),
];

if (argv[0] === 'help' || argv[0] === '--help') {
  for (const t of tools) console.log(`${t.name} ${Object.keys(t.inputSchema.properties).map((k) => (t.inputSchema.required.includes(k) ? `${k}=` : `[${k}=]`)).join(' ')}\n    ${t.description}`);
  process.exit(0);
}

if (argv.length > 0) {
  const [name, ...rest] = argv;
  const args = {};
  for (const kv of rest) {
    const i = kv.indexOf('=');
    let v = kv.slice(i + 1);
    if (v.startsWith('@')) v = fs.readFileSync(v.slice(1), 'utf8');
    else if (/^[[{]/.test(v)) {
      try { v = JSON.parse(v); } catch { console.error(`${kv.slice(0, i)} isn't valid JSON: ${v}\nWrite lists like [0,1.5,-2] and ["Arena/Rock"].`); process.exit(1); }
    }
    args[kv.slice(0, i)] = v;
  }
  try {
    const reply = await invoke(name, args);
    if (reply.png) {
      const out = path.join(os.tmpdir(), `crew-${Date.now()}.png`);
      fs.writeFileSync(out, Buffer.from(reply.png, 'base64'));
      reply.png = out;
    }
    console.log(JSON.stringify(reply, null, 2));
    process.exit(reply.error || reply.refused?.length || reply.compiled === false ? 1 : 0);
  } catch (e) { console.error(e.message); process.exit(1); }
}

const mine = new Set();
const send = (m) => process.stdout.write(JSON.stringify({ jsonrpc: '2.0', ...m }) + '\n');

async function handle(m) {
  if (m.method === 'initialize') {
    return { protocolVersion: m.params?.protocolVersion ?? '2025-06-18', capabilities: { tools: {} }, serverInfo: { name: 'crew', version: VERSION },
      instructions: 'You share one live Unity Editor with other agents and the user. Call join first and pass the id it returns to every other tool. Change the Editor only through these tools, so the others can see what you are doing and your edits don\'t collide.' };
  }
  if (m.method === 'ping') return {};
  if (m.method === 'tools/list') return { tools };
  if (m.method !== 'tools/call') throw Object.assign(new Error('Unknown method ' + m.method), { code: -32601 });
  const { name, arguments: args = {} } = m.params;
  try {
    const reply = await invoke(name, args);
    if (name === 'join' && reply.agent) mine.add(reply.agent);
    if (name === 'leave') mine.delete(args.agent);
    const { png, ...rest } = reply;
    const content = [];
    if (png) content.push({ type: 'image', data: png, mimeType: 'image/png' });
    if (!png || Object.keys(rest).length > 0) content.push({ type: 'text', text: JSON.stringify(rest, null, 1) });
    return { content, isError: Boolean(reply.error) || reply.compiled === false };
  } catch (e) { return { content: [{ type: 'text', text: e.message }], isError: true }; }
}

const rl = readline.createInterface({ input: process.stdin });
rl.on('line', async (line) => {
  let m;
  try { m = JSON.parse(line); } catch { return; }
  if (m.id === undefined) return;
  try { send({ id: m.id, result: await handle(m) }); }
  catch (e) { send({ id: m.id, error: { code: e.code ?? -32603, message: e.message } }); }
});
// Long gaps between calls are normal, so stay on the list while the process lives.
setInterval(() => { for (const id of mine) call('ping', { agent: id }).catch(() => {}); }, 60000).unref();
rl.on('close', async () => {
  await Promise.race([Promise.allSettled([...mine].map((id) => call('leave', { agent: id }))), sleep(2000)]);
  process.exit(0);
});
