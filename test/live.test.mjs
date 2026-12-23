// Working in a running game, against an open Editor:  node test/live.test.mjs <unity project>
// Works on throwaway objects under "Crew live" and never saves the scene.
import { spawn, execFileSync } from 'node:child_process';
import fs from 'node:fs';
import readline from 'node:readline';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const project = path.resolve(process.argv[2]);
const server = path.join(path.dirname(fileURLToPath(import.meta.url)), '..', 'package', 'Server~', 'crew.mjs');
let failures = 0;
const check = (name, ok, detail) => { if (!ok) failures++; console.log((ok ? 'ok    ' : 'FAIL  ') + name + (ok ? '' : '\n      ' + JSON.stringify(detail)?.slice(0, 1200))); };
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const human = (code) => execFileSync('unity', ['command', 'script', 'eval', code, '--project-path', project], { stdio: 'pipe' });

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

const F = (n) => `GameObject.Find("Crew live/${n}")`;
const A = new Client(), B = new Client();
await A.join('Alpha'); await B.join('Beta');
const SCRIPT = 'Assets/CrewLiveProbe.cs', OLD = 'Assets/CrewOldProbe.cs';
await A.tool('edit_file', { path: OLD, content: 'public static class CrewOldProbe { public static int Value = 1; }\n' });
await A.tool('compile');
let r = await A.run(`
  var old = GameObject.Find("Crew live"); if (old) Object.DestroyImmediate(old);
  RenderSettings.fog = false; Physics.gravity = new Vector3(0, -9.81f, 0);
  var root = new GameObject("Crew live"); root.transform.position = new Vector3(0, 80, 0);
  foreach (var n in new[] {"One", "Two", "Three", "Four", "Five", "Faller", "Yours"}) { var g = GameObject.CreatePrimitive(PrimitiveType.Cube); g.name = n; g.transform.SetParent(root.transform, false); g.AddComponent<Light>().intensity = 1; }
  ${F('Faller')}.AddComponent<Rigidbody>();
  ${F('Five')}.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Sprites/Default")) { name = "Crew five" };
  var canvas = new GameObject("Canvas", typeof(Canvas)); canvas.transform.SetParent(root.transform, false);
  new GameObject("Panel", typeof(RectTransform)).transform.SetParent(canvas.transform, false);
  return 1;`);
check('a scene to play in', r.result === 1, r);
await A.tool('release');

let t = Date.now();
r = await A.tool('play');
check('the game starts', r.playing, r);
r = await B.run('return EditorApplication.isPlaying;');
console.log(`      first edit from the other agent ${((Date.now() - t) / 1000).toFixed(1)} s after pressing Play`);
check("another agent doesn't have to wait for it to stop", r.result === true, r);
const f0 = (await A.run('return Time.frameCount;')).result; t = Date.now();
await sleep(3000);
const f1 = (await A.run('return Time.frameCount;')).result;
console.log(`      the game runs at ${Math.round((f1 - f0) / ((Date.now() - t) / 1000))} frames a second in the background`);

// Two agents change it at the same time, every which way.
const [a1, b1] = await Promise.all([
  A.run(`${F('One')}.GetComponent<Light>().color = Color.red; ${F('One')}.transform.localScale = Vector3.one * 2;`),
  B.run(`${F('Two')}.transform.localPosition = new Vector3(4, 0, 0); ${F('Two')}.GetComponent<Light>().intensity = 7;`)]);
check('two agents edit the running game at once', !a1.error && !b1.error && /stays in the scene/.test(a1.note), { a1, b1 });
await A.run(`${F('One')}.transform.localPosition = new Vector3(0, 0, 5);`);
for (const c of ['Color.blue', 'Color.green']) await A.run(`${F('One')}.GetComponent<Light>().color = ${c};`);
r = await B.run(`${F('One')}.transform.localPosition = Vector3.zero;`);
check('agents still stay off each other', /Conflict/.test(r.error ?? ''), r);
r = await A.run(`return ${F('One')}.transform.localPosition.z;`);
check('and the game is put back', r.result === 5, r);
r = await A.run(`${F('One')}.transform.localPosition = Vector3.zero; throw new Exception("oops");`);
check('code that throws is put back too', /oops/.test(r.error) && (await A.run(`return ${F('One')}.transform.localPosition.z;`)).result === 5, r);

