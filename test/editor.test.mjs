// End-to-end test against an open Editor:  node test/editor.test.mjs <unity project>
// Works on throwaway objects under "Crew test" and never saves the scene.
import { spawn, execFileSync } from 'node:child_process';
import readline from 'node:readline';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const project = path.resolve(process.argv[2]);
const server = path.join(path.dirname(fileURLToPath(import.meta.url)), '..', 'package', 'Server~', 'crew.mjs');
let failures = 0;
const check = (name, ok, detail) => { if (!ok) failures++; console.log((ok ? 'ok    ' : 'FAIL  ') + name + (ok ? '' : '\n      ' + JSON.stringify(detail).slice(0, 900))); };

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

const F = (n) => `GameObject.Find("Crew test/${n}")`;
const A = new Client(), B = new Client();
await A.join('Alpha'); const jb = await B.join('Beta');
check('the second agent sees the first', jb.agents.some((a) => a.name === 'Alpha'), jb);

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

const state = async () => (await A.run(`var o = ${F('One')}; return o == null ? "gone" : o.transform.parent.name + o.transform.localPosition + o.transform.localEulerAngles + o.GetComponent<Light>().intensity + o.activeSelf + o.transform.childCount + o.GetComponents<Component>().Length + o.transform.parent.position + o.GetComponent<Renderer>().sharedMaterial.GetInstanceID();`)).result;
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
r = await A.tool('stop');
check('one agent cannot stop it under another', /is working in the running game/.test(r.error), r);
execFileSync('unity', ['command', 'script', 'eval', 'UnityEditor.EditorApplication.isPlaying = false; return 1;', '--project-path', project], { stdio: 'pipe' });
await new Promise((s) => setTimeout(s, 4000));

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
execFileSync('unity', ['command', 'script', 'eval', `Crew.State.ReleaseAll("you"); return 1;`, '--project-path', project], { stdio: 'pipe' });
await A.run(`Object.DestroyImmediate(GameObject.Find("Crew test"));`);
st = await A.tool('status');
check('closing a client takes it off the list', !st.agents.some((a) => /^(beta|crowd)/.test(a.id)), st);
await A.close(); await B.close();
console.log(failures ? `\n${failures} failed` : '\nall passed');
process.exit(failures ? 1 : 0);
