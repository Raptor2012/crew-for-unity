// The quick way to change a game. An agent app spends nearly all its time taking turns: it asks for
// something, waits, reads the answer, and asks again. Here the model gets the scene up front and
// writes blocks that run in Unity the moment each one is finished, and big jobs are split between
// several writers working at once.
import { spawn } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import readline from 'node:readline';

const rules = (scene) => `You are Crew, working inside the user's open Unity Editor. You change the game by writing blocks. Each block runs the moment you close it, while you are still writing, so start at once. No preamble, no explanations, no comments in code. Write as little as does the job well.

\`\`\`run lighting the street
C# statements, run in the Editor. After "run" comes 2 to 5 words for the user to read.
\`\`\`
\`\`\`file Assets/Scripts/Door.cs
The whole text of a script or text file.
\`\`\`
\`\`\`read Assets/Scripts/Door.cs
\`\`\`
\`\`\`look 8,5,-12 to 0,1,0
\`\`\`
\`\`\`play
\`\`\`
\`\`\`stop
\`\`\`

- run is a method body. System, Linq, Collections.Generic, UnityEngine, UnityEditor and SceneManagement are imported, and Object means UnityEngine.Object. One thing per block. If it throws, all of that block's changes are undone and you get the error. "return x;" shows you x, but costs a round trip, so only when you can't go on without it. Never print or return to confirm something worked: you hear only if it didn't.
- ${scene.material}
- What you need to know about the scene is below. Trust it rather than looking again. look gives you a picture from a point towards a point, and read gives you a file; both cost a round trip.
- Use exact positions and sizes. Unity is y up, metres. Give objects names, and put what you make under one root object. Leave alone what you weren't asked to change. Never save the scene. Use DestroyImmediate. Never call AssetDatabase.Refresh. Delete an old version of something before making it again.
- What you change while the game runs stays when it stops. Scripts: write a new one with file, and the game starts by itself if it isn't running, because there new scripts work straight away. Then a run can add it with AddComponent<Name>(). A script Unity already has can only change while the game is stopped: stop, file, then play if it was playing.
- Code: C# 9, so "var f = (a, b) => ..." doesn't compile. Write numbers as floats (1.5f). UnityEngine.Random, not Random. No classes or usings in run; local functions are fine, declared before use.`;

const lead = `
When the job is more than about 30 lines of code, don't write any of it yourself. Hand it out, and all of it gets written at the same time:

\`\`\`part Boat
A small sailing boat at (8, 0, -5), 4 m long, pointing +x, under root "Harbour". Dark blue hull, cream sail. Bobs in the water with Assets/Scripts/BoatBob.cs.
\`\`\`

Make it 4 to 8 parts of about the same size, the biggest first, each something one writer can do in 40 lines without seeing the others. The job takes as long as its longest part, so split anything big: a tower, its windows and door, and its lamp room are three parts. If the user names the agents, split each one's work further like this. When it's something to look at, give parts to what makes it feel finished too: the surroundings out to the horizon, paths and plants, small props, warm lights. In at most 40 words each say what, where, how big, which colours, and the parent to put it under; where parts meet, give both the same numbers. Choose sizes so the whole of it fits in the game camera's picture with room above, taking the view's slope into account. The writers see the user's message and fill in the rest. Everyone waits for the plan, so write it straight away.

When the job changes the mood of the whole picture, such as the light, the weather or the sky, make it striking from where the game's camera is. For a sunset that means the sun's glowing disc low in view and off to one side, a rich sky, its light on the ground, and fog the colour of the horizon so the far edge melts away. All of it goes in one run block. Paint a sky into a texture, because a shader would have to compile first: a "Skybox/Panoramic" material whose _MainTex is a 1024 by 512 Texture2D, where direction d is at u = 0.5 - Mathf.Atan2(d.z, d.x) / (2 * Mathf.PI) and v = 1 - Mathf.Acos(d.y) / Mathf.PI. Colour each pixel by its height, then add the disc and glow by its angle from the sun. Add no objects. Then an empty look block shows you the game camera's view; if something is plainly wrong, fix it in one short run, and you're done.

When everything is in, you see a picture of it. When everything is done, finish with one short plain sentence for the user, outside any block.`;