r = await B.run(`Object.DestroyImmediate(${F('Three')}.GetComponent<Light>()); ${F('Three')}.AddComponent<BoxCollider>().size = Vector3.one * 3; ${F('Three')}.name = "Renamed";`);
check('components come and go', !r.error, r);
await B.run(`${F('Faller')}.GetComponent<Light>().range = 33; ${F('Faller')}.GetComponent<Rigidbody>().linearDamping = 4;`);
await B.run(`${F('Five')}.GetComponent<Renderer>().sharedMaterial.color = Color.magenta;`);
await B.run(`var p = (RectTransform)${F('Canvas/Panel')}.transform; p.sizeDelta = new Vector2(321, 45);`);
r = await A.run(`
  var made = new GameObject("Made"); made.transform.SetParent(GameObject.Find("Crew live").transform, false); made.transform.localPosition = new Vector3(0, 3, 0);
  var m = new Mesh { name = "Crew tri", vertices = new[] { Vector3.zero, Vector3.up, Vector3.right }, triangles = new[] { 0, 1, 2 } };
  made.AddComponent<MeshFilter>().sharedMesh = m; made.AddComponent<MeshRenderer>().sharedMaterial = new Material(Shader.Find("Sprites/Default")) { name = "Crew made", color = Color.yellow };
  var lamp = GameObject.CreatePrimitive(PrimitiveType.Sphere); lamp.name = "Lamp"; lamp.transform.SetParent(GameObject.Find("Crew live").transform, false); var glow = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")); glow.EnableKeyword("_EMISSION"); glow.SetColor("_EmissionColor", Color.red * 3); lamp.GetComponent<Renderer>().sharedMaterial = glow;
  var kid = new GameObject("Kid"); kid.transform.SetParent(made.transform, false); kid.transform.localPosition = Vector3.one;
  var joint = made.AddComponent<FixedJoint>(); joint.connectedBody = ${F('Faller')}.GetComponent<Rigidbody>();
  made.GetComponent<Rigidbody>().isKinematic = true;
  return 1;`);
check('new things appear', r.result === 1 && !r.error, r);
await A.run(`${F('Made')}.transform.localPosition = new Vector3(0, 4, 0);`);
await B.run(`${F('Four')}.transform.SetParent(${F('Made')}.transform, false); Object.DestroyImmediate(${F('Yours')}.GetComponent<Light>());`);
await B.run(`Object.DestroyImmediate(GameObject.Find("Crew live/Canvas").GetComponent<Canvas>());`);
await B.run(`var g = new GameObject("Brief"); g.transform.SetParent(GameObject.Find("Crew live").transform);`);
await B.run(`Object.DestroyImmediate(${F('Brief')});`);

// What no object in the scene holds.
const sky = (await A.run('return RenderSettings.fog + " " + Physics.gravity.y + " " + RenderSettings.ambientIntensity;')).result;
r = await B.run('RenderSettings.fog = !RenderSettings.fog; Physics.gravity = Vector3.zero; throw new Exception("oops");');
r = await A.run('return RenderSettings.fog + " " + Physics.gravity.y + " " + RenderSettings.ambientIntensity;');
check('fog and gravity are put back too', r.result === sky, { sky, r });
r = await B.run('RenderSettings.fog = true; RenderSettings.fogColor = new Color(1, .5f, 0); RenderSettings.fogDensity = .003f; Physics.gravity = new Vector3(0, -4, 0);');
check('fog and gravity can change', /fog/.test(r.changes?.join()) && /physics/.test(r.changes?.join()), r);
await A.run('RenderSettings.skybox = new Material(Shader.Find("Skybox/Panoramic")) { name = "Crew sky", mainTexture = new Texture2D(64, 32) };');
await B.run(`var g = new GameObject("Going"); g.transform.SetParent(GameObject.Find("Crew live").transform);`);
await B.run(`Object.Destroy(${F('Going')});`);
r = await A.run(`return ${F('Going')} == null;`);
check('Destroy works in the game', r.result === true, r);

