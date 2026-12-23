// What the person sees while an agent tests the game, against an open Editor:  node test/playtest.test.mjs <unity project>
// Plays with a virtual gamepad, as agents do. Needs the Input System in the project. Never saves the scene.
//   --hold <seconds>   keep the test running that long, to look at it
import { spawn } from 'node:child_process';
import readline from 'node:readline';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const project = path.resolve(process.argv[2]);
const hold = process.argv[3] === '--hold' ? Number(process.argv[4]) : 0;
const server = path.join(path.dirname(fileURLToPath(import.meta.url)), '..', 'package', 'Server~', 'crew.mjs');
let failures = 0;
const check = (name, ok, detail) => { if (!ok) failures++; console.log((ok ? 'ok    ' : 'FAIL  ') + name + (ok ? '' : '\n      ' + JSON.stringify(detail ?? '').slice(0, 900))); };
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

const p = spawn(process.execPath, [server, '--project', project], { stdio: ['pipe', 'pipe', 'inherit'] });
const pending = new Map(); let n = 0, id;
readline.createInterface({ input: p.stdout }).on('line', (l) => { const m = JSON.parse(l); pending.get(m.id)(m); });
const rpc = (method, params) => { const i = ++n; return new Promise((r) => { pending.set(i, r); p.stdin.write(JSON.stringify({ jsonrpc: '2.0', id: i, method, params }) + '\n'); }); };
const tool = async (name, args = {}) => { const m = await rpc('tools/call', { name, arguments: id ? { agent: id, ...args } : args }); const out = { isError: m.result.isError }; for (const c of m.result.content) try { Object.assign(out, JSON.parse(c.text)); } catch { out.error = c.text; } return out; };
const run = (code, doing = 'testing') => tool('run', { code, doing });
const test = async () => (await tool('status')).playtest;

await rpc('initialize', {});
id = (await tool('join', { name: 'Playtester', task: 'Try the fight' })).agent;
let r = await run('Crew.Playtest.Step("nobody is playing"); return Crew.Playtest.Check("still answers", true);');
check('reporting outside a game does no harm', r.result === true && !(await test())?.running, r);

const before = (await run('return PlayerSettings.runInBackground;')).result;
r = await tool('play', { goal: 'Can the hero beat three goons' });
check('the game starts', r.playing, r);
// Unity may reload scripts on the way in.
let t; for (let i = 0; i < 60; i++) { await sleep(500); r = await run('return EditorApplication.isPlaying && Time.frameCount > 3;'); if (r.result === true) break; }
const frame = async () => (await run('return Time.frameCount;')).result;
const from = await frame(); await sleep(1000);
check('the game runs with Unity in the background', await frame() > from + 5, from);
t = await test();
check('the test says who and what', t?.running && t.by === id && t.goal === 'Can the hero beat three goons', t);

r = await run(`var pad = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>("CrewTestPad");
  UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
  UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode = UnityEngine.InputSystem.InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
  UnityEngine.InputSystem.InputSystem.QueueStateEvent(pad, new UnityEngine.InputSystem.LowLevel.GamepadState { leftStick = new Vector2(1, 1) }.WithButton(UnityEngine.InputSystem.LowLevel.GamepadButton.West));
  Crew.Playtest.Step("Fight 2: sell every hit", 0.4f); Crew.Playtest.Show("health", 64.258f); Crew.Playtest.Show("meter", 30); Crew.Playtest.Show("health", 60);
  Crew.Playtest.Check("the goon falls", true); Crew.Playtest.Check("the crowd cheers", false, "nobody clapped");
  Debug.Log("round one"); Debug.Log("round one"); return 1;`, 'starting the second fight');
check('test code can report', r.result === 1, r);
const input = 'Crew.Playtest.Input';
r = await run(`return ${input};`);
for (let i = 0; i < 10 && !/stick/.test(r.result ?? ''); i++) { await sleep(150); r = await run(`return ${input};`); }
check('shows what the simulated player presses', /left stick up right, .*West/.test(r.result), r);
r = await run('return string.Join("|", Crew.Playtest.Last.values.Select(v => v.Key + "=" + v.Value));');
check('a value replaces the one before', r.result === 'health=60|meter=30', r);
r = await run('return string.Join("|", Crew.Playtest.Last.entries.Select(e => e.kind + ":" + e.text + ":" + e.times));');
check('log lines are shown, and repeats counted', /Log:round one:2/.test(r.result), r);
check('so is what the agent runs', /Did:starting the second fight/.test(r.result), r);
await run('for (int i = 0; i < 500; i++) Debug.Log("spam " + i); return 1;');
r = await run('return Crew.Playtest.Last.entries.Count + " " + (Crew.Playtest.Last.skipped > 400) + " " + Crew.Playtest.Last.entries.Any(e => e.text.StartsWith("the crowd cheers"));');
check('a flood of log lines is cut short and checks stay', /^\d{1,2} True True$/.test(r.result), r);
await run('Debug.LogError("no such clip"); return 1;');
t = await test();
check('status gives the tally', t.step === 'Fight 2: sell every hit' && t.passed === 1 && t.failed === 1 && t.errors === 1, t);
check('and what went wrong', t.problems.includes('the crowd cheers: nobody clapped') && t.problems.includes('no such clip'), t);
if (hold) await sleep(hold * 1000);

await run('foreach (var d in UnityEngine.InputSystem.InputSystem.devices.ToArray()) if (d.name.StartsWith("CrewTestPad")) UnityEngine.InputSystem.InputSystem.RemoveDevice(d); return 1;');
await sleep(200);
r = await run(`return ${input} == null;`);
check('no input line without a simulated device', r.result === true, r);
r = await tool('stop');
check('the game stops', r.playing === false, r);
for (let i = 0; i < 20; i++) { await sleep(500); t = await test(); if (t && !t.running) break; }
check('the result stays after Stop', t && !t.running && t.failed === 1 && t.goal === 'Can the hero beat three goons', t);
r = await run('return PlayerSettings.runInBackground;');
check('Run In Background is as it was', r.result === before, { before, r });
await tool('leave');
p.stdin.end();
console.log(failures ? `\n${failures} failed` : '\nall passed');
process.exit(failures ? 1 : 0);
