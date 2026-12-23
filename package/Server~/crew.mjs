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

const VERSION = '0.5.0';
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
      const safe = ['join', 'run', 'layout', 'edit_file', 'play', 'stop', 'compile'].indexOf(tool) < 0;
      if (e.sent && !safe) return { error: 'The Editor reloaded during this call, so it may or may not have happened. Check before repeating it.' };
    }
    if (Date.now() > end) throw new Error('Unity stopped answering.');
    await sleep(300);
  }
}

// Subagents share their app's connection. Unity lets them build on each other's work.
const team = `app-${process.pid}`;

// Self-contained edits can start in a single model turn. The normal join
// still provides scene context when a caller needs to discover the project.
async function dispatch(tool, args, session) {
  if (!['run', 'build', 'layout'].includes(tool) || args.agent) return invoke(tool, args);
  if (typeof args.name !== 'string' || !args.name.trim()) return { error: 'Pass an agent id or a display name to join automatically.' };
  if (tool !== 'build') {
    const reply = await invoke(tool, { ...args, team, once: !session });
    if (reply.agent) session?.add(reply.agent);
    return reply;
  }
  const joined = await call('join', { team, name: args.name, role: args.role, task: args.doing ?? args.root ?? 'Building' });
  if (!joined.agent) return joined;
  const agent = joined.agent;
  session?.add(agent);
  try {
    const reply = await invoke(tool, { ...args, agent });
    return session ? { agent, ...reply } : reply;
  } catch (e) {
    if (session) return { agent, error: e.message };
    throw e;
  } finally {
    if (!session) await call('leave', { agent });
  }
}

async function invoke(tool, args) {
  if (tool === 'layout') args = { doing: 'Place ' + args.root, ...args };
  if (tool === 'build') return build(args);
  const reply = await call(tool, tool === 'join' ? { team, ...args } : args);
  if (tool === 'join' && reply.agent) Object.assign(reply, await scene());
  if (tool !== 'compile' || reply.error || reply.ticket === undefined) return reply;
  for (const end = Date.now() + 240000; Date.now() < end; await sleep(300)) {
    const st = await call('compile_status', { ticket: reply.ticket });
    if (!st.pending) return reply.notices ? { ...st, notices: reply.notices } : st;
  }
  return { error: 'Still compiling after 4 minutes.' };
}

// Everything an agent would otherwise spend its first few turns finding out.
async function scene() {
  const s = await call('context');
  if (s.error) return {};
  let room = 14000;
  const scripts = {};
  for (const { path: p, used } of s.scripts ?? []) {
    if (!used) continue;
    let text; try { text = fs.readFileSync(path.join(project, p), 'utf8'); } catch { continue; }
    if (text.length > room) continue;
    room -= text.length;
    scripts[p] = text;
  }
  return { sceneNow: s.text, scripts, tips: `${s.material} In run code, Object means UnityEngine.Object, and C# is version 9. Give objects names, and keep what you make under one root object.` };
}

// Several steps in one call, because what takes an agent long is the turns between calls.
async function build({ agent, steps = [], play }) {
  const did = [], notices = [];
  const ask = async (tool, args) => { const r = await invoke(tool, { agent, ...args }); notices.push(...r.notices ?? []); return r; };
  const stop = (what, r) => ({ error: `${what}: ${r.error ?? (r.errors ?? []).join('\n')}`, did, ...(did.length ? { next: 'What it did stays, and scripts it wrote can be used by name. Send only the rest.' } : {}), ...(notices.length ? { notices } : {}) });
  if (typeof steps === 'string') try { steps = JSON.parse(steps); } catch { return { error: 'steps must be a list.' }; }
  let wrote = false, playing = (await call('playing')).playing;
  if (playing === undefined) playing = (await call('context')).playing; // older Editor package
  if (play && !playing) {
    const r = await ask('play');
    if (r.error) return stop('The game didn\'t start', r);
    playing = true;
  }
  // Some clients drop step objects on the way and send [null] or [true]; say so, or the agent just retries the same way.
  const lost = steps.findIndex((s) => !s || typeof s !== 'object');
  if (lost >= 0) return { error: `Step ${lost + 1} arrived as ${JSON.stringify(steps[lost])}, not as an object, so its content was lost on the way. Send each step as an object with doing and run, or file and content. If that keeps happening, use the run and edit_file tools instead.` };
  const todo = steps.map((s, i) => ({ ...s, n: i + 1 }));
  for (let s; (s = todo.shift());) {
    const what = `Step ${s.n}, ${s.file ?? s.doing ?? 'code'}`;
    if (s.file) {
      const r = await ask('edit_file', { path: s.file, content: s.content });
      // It may be using a script that comes after it, so let that one go first.
      const next = todo.findIndex((x) => x.file && !x.late);
      if (r.error && next >= 0 && /CS0103|CS0246/.test(r.error) && !s.late) { todo.splice(next + 1, 0, { ...s, late: true }); continue; }
      if (r.error) return stop(what, r);
      if (!r.live) wrote = true;
      did.push(r.live || !playing ? `wrote ${s.file}` : `wrote ${s.file}. ${r.note}`);
    } else if (s.run) {
      if (wrote && !playing) {
        wrote = false;
        const r = await ask('compile');
        if (r.error || r.compiled === false) return stop('The scripts don\'t compile', r);
      }
      const r = await ask('run', { code: s.run, doing: s.doing ?? 'working' });
      if (r.error) return stop(what, r);
      did.push((s.doing ?? 'ran') + (r.result !== undefined ? ': ' + JSON.stringify(r.result) : '') + (r.logs ? '\n' + r.logs.join('\n') : ''));
    } else return stop(what, { error: 'a step needs file and content, or run' });
  }
  if (wrote && !playing) {
    const r = await ask('compile');
    if (r.error || r.compiled === false) return stop('The scripts don\'t compile', r);
  }
  if (playing) await sleep(500);   // long enough for a new script to fail at what it does
  const seen = await ask('look', { through: 'game' });
  return { did, playing, ...(notices.length ? { notices } : {}), ...(seen.png ? { png: seen.png } : {}) };
}