// A brand-new script, in the running game.
t = Date.now();
r = await A.tool('edit_file', { path: SCRIPT, content: 'using UnityEngine;\npublic class CrewLiveProbe : MonoBehaviour { public int step = 1; public int total; void Update() { total += step; } }\n' });
console.log(`      a new script was running in the game after ${((Date.now() - t) / 1000).toFixed(2)} s`);
check('a new script is live without a reload', r.live?.[0] === 'CrewLiveProbe', r);
r = await A.run(`${F('Made')}.AddComponent<CrewLiveProbe>().step = 5;`);
check('and can be added', !r.error, r);
await sleep(500);
r = await A.run(`return ${F('Made')}.GetComponent<CrewLiveProbe>().total;`);
check('and runs', r.result > 0 && r.result % 5 === 0, r);
const before = r.result;
r = await A.tool('edit_file', { path: SCRIPT, old: 'total += step', new: 'total -= step' });
check('and can be changed', r.updated === 1, r);
await sleep(500);
r = await A.run(`return ${F('Made')}.GetComponent<CrewLiveProbe>().total;`);
check('picking up where it was', r.result < before + 100, { before, r });
r = await A.tool('edit_file', { path: SCRIPT, old: 'total -= step', new: 'total -= nonsense' });
check('a mistake leaves the game as it was', /CS0103/.test(r.error ?? ''), r);

// Every live build compiles all of the game's new scripts together, so put the mistake right first.
r = await A.tool('edit_file', { path: SCRIPT, old: 'total -= nonsense', new: 'total = 0; step = step' });
// Several steps in one call, including a script that uses the one after it, and a picture at the end.
const P1 = 'Assets/CrewBuildOne.cs', P2 = 'Assets/CrewBuildTwo.cs';
r = await A.tool('build', { steps: [{ file: P1, content: 'public static class CrewBuildOne { public static int Get() => CrewBuildTwo.Value; }\n' }, { file: P2, content: 'public static class CrewBuildTwo { public static int Value = 7; }\n' }, { run: 'return CrewBuildOne.Get();', doing: 'using both' }] });
check('a build of several steps', !r.error && r.did?.[2] === 'using both: 7' && r.playing && r.image, r);
r = await A.tool('build', { steps: [{ run: 'return 1;', doing: 'first' }, { run: 'return Nope;', doing: 'second' }, { run: 'return 3;', doing: 'third' }] });
check('a build stops where it fails', r.isError && /Step 2, second/.test(r.error) && r.did.length === 1, r);

// Two agents in one app may build on each other's things. One in another app still can't.
const { agent: helper } = await A.tool('join', { agent: undefined, name: 'Helper', task: 'test', role: 'lighting' });
await A.run(`var g = new GameObject("Shared"); g.transform.parent = GameObject.Find("Crew live").transform; return 1;`);
r = await A.tool('run', { agent: helper, doing: 'adding a light', code: `${F('Shared')}.AddComponent<Light>(); return 1;` });
check("an app's own agents don't block each other", !r.error, r);
r = await B.run(`${F('Shared')}.transform.localPosition = Vector3.one; return 1;`);
check("but other apps' still do", /Conflict/.test(r.error ?? ''), r);
await A.tool('run', { agent: helper, doing: 'tidying', code: `Object.Destroy(${F('Shared')}); return 1;` });
await A.tool('leave', { agent: helper });
r = await A.tool('edit_file', { path: OLD, old: 'Value = 1', new: 'Value = 2' });
check('a script the game already has waits', /until it stops/.test(r.note ?? ''), r);
t = Date.now();
r = await A.tool('compile');
check("asking to compile doesn't hang", Date.now() - t < 3000 && /when it stops/.test(r.note ?? ''), r);

