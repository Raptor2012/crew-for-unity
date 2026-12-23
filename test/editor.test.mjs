// End-to-end test against an open Editor:  node test/editor.test.mjs <unity project>
// Works on throwaway objects under "Crew test" and never saves the scene.
import { spawn, execFileSync } from 'node:child_process';
import readline from 'node:readline';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const project = path.resolve(process.argv[2]);
const server = path.join(path.dirname(fileURLToPath(import.meta.url)), '..', 'package', 'Server~', 'crew.mjs');
let failures = 0;
const check = (name, ok, detail) => { if (!ok) failures++; console.log((ok ? 'ok    ' : 'FAIL  ') + name + (ok ? '' : '\n      ' + JSON.stringify(detail ?? '').slice(0, 900))); };

class Client {
  constructor() {
    this.p = spawn(process.execPath, [server, '--project', project], { stdio: ['pipe', 'pipe', 'inherit'] });
    this.pending = new Map(); this.n = 0;
    readline.createInterface({ input: this.p.stdout }).on('line', (l) => { const m = JSON.parse(l); this.pending.get(m.id)(m); });
  }
  rpc(method, params) { const id = ++this.n; return new Promise((r) => { this.pending.set(id, r); this.p.stdin.write(JSON.stringify({ jsonrpc: '2.0', id, method, params }) + '\n'); }); }
  async tool(name, args = {}) {
    const m = await this.rpc('tools/call', { name, arguments: this.id ? { agent: this.id, ...args } : args });
    const out = { isError: m.result.isError };
    for (const c of m.result.content) { if (c.type === 'image') out.image = c.data; else try { Object.assign(out, JSON.parse(c.text)); } catch { out.error = c.text; } }
    return out;
  }
  run(code, doing = 'testing') { return this.tool('run', { code, doing }); }
  async join(name) { await this.rpc('initialize', {}); const r = await this.tool('join', { name, task: 'test' }); this.id = r.agent; return r; }
  async close() { this.p.stdin.end(); await new Promise((r) => this.p.on('exit', r)); }
}

// `--result-only` prints {success, result} on older unity CLIs and the bare value on newer ones.
const evalOut = (out) => { const v = JSON.parse(out); return v !== null && typeof v === 'object' && 'result' in v ? v : { success: true, result: v }; };
const F = (n) => `GameObject.Find("Crew test/${n}")`;
// An old saved fixture makes GameObject.Find resolve the wrong hierarchy.
const preflight = evalOut(execFileSync('unity', ['command', 'script', 'eval',
  'return !Application.isPlaying && Crew.State.AgentCount == 0 && Crew.State.Claims.Count == 0 && !System.IO.Directory.Exists("Assets/CrewTest") && !UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().Any(g => new[]{"Crew test","Crew grid test","Crew ring test","Crew reload test"}.Contains(g.name));',
  '--project-path', project, '--result-only'], { encoding: 'utf8' }));
if (preflight.result !== true) throw new Error('Use a clean Edit Mode scene without agents, claims, Crew test fixtures or Assets/CrewTest.');
const A = new Client(), B = new Client();
await A.join('Alpha'); const jb = await B.join('Beta');
check('the second agent sees the first', jb.agents.some((a) => a.name === 'Alpha'), jb);

check('agent publishes a progress summary', (await A.tool('report', { phase: 'thinking', overview: 'Check the scene', response: 'Checking the active camera.' })).reported);
const progress = (await B.tool('status')).agents.find(a => a.id === A.id);
check('other agents see phase and overview', progress.phase === 'thinking' && progress.overview === 'Check the scene', progress);
check('unknown progress phase rejected', (await A.tool('report', { phase: 'unknown', overview: 'Rejected' })).isError);
check('blank overview rejected', (await A.tool('report', { phase: 'working', overview: ' ' })).isError);
check('agent reports completion', (await A.tool('report', { phase: 'done', overview: 'Checked the scene' })).reported);