const helper = `
Several writers are working on the user's message at once, and you only do the part you're given, in one run block of at most 40 lines, biggest shapes first, plus its script if it has one. Then stop: everyone waits for the slowest, so no extras in a second block. No closing words. Don't play or stop the game: that's taken care of.

If it's something to look at, it should belong in a finished, polished game: a strong, slightly uneven silhouette, then trims, frames, caps, planks, ropes, steps and other second shapes that catch the light, then one or two small touches someone would notice. Nothing floats or sinks into something else. Colours vary a little from piece to piece. Build meshes with unshared vertices for flat shading, wound clockwise seen from outside, or use primitives. No lettering unless the user asks for it: a TextMesh shows through walls. Loops and small local functions keep it to 40 lines. If it's behaviour or a fix, just do it simply and well.`;

// ---- models

const clean = () => Object.fromEntries(Object.entries(process.env).filter(([k]) => !/^(CLAUDECODE|CLAUDE_CODE|CLAUDE_AGENT|AI_AGENT)/i.test(k)));

function find(name) {
  const win = process.platform === 'win32';
  const dirs = [...(process.env.PATH ?? '').split(path.delimiter), path.join(os.homedir(), '.local', 'bin'), '/usr/local/bin', '/opt/homebrew/bin'];
  for (const d of dirs) for (const ext of win ? ['.exe', '.cmd'] : ['']) {
    const f = path.join(d, name + ext);
    try { if (d && fs.statSync(f).isFile()) return f; } catch { }
  }
}