// The person's own edits.
try {
  human(`var g = UnityEngine.GameObject.Find("Crew live/Yours"); UnityEditor.Selection.activeGameObject = g; UnityEditor.Undo.RecordObject(g.transform, "Move"); g.transform.localPosition = new UnityEngine.Vector3(0, 0, 9); UnityEditor.Undo.FlushUndoRecordObjects(); var r = g.GetComponent<UnityEngine.Renderer>(); UnityEditor.Undo.RecordObject(r, "x"); r.receiveShadows = false; UnityEditor.Undo.FlushUndoRecordObjects(); return 1;`);
  await sleep(1500);
  r = await A.run(`${F('Yours')}.transform.localPosition = Vector3.zero;`);
  check('agents keep off what the person moved', /the user placed/.test(r.error ?? ''), r);
} catch (e) { check('simulate a person', false, String(e.stderr ?? e)); }

// Not the agents' doing, so it goes when the game stops.
human(`UnityEngine.GameObject.Find("Crew live/Two").GetComponent<UnityEngine.Light>().range = 77; new UnityEngine.GameObject("Spawned").transform.SetParent(UnityEngine.GameObject.Find("Crew live").transform); return 1;`);

r = await B.tool('stop');
check("one agent can't stop the game under another", /Alpha( \d+)? is working/.test(r.error ?? ''), r);
await B.tool('leave'); B.id = null;
r = await A.tool('stop');
check('the last one can', r.playing === false, r);
await sleep(2500);
await B.join('Beta');
const S = async (code) => { const x = await A.run(`return ${code};`); if (x.error) console.log('      ' + x.error); return x.result; };
check('it stopped', await S('!EditorApplication.isPlaying'));
check('kept: colour, size and place', await S(`${F('One')}.GetComponent<Light>().color == Color.green && ${F('One')}.transform.localScale.x == 2 && ${F('One')}.transform.localPosition.z == 5`));
check("kept: the other agent's work", await S(`${F('Two')}.transform.localPosition.x == 4 && ${F('Two')}.GetComponent<Light>().intensity == 7`), await S(`${F('Two')}.transform.localPosition.ToString() + ${F('Two')}.GetComponent<Light>().intensity`));
check("not kept: what the game did", await S(`${F('Two')}.GetComponent<Light>().range == 10 && ${F('Spawned')} == null && ${F('Faller')}.transform.localPosition == Vector3.zero`), await S(`${F('Faller')}.transform.localPosition.ToString() + ${F('Two')}.GetComponent<Light>().range`));
check('kept: edits to something the game was moving', await S(`${F('Faller')}.GetComponent<Light>().range == 33 && Mathf.Approximately(${F('Faller')}.GetComponent<Rigidbody>().linearDamping, 4)`));
check('kept: components and names', await S(`${F('Three')} == null && ${F('Renamed')}.GetComponent<Light>() == null && ${F('Renamed')}.GetComponents<BoxCollider>().Any(c => c.size.x == 3)`), await S(`GameObject.Find("Crew live").transform.Cast<Transform>().Where(t => t.name == "Three" || t.name == "Renamed").Select(t => t.name + ": " + string.Join(",", t.GetComponents<Component>().Select(c => c.GetType().Name + (c is BoxCollider b ? b.size.x : 0)))).ToArray()`));
check('kept: a material', await S(`${F('Five')}.GetComponent<Renderer>().sharedMaterial.color == Color.magenta`), await S(`${F('Five')}.GetComponent<Renderer>().sharedMaterial?.name + ${F('Five')}.GetComponent<Renderer>().sharedMaterial.color`));
check('kept: layout', await S(`((RectTransform)GameObject.Find("Crew live/Canvas").transform.Find("Panel")).sizeDelta == new Vector2(321, 45)`));
check('kept: new things, with their mesh and material', await S(`${F('Made')}.transform.localPosition.y == 4 && ${F('Made')}.GetComponent<MeshFilter>().sharedMesh.vertexCount == 3 && ${F('Made')}.GetComponent<MeshRenderer>().sharedMaterial.color == Color.yellow && ${F('Made/Kid')}.transform.localPosition == Vector3.one`), await S(`${F('Made')}.transform.localPosition + " mesh " + ${F('Made')}.GetComponent<MeshFilter>().sharedMesh + " mat " + ${F('Made')}.GetComponent<MeshRenderer>().sharedMaterial + " joint " + ${F('Made')}.GetComponent<FixedJoint>()?.connectedBody`));
check('kept: links between things', await S(`${F('Made')}.GetComponent<FixedJoint>().connectedBody == ${F('Faller')}.GetComponent<Rigidbody>()`));
check('kept: where things belong', await S(`${F('Made/Four')} != null && ${F('Four')} == null`));
check('kept: the person\'s edits', await S(`${F('Yours')}.transform.localPosition.z == 9 && !${F('Yours')}.GetComponent<Renderer>().receiveShadows`), await S(`${F('Yours')}.transform.localPosition.ToString() + ${F('Yours')}.GetComponent<Renderer>().receiveShadows`));
check('gone: something made and removed', await S(`${F('Brief')} == null && ${F('Going')} == null`));
check('kept: fog, sky and gravity', await S('RenderSettings.fog && Mathf.Approximately(RenderSettings.fogDensity, .003f) && Physics.gravity.y == -4 && RenderSettings.skybox != null && RenderSettings.skybox.name == "Crew sky" && RenderSettings.skybox.mainTexture != null'), await S('RenderSettings.fog + " " + RenderSettings.fogDensity + " " + Physics.gravity + " " + RenderSettings.skybox'));
await A.run('Physics.gravity = new Vector3(0, -9.81f, 0);');
r = await A.tool('compile');
check('the scripts compile for real', r.compiled, r);
r = await A.run(`return ${F('Made')}.GetComponent<CrewLiveProbe>().step + CrewOldProbe.Value * 100;`);
check('kept: the new script, with its settings', r.result === 205, r);
check('kept: glow', await S(`${F('Lamp')}.GetComponent<Renderer>().sharedMaterial.IsKeywordEnabled("_EMISSION")`));