// The fast path must protect its whole hierarchy just like a scripted edit.
const designer = new Client();
await designer.rpc('initialize', {});
const grid = { name: 'Level Designer', role: 'builder', root: 'Crew grid test', columns: 3, rows: 2, prefix: 'Slot', step: [2,0,0], rowStep: [0,0,3] };
for (const bad of [{ columns: undefined }, { columns: 0 }, { rows: 500 }, { step: [1] }, { radius: 2 }]) {
  const err = await designer.tool('layout', { ...grid, ...bad });
  check('invalid layout refused without joining', err.isError && !err.agent, err);
}
const placed = await designer.tool('layout', grid);
designer.id = placed.agent;
check('direct layout joins once and reports actual children', placed.agent && placed.result?.count === 6 && placed.result?.last === 'Slot05', placed);
const roster = (await A.tool('status')).agents.filter(x => x.name === grid.name);
check('direct edit keeps the requested role and no abandoned agents', roster.length === 1 && roster[0].role === 'builder', roster);
const duplicate = await A.tool('layout', grid);
check('existing layout is never overwritten', /already exists/.test(duplicate.error), duplicate);
const attack = await B.run('Object.DestroyImmediate(GameObject.Find("Crew grid test/Slot05"));');
check('another client cannot delete layout children', /Conflict/.test(attack.error), attack);
const geometry = await designer.run('return GameObject.Find("Crew grid test/Slot05").transform.localPosition == new Vector3(4,0,3);');
check('layout is row-major and survived conflict', geometry.result === true, geometry);
if (placed.agent) await designer.run('Object.DestroyImmediate(GameObject.Find("Crew grid test"));');
await designer.close();

let r = await A.run(`
  var root = new GameObject("Crew test"); root.transform.position = new Vector3(0, 50, 0);
  foreach (var n in new[] {"One", "Two", "Three"}) { var g = GameObject.CreatePrimitive(PrimitiveType.Cube); g.name = n; g.transform.SetParent(root.transform, false); g.AddComponent<Light>().intensity = 1; }
  new GameObject("Part").transform.SetParent(root.transform.Find("One"), false);
  return "made";`);
check('an agent can build objects', r.result === 'made' && r.changes.length === 1, r);
r = await B.run(`new GameObject("Guest").transform.SetParent(GameObject.Find("Crew test").transform); return 1;`);
check('others can add under a shared parent', r.result === 1, r);
r = await B.run(`${F('Guest')}.transform.localPosition = Vector3.up; return 1;`);
check('and go on editing what they added', r.result === 1, r);
r = await B.run(`${F('Three')}.transform.localPosition = Vector3.up; return 1;`);
check('but not the rest of it', /Conflict/.test(r.error ?? ''), r);
await A.tool('release');
check('claims', (await A.tool('claim', { targets: ['Crew test/One'] })).claimed.length === 1);
check('a claim someone else holds is refused', (await B.tool('claim', { targets: ['Crew test/One'] })).refused.length === 1);