const quote = (a) => (/[\s"&|<>^{}]/.test(a) || a === '' ? `"${a.replace(/"/g, '\\"')}"` : a);
const start = (file, args, cwd) => file.endsWith('.cmd')
  ? spawn(process.env.ComSpec ?? 'cmd.exe', ['/d', '/s', '/c', `"${[file, ...args].map(quote).join(' ')}"`], { cwd, env: clean(), stdio: ['pipe', 'pipe', 'ignore'], windowsHide: true, windowsVerbatimArguments: true })
  : spawn(file, args, { cwd, env: clean(), stdio: ['pipe', 'pipe', 'ignore'], windowsHide: true });

/// A conversation with Claude Code, with no tools of its own: all it can do is write.
class Claude {
  constructor(file, model, system) {
    // In a file, because it's long and Windows is fussy about quotes.
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'crew-'));
    const f = path.join(dir, 'system.txt');
    fs.writeFileSync(f, system);
    fs.writeFileSync(path.join(dir, 'settings.json'), '{"alwaysThinkingEnabled":false}');
    this.p = start(file, ['-p', '--model', model, '--effort', 'low', '--settings', path.join(dir, 'settings.json'), '--input-format', 'stream-json', '--output-format', 'stream-json', '--include-partial-messages', '--verbose',
      '--tools', '', '--strict-mcp-config', '--setting-sources', '', '--no-session-persistence', '--system-prompt-file', f], os.tmpdir());
    this.p.on('exit', () => { try { fs.rmSync(dir, { recursive: true }); } catch { } this.fail?.(new Error('Claude Code stopped.')); });
    this.p.on('error', (e) => this.fail?.(e));
    readline.createInterface({ input: this.p.stdout }).on('line', (l) => {
      let m; try { m = JSON.parse(l); } catch { return; }
      const d = m.event?.delta;
      if (m.type === 'stream_event' && d?.type === 'text_delta') this.text?.(d.text);
      if (m.type === 'rate_limit_event' && process.env.CREW_DEBUG) console.error('   [limit ' + m.rate_limit_info?.rateLimitType + ' ' + m.rate_limit_info?.utilization + ']');
      if (m.type === 'result') m.is_error ? this.fail?.(new Error(m.result ?? 'Claude Code failed.')) : this.done?.(m.usage);
    });
  }
  ask(text, png, onText) {
    return new Promise((done, fail) => {
      Object.assign(this, { text: onText, done, fail });
      const content = [...(png ? [{ type: 'image', source: { type: 'base64', media_type: 'image/png', data: png } }] : []), { type: 'text', text }];
      this.p.stdin.write(JSON.stringify({ type: 'user', message: { role: 'user', content } }) + '\n');
    });
  }
  close() { this.fail = null; this.p.kill(); }
}

/// The same with Codex.
class Codex {
  constructor(file, model, system) {
    this.p = start(file, ['app-server'], os.tmpdir());
    this.n = 0; this.pending = new Map();
    this.p.on('exit', () => this.fail?.(new Error('Codex stopped.')));
    this.p.on('error', (e) => this.fail?.(e));
    readline.createInterface({ input: this.p.stdout }).on('line', (l) => {
      let m; try { m = JSON.parse(l); } catch { return; }
      if (m.id !== undefined && this.pending.has(m.id)) { const [ok, no] = this.pending.get(m.id); this.pending.delete(m.id); m.error ? no(new Error(m.error.message)) : ok(m.result); return; }
      if (m.method === 'item/agentMessage/delta') this.text?.(m.params.delta);
      if (m.method === 'turn/completed') m.params.turn?.error ? this.fail?.(new Error(m.params.turn.error.message)) : this.done?.();
    });
    this.ready = (async () => {
      await this.rpc('initialize', { clientInfo: { name: 'crew', title: 'Crew', version: '0.3.1' }, capabilities: { experimentalApi: true } });
      this.p.stdin.write(JSON.stringify({ method: 'initialized' }) + '\n');
      const r = await this.rpc('thread/start', { model, cwd: os.tmpdir(), approvalPolicy: 'never', sandbox: 'read-only', baseInstructions: system + '\nNever use tools of your own.', ephemeral: true, serviceTier: 'priority', config: { web_search: 'disabled' } });
      this.id = r.thread.id;
    })();
    this.ready.catch(() => {});
  }
  rpc(method, params) { const id = ++this.n; return new Promise((ok, no) => { this.pending.set(id, [ok, no]); this.p.stdin.write(JSON.stringify({ id, method, params }) + '\n'); }); }
  async ask(text, png, onText) {
    await this.ready;
    const input = [...(png ? [{ type: 'image', url: 'data:image/png;base64,' + png }] : []), { type: 'text', text }];
    return new Promise((done, fail) => {
      Object.assign(this, { text: onText, done, fail });
      this.rpc('turn/start', { threadId: this.id, input, effort: 'low' }).catch(fail);
    });
  }
  close() { this.fail = null; this.p.kill(); }
}

function models() {
  const want = process.env.CREW_WITH, lead = process.env.CREW_LEAD, writer = process.env.CREW_WRITER;
  const claude = want !== 'codex' && find('claude'), codex = want !== 'claude' && find('codex');
  if (claude) return (system, big) => new Claude(claude, (big ? lead : writer) ?? 'sonnet', system);
  if (codex) return (system, big) => new Codex(codex, (big ? lead : writer) ?? (big ? 'gpt-6.2-sol' : 'gpt-6-luna'), system);
  throw new Error('This needs Claude Code or Codex installed and signed in.');
}

// ---- reading blocks as they are written

/// Calls onBlock(kind, arg, body) as each block closes. end() returns the words outside them.
function blocks(onBlock, onOpen) {
  let rest = '', open = null, said = '';
  const line = (l) => {
    const fence = /^\s*```\s*(\w*)\s*(.*)$/.exec(l);
    if (open) {
      if (fence && !fence[1]) { onBlock(open.kind, open.arg, open.body.join('\n')); open = null; }
      else open.body.push(l);
    } else if (fence && fence[1]) { open = { kind: fence[1].toLowerCase(), arg: fence[2].trim(), body: [] }; onOpen?.(open.kind); }
    else said += l + '\n';
  };
  return {
    add(text) { rest += text; for (let i; (i = rest.indexOf('\n')) >= 0; rest = rest.slice(i + 1)) line(rest.slice(0, i).replace(/\r$/, '')); },
    end() {
      if (rest) line(rest);
      rest = '';
      if (open && open.body.length) onBlock(open.kind, open.arg, open.body.join('\n'));
      open = null;
      return said.trim();
    },
  };
}

// ---- doing the job

/// call(tool, args) reaches Unity. tell(line) reports progress.
export async function fast({ project, call, request, picture = false, tell = () => {} }) {
  if (!request.trim()) throw new Error('Say what to do.');
  const t0 = Date.now(), at = () => ((Date.now() - t0) / 1000).toFixed(1) + 's';
  const make = models();
  const scene = await call('context', {});
  if (scene.error) throw new Error(scene.error);
  const agents = [], writers = [], team = `${process.pid}-${t0}`;
  let playing = scene.playing;

  let about = scene.text;
  const named = (p) => request.toLowerCase().includes(path.basename(p, '.cs').toLowerCase());
  let room = 14000;
  for (const s of (scene.scripts ?? []).sort((a, b) => named(b.path) - named(a.path) || b.used - a.used)) {
    if (!s.used && !named(s.path)) continue;
    let text; try { text = fs.readFileSync(path.join(project, s.path), 'utf8'); } catch { continue; }
    if (text.length > room) continue;
    room -= text.length;
    about += `\n\n${s.path}:\n${text.trim()}`;
  }

  // New scripts work at once in a running game, and take ten seconds or more to compile otherwise.
  let running = playing ? Promise.resolve() : null;
  const run = (agent) => running ??= (async () => {
    const r = await call('play', { agent: await agent });
    if (r.error) tell(`${at()} couldn't start the game: ${r.error}`); else { playing = true; tell(`${at()} started the game`); }
  })();
  const early = /\bplay ?mode\b|\bscripts?\b|\.cs\b|\b(game|it) running\b/i.test(request) && !/\b(stop|fix|bug|broken|wrong|error)|(don't|don’t|do not|without)\W+(\w+\W+)?(start|play|run)/i.test(request);

  // A script nobody put on anything does nothing, and the writer won't have noticed.
  const scripts = new Set();
  const idle = async (agent) => {
    const names = [...scripts];
    scripts.clear();
    if (!names.length) return [];
    const r = await call('run', { agent, doing: 'checking the scripts', code: `var on = new HashSet<string>(Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(m => m != null).Select(m => m.GetType().Name)); return string.Join(", ", new[] { ${names.map((n) => `"${n}"`).join(', ')} }.Where(n => !on.Contains(n)));` });
    return r.result ? [`Not on any object in the scene: ${r.result}. Add it where it belongs, unless something else uses it.`] : [];
  };

  // Starting a model takes a second or two, so helpers get going while the lead is still writing their brief.
  const hire = (system, big) => { const w = make(system, big); writers.push(w); return w; };
  const ready = [];

  async function writer(name, me, first, isLead) {
    const id = call('join', { name, task: request.slice(0, 80), team }).then((r) => { agents.push(r.agent); return r.agent; });
    if (isLead && early) run(id);
    let parts = [];
    let failures = [], said = '', ask = first, png = null, wrote = false, waves = 0;

    const compile = async (agent) => {
      wrote = false;
      const r = await call('compile', { agent });
      tell(`${at()} ${name}: compiled${r.errors?.length ? ' with errors' : ''}`);
      if (r.error || r.compiled === false) { failures.push(`The scripts don't compile: ${(r.errors ?? [r.error]).join('\n')}`); return false; }
      return true;
    };

    const act = async (kind, arg, body) => {
      const agent = await id;
      if (kind === 'play' || kind === 'stop') {
        if (!isLead) return;
        if (kind === 'stop') running = null;
        else if (running) return running;
        if (wrote && kind === 'play' && !await compile(agent)) return;
        const r = await call(kind, { agent });
        if (r.error) failures.push(`${kind}: ${r.error}`); else { playing = kind === 'play'; if (playing) running = Promise.resolve(); }
        tell(`${at()} ${name}: ${kind}`);
      } else if (kind === 'file') {
        if (/^Assets\/.*\.cs$/.test(arg) && !arg.includes('/Editor/') && !playing && !fs.existsSync(path.join(project, arg))) await run(id);
        const r = await call('edit_file', { agent, path: arg, content: body + '\n' });
        tell(`${at()} ${name}: wrote ${arg}${r.error ? ', ' + r.error.slice(0, 200) : ''}`);
        if (r.error) failures.push(`${arg}: ${r.error}`);
        else if (r.live) scripts.add(path.basename(arg, '.cs'));
        else if (playing) failures.push(`${arg}: ${r.note}`);
        else wrote = true;
      } else if (kind === 'read') {
        const f = path.resolve(project, arg);
        try {
          if (!f.startsWith(path.resolve(project) + path.sep)) throw new Error('that is outside the project');
          failures.push(`${arg}:\n${fs.readFileSync(f, 'utf8').slice(0, 30000)}`);
        } catch (e) { failures.push(`${arg}: ${e.message}`); }
      } else if (kind === 'look') {
        const n = (arg + ' ' + body).match(/-?\d+(\.\d+)?/g)?.map(Number) ?? [];
        const r = await call('look', !n.length && !arg ? { agent, through: 'game' } : n.length >= 6 ? { agent, from: n.slice(0, 3), to: n.slice(3, 6) } : { agent, target: arg });
        if (r.png) { png = r.png; failures.push('The picture you asked for.'); } else failures.push('look: ' + r.error);
      } else if (kind === 'run' || kind === 'csharp' || kind === 'cs') {
        if (wrote && !playing && !await compile(agent)) return;
        const doing = arg || 'working';
        const r = await call('run', { agent, code: body, doing });
        tell(`${at()} ${name}: ${doing}${r.error ? ', ' + r.error.slice(0, 200) : ''}`);
        if (r.error) failures.push(`"${doing}" failed, so none of that block happened: ${r.error}`);
        else if (r.result !== undefined) failures.push(`"${doing}" returned: ${JSON.stringify(r.result).slice(0, 4000)}`);
        for (const x of r.notices ?? []) if (/threw/.test(x)) failures.push(x);
      } else failures.push(`There is no "${kind}" block.`);
    };

    for (let round = 0; round < 6; round++) {
      let queue = Promise.resolve();
      const out = blocks((kind, arg, body) => {
        if (kind === 'part' && isLead && waves < 2) {
          const word = (arg || 'Helper ' + (parts.length + 1)).slice(0, 24);
          tell(`${at()} handed out ${word}`);
          parts.push(writer(word, ready.shift() ?? hire(rules(scene) + helper), `${about}\n\nThe user's message:\n${request}\n\nYour part is ${word}:\n${body}`, false)
            .catch((e) => ({ failures: [`${word} stopped: ${e.message}`] })));
          return;
        }
        queue = queue.then(() => act(kind, arg, body)).catch((e) => { failures.push(e.message); });
      }, (kind) => { if (kind === 'part' && isLead && waves < 2) while (ready.length < 2) ready.push(hire(rules(scene) + helper)); });
      const picture = png; png = null;
      const asked = Date.now(); let firstAt = 0, chars = 0;
      const usage = await me.ask(ask, picture, (t) => { firstAt ||= Date.now(); chars += t.length; out.add(t); });
      if (process.env.CREW_DEBUG) tell(`   [${name} round ${round}: first word ${((firstAt - asked) / 1000).toFixed(1)}s, done ${((Date.now() - asked) / 1000).toFixed(1)}s, ${chars} chars, ${usage?.output_tokens} tokens]`);
      const words = out.end();
      if (words) said = words;
      await queue;

      if (parts.length) {
        for (const p of await Promise.all(parts)) failures.push(...p.failures);
        failures.push(...await idle(await id));
        parts = [];
        waves++;
        tell(`${at()} every part is in`);
        if (!playing) wrote = true;   // a part may have left a script to compile
        if (wrote) await compile(await id);
        const r = await call('look', { agent: await id, through: 'game' });
        if (r.png) png = r.png;
        const wrong = failures.length ? '\nThese went wrong:\n' + failures.join('\n') : '';
        ask = waves === 1
          ? `Every part is in, and this is the game camera's view.${wrong}\nIs anything broken, missing, floating, sunk, in the wrong place or the wrong way round? Fix only what anyone would notice, in one short run, or as parts if it takes more than 30 lines. No new scripts or shaders. Leave what is fine alone, and don't move or resize whole things to suit the camera. Finish with the one sentence for the user.`
          : `The second pass is in, and this is how it looks.${wrong}\nIf something is plainly broken, fix it in one short run. Finish with the one sentence for the user.`;
        failures = [];
        continue;
      }
      if (wrote && isLead) await compile(await id);   // helpers leave it to the lead, so it happens once
      if (isLead && failures.length === 0 && !png) failures.push(...await idle(await id));
      if (failures.length === 0 && !png) break;
      ask = failures.join('\n\n') + (isLead ? '\n\nCarry on. If nothing is left to do, just say the one sentence for the user.' : '\n\nFix it, or if it is fine as it is, just say so.');
      failures = [];
    }
    return { said, failures };
  }

  try {
    const r = await writer('Crew', hire(rules(scene) + lead, true), `${about}\n\nThe user's message:\n${request}`, true);
    tell(`${at()} done`);
    const seconds = +((Date.now() - t0) / 1000).toFixed(1);
    const png = picture ? (await call('look', { agent: agents[0], through: 'game' })).png : undefined;
    return { png, said: r.said || 'Done.', problems: r.failures, seconds };
  } finally {
    for (const w of writers) w.close();
    await Promise.allSettled(agents.map((a) => call('leave', { agent: a })));
  }
}