const str = (description) => ({ type: 'string', description });
const agent = str('Your id, from join.');
const vec = (description) => ({ type: 'array', items: { type: 'number' }, minItems: 3, maxItems: 3, description });
const targets = { type: 'array', items: { type: 'string' }, description: 'Hierarchy paths ("Arena/Rock"), "id:<number>", or files ("Assets/...").' };
// Claude Code looks tools up before using them unless told otherwise, which takes it a turn.
// Hints tell hosts what a call can do. Everything runs in the local Editor, so openWorldHint is always false.
const hint = (readOnlyHint, destructiveHint, idempotentHint) => ({ readOnlyHint, destructiveHint, idempotentHint, openWorldHint: false });
const hints = {
  layout: hint(false, false, false),   // adds a new root each time
  join: hint(false, false, false),     // every call registers a new agent
  build: hint(false, true, false),     // runs C# and writes files
  report: hint(false, false, false),   // appends a response each time
  status: hint(true, false, true),
  claim: hint(false, false, true),
  release: hint(false, false, true),
  run: hint(false, true, false),       // arbitrary C# in the Editor
  edit_file: hint(false, true, false), // overwrites files, and old/new is not repeatable
  compile: hint(false, false, true),
  look: hint(true, false, true),       // a temporary camera, removed afterwards
  play: hint(false, false, true),
  stop: hint(false, false, true),
  leave: hint(false, false, true),
};
const tool = (name, description, properties, required) => ({ name, description, inputSchema: { type: 'object', properties, required }, annotations: { title: name, ...hints[name] }, _meta: { 'anthropic/alwaysLoad': true } });