const state = async () => (await A.run(`var o = ${F('One')}; return o == null ? "gone" : o.transform.parent.name + o.transform.localPosition + o.transform.localEulerAngles + o.GetComponent<Light>().intensity + o.activeSelf + o.transform.childCount + o.GetComponents<Component>().Length + o.transform.parent.position + Crew.CrewIds.CrewId(o.GetComponent<Renderer>().sharedMaterial);`)).result;
const start = await state();
const blocked = async (name, code) => {
  const x = await B.run(code);
  const now = await state();
  check('blocked and put back: ' + name, /Conflict/.test(x.error ?? '') && !x.result && now === start, { x, now, start });
};
await blocked('move', `${F('One')}.transform.position += Vector3.up;`);
await blocked('component field', `${F('One')}.GetComponent<Light>().intensity = 9;`);
await blocked('hide', `${F('One')}.SetActive(false);`);
await blocked('move its parent', `GameObject.Find("Crew test").transform.position = Vector3.zero;`);
await blocked('add a child', `new GameObject("x").transform.SetParent(${F('One')}.transform);`);
await blocked('add a component', `${F('One')}.AddComponent<Rigidbody>();`);
await blocked('reparent', `${F('One')}.transform.SetParent(null);`);
await blocked('destroy', `Object.DestroyImmediate(${F('One')});`);
await blocked('destroy its parent', `Object.DestroyImmediate(GameObject.Find("Crew test"));`);
await blocked('take out a child of it', `${F('One/Part')}.transform.SetParent(null);`);
await blocked('destroy a child of it with Undo', `Undo.DestroyObjectImmediate(${F('One/Part')});`);
await blocked('destroy its parent with Undo', `Undo.DestroyObjectImmediate(GameObject.Find("Crew test"));`);
await blocked('put own object under it', `var g = new GameObject("x"); g.transform.SetParent(${F('One')}.transform); return "looks fine";`);
await B.run(`new GameObject("Loose").transform.SetParent(GameObject.Find("Crew test").transform);`);
await blocked('reparent own object under it', `${F('Loose')}.transform.SetParent(${F('One')}.transform);`);
await blocked('destroy with Undo', `Undo.DestroyObjectImmediate(${F('One')});`);
await blocked('destroy a component', `Object.DestroyImmediate(${F('One')}.GetComponent<Light>());`);
await blocked('swap its material', `${F('One')}.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Sprites/Default"));`);
await blocked('mixed run', `${F('Two')}.transform.position += Vector3.up; ${F('One')}.transform.position += Vector3.up;`);

r = await B.run(`return ${F('Two')}.transform.localPosition.ToString();`);
check('a mixed run left the rest alone too', r.result === '(0.00, 0.00, 0.00)', r);
r = await B.run(`${F('Two')}.transform.localPosition = Vector3.one; throw new Exception("oops");`);
const two = await B.run(`return ${F('Two')}.transform.localPosition.ToString();`);
check('code that throws leaves nothing behind', /oops.*line 1/.test(r.error) && two.result === '(0.00, 0.00, 0.00)', { r, two });
r = await B.run(`var m = new Material(Shader.Find("Sprites/Default")); m.name = "Crew red"; m.color = Color.red; ${F('Three')}.GetComponent<Renderer>().sharedMaterial = m;`);
check('swapping a material shows up', /MeshRenderer/.test(r.changes?.join()), r);
r = await B.run(`${F('Three')}.GetComponent<Renderer>().sharedMaterial.color = Color.green; throw new Exception("oops");`);
const red = await B.run(`return ${F('Three')}.GetComponent<Renderer>().sharedMaterial.color.ToString();`);
check('material edits are put back too', red.result === 'RGBA(1.000, 0.000, 0.000, 1.000)', { r, red });
r = await B.run(`${F('Three')}.GetComponent<Renderer>().sharedMaterial.color = Color.green;`);
check('editing a material shows up', /material Crew red/.test(r.changes?.join()), r);
r = await B.run('var x = 1;\nint y = "no";');
check('compile errors name the line', /line 2/.test(r.error), r);
r = await B.run(`${F('Three')}.transform.localPosition = new Vector3(2, 0, 0);`, 'moving Three');
check('own edits go through', r.changes?.length === 1, r);
let st = await A.tool('status');
check('editing claims automatically', st.claims.some((c) => c.what === 'Crew test/Three' && c.by === 'beta'), st);
check('agent edits are not blamed on the user', !st.claims.some((c) => c.by === 'you'), st);
r = await A.run('EditorApplication.isPlaying = true;');
check('Play Mode only through its tool', /play and stop tools/.test(r.error), r);

