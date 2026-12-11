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

const VERSION = '0.3.1';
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

function once(info, tool, args, file) {
  return new Promise((resolve, reject) => {
    const s = net.connect(info.port, '127.0.0.1');
    let sent = false, out = '';
    s.setEncoding('utf8');
    s.on('connect', () => { sent = true; s.write(JSON.stringify({ token: info.token, tool, args }) + '\n'); });
    s.on('data', (d) => { out += d; });
    // Once Unity has moved to another port, no answer is coming on this one.
    let gone = 0;
    const watch = setInterval(() => { try { gone = JSON.parse(fs.readFileSync(file, 'utf8')).port === info.port ? 0 : gone + 1; } catch { } if (gone > 2) s.destroy(); }, 1000);
    s.on('close', () => clearInterval(watch));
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
      const reply = await once(info, tool, args, file);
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
  if (tool !== 'compile' || reply.error || reply.ticket === undefined) return reply;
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
  tool('do', 'The quickest way to change the game, for a small tweak or a whole scene: say what you want in plain words, and Crew reads the scene, splits the work between several writers and does it, usually in 10 to 40 seconds. Use it first for any request, with no need to join. Pass the user\'s own words, plus anything you know that they left out. Ask for separate things in separate calls at the same time. Then use the other tools for finer changes.',
    { request: str('What to do, in plain words.') }, ['request']),
  tool('join', 'Start here. You share one live Unity Editor with other agents and the user. Returns your agent id, who else is here and what they hold. Each subagent joins under its own name.',
    { name: str('A short name people will see in the Editor, such as "Lighting".'), task: str('What you are here to do, in a few words.') }, ['name']),
  tool('status', 'Who is here, what each agent holds, and whether the Editor is compiling or in Play Mode.', {}, []),
  tool('claim', 'Reserve existing scene objects (with their children) or files before longer work. Anything you change is also held for you until 90 seconds after your last edit to it. Others can still add things under objects you only hold that way, but not under ones you claimed.', { agent, targets }, ['agent', 'targets']),
  tool('release', 'Give back what you hold. Leave out targets to give back everything.', { agent, targets }, ['agent']),
  tool('run', 'Run C# in the Editor: anything the Editor API can do. The code is a method body; use return to get a value back. Changing an object someone else holds undoes the whole run. Find objects by name or EditorUtility.InstanceIDToObject, never by Selection. Keep runs short. Do not save scenes unless asked to. It works while the game is running too: what you change stays when the game stops, and what the game does by itself does not.',
    { agent, code: str('C# statements. UnityEngine, UnityEditor, System and Linq are imported.'), doing: str('What this does in 2 to 6 words, shown to the user, such as "moving the sofa".') }, ['agent', 'code', 'doing']),
  tool('edit_file', 'Create or edit a script or text asset. Pass content for the whole file, or old and new to replace one passage. Nothing compiles until you call compile. While the game is running, a new script is live at once and run can add it; a change to one the game already had waits until it stops.',
    { agent, path: str('Such as Assets/Scripts/Door.cs'), content: str('The whole file.'), old: str('Text to replace. Must occur once.'), new: str('Its replacement.') }, ['agent', 'path']),
  tool('compile', 'Import changed files and compile. Waits for other agents who are mid-edit, then compiles once for everyone and returns the errors.', { agent }, ['agent']),
  tool('look', 'See the scene from your own camera, without moving the user\'s view.', { agent, target: str('Object to frame.'), from: vec('Camera position.'), to: vec('Point to look at.') }, ['agent']),
  tool('play', 'Start the game (Play Mode). Everyone can keep working while it runs, so there is no need to stop it to make changes.', { agent }, ['agent']),
  tool('stop', 'Stop the game. Only when the user wants that, or a script the game already had needs to compile.', { agent }, ['agent']),
  tool('leave', 'Give back everything and disconnect. Call it when you are done.', { agent }, ['agent']),
];

if (argv[0] === 'help' || argv[0] === '--help') {
  for (const t of tools) console.log(`${t.name} ${Object.keys(t.inputSchema.properties).map((k) => (t.inputSchema.required.includes(k) ? `${k}=` : `[${k}=]`)).join(' ')}\n    ${t.description}`);
  process.exit(0);
}

// The box in Unity's Crew window, which watches this file to see how it's going.
if (argv[0] === 'ask') {
  const request = fs.readFileSync(0, 'utf8').trim();
  const file = path.join(project, 'Library', 'Crew', 'asks', path.basename(argv[1]) + '.json');
  const job = { id: argv[1], request, status: 'starting', said: null, pid: process.pid, ended: 0, failed: false };
  const save = (change) => { Object.assign(job, change); try { fs.writeFileSync(file + '.new', JSON.stringify(job)); fs.renameSync(file + '.new', file); } catch { } };
  try {
    const { fast } = await import('./fast.mjs');
    const done = await fast({ project, call: invoke, request, tell: (l) => save({ status: l.replace(/^[\d.]+s /, '').split('\n')[0].slice(0, 160) }) });
    save({ said: `${done.said} ${done.seconds} s.`, failed: done.problems.length > 0, ended: Date.now() / 1000 });
  } catch (e) { save({ said: e.message, failed: true, ended: Date.now() / 1000 }); }
  process.exit(job.failed ? 1 : 0);
}

if (argv[0] === 'do') {
  try {
    const { fast } = await import('./fast.mjs');
    // Unity lets go of these when it reloads, and the work should carry on.
    for (const out of [process.stdout, process.stderr]) out.on('error', () => {});
    const request = argv[1] === '-' ? fs.readFileSync(0, 'utf8') : argv.slice(1).join(' ');
    const done = await fast({ project, call: invoke, request, tell: (l) => console.error(l) });
    console.log(JSON.stringify(done, null, 2));
    process.exit(done.problems.length ? 1 : 0);
  } catch (e) { console.error(e.message); process.exit(1); }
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
      instructions: 'You share one live Unity Editor with other agents and the user. The do tool is the quickest way to get most things done. For the others, call join first and pass the id it returns. Change the Editor only through these tools, so the others can see what you are doing and your edits don\'t collide.' };
  }
  if (m.method === 'ping') return {};
  if (m.method === 'tools/list') return { tools };
  if (m.method !== 'tools/call') throw Object.assign(new Error('Unknown method ' + m.method), { code: -32601 });
  const { name, arguments: args = {} } = m.params;
  try {
    if (name === 'do') {
      const { fast } = await import('./fast.mjs');
      const { png, ...done } = await fast({ project, call: invoke, request: String(args.request ?? ''), picture: true });
      return { content: [...(png ? [{ type: 'image', data: png, mimeType: 'image/png' }] : []), { type: 'text', text: JSON.stringify(done, null, 1) }], isError: done.problems.length > 0 };
    }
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