const role = { type: 'string', enum: ['builder', 'coder', 'lighting', 'painter', 'interface', 'effects', 'sound', 'lead'], description: 'Your job. It picks your portrait and colour in the Editor.' };
const identity = { agent, name: str('For a new agent pass a job title such as Level Designer instead of agent.'), role };
const tools = [
  tool('layout', 'Create a line, grid or ring under a new root in one call. Pass name to skip a separate join. Children use prefix plus a zero-based index padded to at least two digits, in row-major order. Returns the actual child count. Use look for visual review.',
    { ...identity, root: str('Unique root name.'), prefix: str('Child name prefix, default Item.'),
      kind: { type: 'string', enum: ['empty','point','cube','sphere','cylinder','capsule','plane','quad'], description: 'Empty transforms by default. Point creates point lights.' },
      columns: { type: 'integer', minimum: 1, maximum: 1024, description: 'Items per row or ring. At most 1024 total.' },
      rows: { type: 'integer', minimum: 1, maximum: 1024, description: 'Defaults to one.' },
      origin: vec('Root world position, default zero.'), step: vec('Column offset, default [1,0,0].'),
      rowStep: vec('Row offset, default [0,0,1].'), rotation: vec('Child local Euler angles.'), scale: vec('Child local scale.'),
      radius: { type: 'number', minimum: 0, description: 'Positive for an XZ ring starting at +X toward +Z. Overrides step.' } }, ['root','columns']),
  tool('join', 'Use for discovery. You share one live Unity Editor with other agents and the user. Returns your agent id, who else is here, and the whole scene with the scripts in it, so you can build straight away without looking around first. Each subagent joins under its own name.',
    { name: str('A short job title people see in the Editor, such as Lighting Artist.'), task: str('What you are here to do, in a few words.'), role }, ['name']),
  tool('build', 'The quickest way to make a change: send all of it in one call, scripts and scene edits together. The steps happen in order and stop at the first that fails. Comes back with any errors, including ones the game throws just after, and a picture from the game camera. Check it against the brief and fix what is visibly wrong.',
    { ...identity, play: { type: 'boolean', description: 'Start the game first, if it is not running. True whenever there are new scripts, unless the user wants it stopped: in a running game they work at once and need no compile, and what you change stays when it stops.' },
      steps: { type: 'array', minItems: 1, description: 'Each is either a file (file and content) or code to run (run and doing). Write a script before the code that uses it.',
        items: { type: 'object', properties: { file: str('A script or text file to write, such as Assets/Scripts/Door.cs.'), content: str('The whole file.'), run: str('C# statements, as for the run tool.'), doing: str('What the step does, in 2 to 6 words.') }, required: ['doing'] } } }, ['steps']),
  tool('report', 'Optional. Post a short progress update on your Crew card for the user. Use thinking while planning, working during implementation, done when finished.',
    { agent, phase: { type: 'string', enum: ['thinking','working','done'] }, overview: { type: 'string', minLength: 1, maxLength: 120 }, response: { type: 'string', maxLength: 2000, description: 'Optional public response with details, findings or verification.' } }, ['agent','phase','overview']),
  tool('status', 'Who is here, what each agent holds, and whether the Editor is compiling or in Play Mode.', {}, []),
  tool('claim', 'Reserve existing scene objects (with their children) or files before longer work. Anything you change is also held for you until 90 seconds after your last edit to it. Others can still add things under objects you only hold that way, but not under ones you claimed.', { agent, targets }, ['agent', 'targets']),
  tool('release', 'Give back what you hold. Leave out targets to give back everything.', { agent, targets }, ['agent']),
  tool('run', 'Run C# in the Editor: anything the Editor API can do. The code is a method body; use return to get a value back. Changing an object someone else holds undoes the whole run. Find objects by name or Crew.CrewIds.ToObject(id) with the ids Crew reports, never by Selection. Keep runs short. Do not save scenes unless asked to. It works while the game is running too: what you change stays when the game stops, and what the game does by itself does not.',
    { ...identity, code: str('C# statements. UnityEngine, UnityEditor, System and Linq are imported.'), doing: str('What this does in 2 to 6 words, shown to the user, such as "moving the sofa".') }, ['code', 'doing']),
  tool('edit_file', 'Create or edit a script or text asset. Pass content for the whole file, or old and new to replace one passage. Nothing compiles until you call compile. While the game is running, a new script is live at once and run can add it; a change to one the game already had waits until it stops.',
    { agent, path: str('Such as Assets/Scripts/Door.cs'), content: str('The whole file.'), old: str('Text to replace. Must occur once.'), new: str('Its replacement.') }, ['agent', 'path']),
  tool('compile', 'Import changed files and compile. Waits for other agents who are mid-edit, then compiles once for everyone and returns the errors.', { agent }, ['agent']),
  tool('look', 'See the scene from your own camera, without moving the user\'s view.', { agent, target: str('Object to frame.'), from: vec('Camera position.'), to: vec('Point to look at.') }, ['agent']),
  tool('play', 'Start the game (Play Mode). Everyone can keep working while it runs, so there is no need to stop it to make changes. When you test the game, pass goal, and report from your test code as it goes, because the user watches it live: Crew.Playtest.Step("Fight 2: sell every hit", 0.4f), Crew.Playtest.Show("health", hp) and Crew.Playtest.Check("the goon falls", goon.IsDown). status returns the result.',
    { agent, goal: str('What you are testing, in a few words, such as "Can the hero beat three goons". Also works when the game is already running.') }, ['agent']),
  tool('stop', 'Stop the game. Only when the user wants that, or a script the game already had needs to compile.', { agent }, ['agent']),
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
    const key = kv.slice(0, i);
    if (name === 'layout' && ['columns', 'rows', 'radius'].includes(key)) v = Number(v);
    if (name === 'build' && key === 'play' && /^(true|false)$/.test(v)) v = v === 'true';
    args[key] = v;
  }
  try {
    const reply = await dispatch(name, args);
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
      instructions: 'You share one live Unity Editor with other agents and the user. Identify each agent by job title and choose a matching role. Call layout, run or build directly with name, and reuse the returned agent id after that. Call join first only when you need to see the scene. Make each part in as few calls as you can. For visual work, inspect the game camera image that build returns and fix what is visibly wrong. Change the Editor only through these tools, so the others can see what you are doing and your edits don\'t collide.' };
  }
  if (m.method === 'ping') return {};
  if (m.method === 'tools/list') return { tools };
  if (m.method !== 'tools/call') throw Object.assign(new Error('Unknown method ' + m.method), { code: -32601 });
  const { name, arguments: args = {} } = m.params;
  try {
    const reply = await dispatch(name, args, mine);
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