// The user's own edit: something selected, changed with Undo, from outside the bridge.
try {
  execFileSync('unity', ['command', 'script', 'eval', `var g = UnityEngine.GameObject.Find("Crew test/Two"); UnityEditor.Selection.activeGameObject = g; UnityEditor.Undo.RecordObject(g.transform, "Move"); g.transform.localPosition = new UnityEngine.Vector3(0, 0, 3); UnityEditor.Undo.FlushUndoRecordObjects(); return 1;`, '--project-path', project], { stdio: 'pipe', shell: false });
  await new Promise((s) => setTimeout(s, 1500));
  st = await A.tool('status');
  check("the user's edit locks the object", st.claims.some((c) => c.what === 'Crew test/Two' && c.by === 'you'), st);
  r = await A.run(`${F('Two')}.transform.localPosition = Vector3.zero;`);
  const at = await A.run(`return ${F('Two')}.transform.localPosition.z;`);
  check('agents cannot move what the user placed', /Conflict.*the user placed/.test(r.error ?? '') && at.result === 3, { r, at });
  r = await A.run(`${F('One')}.transform.localPosition = Vector3.up; Selection.activeGameObject = ${F('One')};`);
  await new Promise((s) => setTimeout(s, 800));
  st = await A.tool('status');
  check('an agent editing a selected object is still the agent', st.claims.some((c) => c.what === 'Crew test/One' && c.by === 'alpha'), st);
} catch (e) { check('simulate a user edit', false, String(e.stderr ?? e)); }

r = await A.tool('look', { target: 'Crew test/One' });
check('look returns a picture', (r.image ?? '').length > 5000, { len: r.image?.length, error: r.error });

// Files, compiling, domain reload.
const deferred = await A.tool('layout', {root: 'Crew reload test', columns: 2});
check('new layout gets an immediate claim', deferred.result?.count === 2, deferred);
const script = 'Assets/CrewTest/CrewProbe.cs';
r = await A.tool('edit_file', { path: script, content: 'public static class CrewProbe { public static int Value = 1; }\n' });
check('writes a script', r.wrote === script, r);
r = await B.tool('edit_file', { path: script, content: 'nope' });
check("someone else's script is refused", /Alpha is working on/.test(r.error), r);
r = await B.tool('edit_file', { path: '../escape.txt', content: 'x' });
check('paths outside the project are refused', r.isError, r);
let t = Date.now();
const during = B.run('return 5;');
const [ca, cb] = await Promise.all([A.tool('compile'), B.tool('compile')]);
console.log(`      compile took ${((Date.now() - t) / 1000).toFixed(1)} s`);
check('one compile serves both agents', ca.compiled && cb.compiled, { ca, cb });
check('a call around the reload still answers', (await during).result === 5, await during);
r = await A.run('return CrewProbe.Value;');
check('the new script works and ids survived the reload', r.result === 1, r);
st = await A.tool('status');
check('claims survived the reload', st.claims.some((c) => c.what === 'Crew test/One' && c.by === 'alpha'), st);
if (deferred.result?.count === 2) {
  const resolved = await A.run('var root = GameObject.Find("Crew reload test"); return Crew.State.Claims.Any(c => c.obj == Crew.CrewIds.CrewId(root) && c.agent == "alpha" && !string.IsNullOrEmpty(c.gid));');
  check('new layout has a global ID after reload', resolved.result === true, resolved);
  const competing = await B.run('GameObject.Find("Crew reload test/Item00").transform.localPosition = Vector3.up;');
  check('another client still cannot move its children', /Conflict/.test(competing.error), competing);
  await A.run('Object.DestroyImmediate(GameObject.Find("Crew reload test"));');
}
await A.tool('edit_file', { path: script, old: 'Value = 1', new: 'Value = "bad"' });
r = await A.tool('compile');
check('script errors come back', r.compiled === false && /CS0029/.test(r.errors.join()), r);
await A.run(`AssetDatabase.DeleteAsset("Assets/CrewTest");`);
r = await A.tool('compile');
check('compiles again', r.compiled === true, r);