// And none of it comes back a second time.
await A.run(`${F('One')}.transform.localPosition = Vector3.zero;`);
await sleep(2600);
r = await B.tool('play');
await B.run(`GameObject.Find("Crew live/Two").transform.localPosition = new Vector3(6, 0, 0);`);
execFileSync('unity', ['command', 'script', 'eval', 'Crew.Live.Discard(); return 1;', '--project-path', project], { stdio: 'pipe' });
await A.tool('leave'); A.id = null;
await B.tool('stop');
await sleep(2500);
await A.join('Alpha');
check("\"don't keep\" throws it all away", await S(`${F('Two')}.transform.localPosition.x == 4 && ${F('One')}.transform.localPosition == Vector3.zero`));

await A.run(`AssetDatabase.DeleteAsset("${SCRIPT}"); AssetDatabase.DeleteAsset("${OLD}"); AssetDatabase.DeleteAsset("${P1}"); AssetDatabase.DeleteAsset("${P2}");`);
await B.tool('leave');
execFileSync('unity', ['command', 'script', 'eval', `Crew.State.ReleaseAll("you"); return 1;`, '--project-path', project], { stdio: 'pipe' });
await A.run(`Object.DestroyImmediate(GameObject.Find("Crew live"));`);
await A.tool('compile');
await A.close(); await B.close();
console.log(failures ? `\n${failures} failed` : '\nall passed');
process.exit(failures ? 1 : 0);