// Play Mode.
r = await A.tool('play');
check('enters Play Mode', r.playing, r);
r = await B.run(`return EditorApplication.isPlaying;`);
check('another agent works in the running game', r.result === true, r);
const ring = await B.tool('layout', { root: 'Crew ring test', columns: 4, radius: 3, kind: 'point' });
check('light ring created in play', ring.result?.count === 4, ring);
r = await A.tool('stop');
check('one agent cannot stop it under another', /is working in the running game/.test(r.error), r);
execFileSync('unity', ['command', 'script', 'eval', 'UnityEditor.EditorApplication.isPlaying = false; return 1;', '--project-path', project], { stdio: 'pipe' });
await new Promise((s) => setTimeout(s, 4000));

if (ring.result?.count === 4) {
  const kept = await B.run('var t = GameObject.Find("Crew ring test/Item01").transform; return t.GetComponent<Light>().type == LightType.Point && Vector3.Distance(t.localPosition, Vector3.forward*3) < .001f;');
  check('light ring and transforms survived stop', kept.result === true, kept);
  await B.run('Object.DestroyImmediate(GameObject.Find("Crew ring test"));');
}

// Everyone at once.
const crowd = await Promise.all([...Array(4)].map(async (_, i) => { const c = new Client(); await c.join('Crowd ' + (i + 1)); await c.run(`var g = new GameObject("Crowd ${i}"); g.transform.SetParent(GameObject.Find("Crew test").transform);`); return c; }));
const times = [];
await Promise.all(crowd.map(async (c, i) => {
  for (let k = 1; k <= 12; k++) { const s = Date.now(); const x = await c.run(`${F('Crowd ' + i)}.transform.localPosition = Vector3.right * ${k};`, 'step ' + k); times.push(Date.now() - s); if (x.isError) check('crowd', false, x); }
}));
times.sort((a, b) => a - b);
r = await A.run(`return Enumerable.Range(0, 4).Select(i => GameObject.Find("Crew test/Crowd " + i).transform.localPosition.x).ToArray();`);
check('four agents at once, every edit kept', JSON.stringify(r.result) === '[12.0,12.0,12.0,12.0]' || JSON.stringify(r.result) === '[12,12,12,12]', r);
console.log(`      48 edits from 4 agents: median ${times[24]} ms, worst ${times[47]} ms`);

// Dropped for being quiet, then heard from again.
execFileSync('unity', ['command', 'script', 'eval', `Crew.State.Find("beta").seen = 0; return 1;`, '--project-path', project], { stdio: 'pipe' });
// Looked at often, because the server's once-a-minute ping brings the agent back.
for (let i = 0; i < 40; i++) { st = await A.tool('status'); if (!st.agents.some((a) => a.id === 'beta')) break; await new Promise((s) => setTimeout(s, 100)); }
check('a quiet agent is dropped', !st.agents.some((a) => a.id === 'beta'), st);
r = await B.run('return 7;');
check('and comes back when it calls', r.result === 7, r);

await Promise.all(crowd.map((c) => c.close()));
await B.tool('leave');
// Unity 6 can leave a non-public destruction guard (64) on URP light data after Play Mode. Clear it only on these test fixtures.
const cleanup = evalOut(execFileSync('unity', ['command', 'script', 'eval',
  'var s = UnityEngine.SceneManagement.SceneManager.GetActiveScene(); var names = new[]{"Crew test","Crew grid test","Crew ring test","Crew reload test"}; foreach(var g in s.GetRootGameObjects().Where(g => names.Contains(g.name))) { foreach(var c in g.GetComponentsInChildren<UnityEngine.Component>(true)) if(c && (int)c.hideFlags == 64 && c.GetType().Name == "UniversalAdditionalLightData") c.hideFlags = UnityEngine.HideFlags.None; UnityEngine.Object.DestroyImmediate(g); } return !s.GetRootGameObjects().Any(g => names.Contains(g.name));',
  '--project-path', project, '--result-only'], { encoding: 'utf8' }));
check('test objects were removed', cleanup.result === true, cleanup);
st = await A.tool('status');
check('closing a client takes it off the list', !st.agents.some((a) => /^(beta|crowd)/.test(a.id)), st);
await A.close(); await B.close();
console.log(failures ? `\n${failures} failed` : '\nall passed');
process.exit(failures ? 1 : 0);
