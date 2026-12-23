// Levels, restarts and the person's own edits in a running game:  node test/levels.test.mjs <unity project>
// Makes two throwaway scenes in Assets/CrewLevels, and leaves the Editor on a new empty scene.
import { spawn, execFileSync } from 'node:child_process';
import readline from 'node:readline';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const project = path.resolve(process.argv[2]);
const server = path.join(path.dirname(fileURLToPath(import.meta.url)), '..', 'package', 'Server~', 'crew.mjs');
let failures = 0;
const check = (name, ok, detail) => { if (!ok) failures++; console.log((ok ? 'ok    ' : 'FAIL  ') + name + (ok ? '' : '\n      ' + JSON.stringify(detail)?.slice(0, 1200))); };
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
// Types need their full names here.
const full = (code) => code.replace(/(?<![\w."])(EditorSceneManager|NewSceneSetup)\b/g, 'UnityEditor.SceneManagement.$1').replace(/(?<![\w."])(SceneManager|LoadSceneParameters|LoadSceneMode)\b/g, 'UnityEngine.SceneManagement.$1')
  .replace(/(?<![\w."])(AssetDatabase|Undo|Selection|EditorApplication)\b/g, 'UnityEditor.$1').replace(/(?<![\w."])(GameObject|PrimitiveType|Object|Vector3|Light|BoxCollider|RenderSettings|Color)\b(?! A| B)/g, 'UnityEngine.$1');
// `--result-only` prints {success, result} on older unity CLIs and the bare value on newer ones.
const evalOut = (out) => { const v = JSON.parse(out); return v !== null && typeof v === 'object' && 'result' in v ? v : { success: true, result: v }; };
const human = (code) => { try { const o = evalOut(execFileSync('unity', ['command', 'script', 'eval', full(code), '--project-path', project, '--result-only'], { encoding: 'utf8' })); if (!o.success) console.log('      ' + JSON.stringify(o)); return o.result; } catch (e) { console.log('      ' + e.stdout + e.stderr); } };

const p = spawn(process.execPath, [server, '--project', project], { stdio: ['pipe', 'pipe', 'inherit'] });
const pending = new Map(); let n = 0, id;
readline.createInterface({ input: p.stdout }).on('line', (l) => { const m = JSON.parse(l); pending.get(m.id)(m); });
const rpc = (method, params) => { const i = ++n; return new Promise((r) => { pending.set(i, r); p.stdin.write(JSON.stringify({ jsonrpc: '2.0', id: i, method, params }) + '\n'); }); };
const tool = async (name, args = {}) => { const m = await rpc('tools/call', { name, arguments: id ? { agent: id, ...args } : args }); const out = { isError: m.result.isError }; for (const c of m.result.content) try { Object.assign(out, JSON.parse(c.text)); } catch { out.error = c.text; } return out; };
const run = (code) => tool('run', { code, doing: 'testing' });
const S = async (code) => { const x = await run(`return ${code};`); if (x.error) console.log('      ' + x.error); return x.result; };
const F = (x) => `GameObject.Find("${x}")`;
const A = 'Assets/CrewLevels/A.unity', B = 'Assets/CrewLevels/B.unity';
const load = async (scene) => { human(`EditorSceneManager.LoadSceneInPlayMode("${scene}", new LoadSceneParameters(LoadSceneMode.Single)); return 1;`); await sleep(1500); };

human(`if (!AssetDatabase.IsValidFolder("Assets/CrewLevels")) AssetDatabase.CreateFolder("Assets", "CrewLevels");
  foreach (var x in new[] { "B", "A" }) { EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects); var root = new GameObject("Level " + x);
  foreach (var y in new[] { "Box", "Junk", "Door", "Mine" }) { var g = GameObject.CreatePrimitive(PrimitiveType.Cube); g.name = y + " " + x; g.transform.SetParent(root.transform); }
  new GameObject("Keeper " + x); EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), "Assets/CrewLevels/" + x + ".unity"); } return 1;`);
await rpc('initialize', {}); id = (await tool('join', { name: 'Level' })).agent;
let r = await tool('play');
check('the game starts', r.playing, r);
await sleep(1500);
r = await run(`${F('Box A')}.transform.localPosition = new Vector3(5, 0, 0); Object.DestroyImmediate(${F('Junk A')}); RenderSettings.fog = true; RenderSettings.fogColor = Color.red; ${F('Door A')}.name = "Gate A";
  var g = GameObject.CreatePrimitive(PrimitiveType.Sphere); g.name = "New A"; g.transform.SetParent(${F('Level A')}.transform); g.GetComponent<Renderer>().sharedMaterial = new Material(g.GetComponent<Renderer>().sharedMaterial) { color = Color.yellow };
  var k = new GameObject("Kid"); k.transform.SetParent(g.transform);`);
check('changes level A', !r.error, r);
const isA = `${F('Box A')}.transform.localPosition.x == 5 && ${F('Junk A')} == null && ${F('Gate A')} != null && RenderSettings.fog && RenderSettings.fogColor == Color.red && GameObject.FindObjectsByType<Transform>(FindObjectsSortMode.None).Count(t => t.name == "New A") == 1 && ${F('New A/Kid')} != null && ${F('New A')}.GetComponent<Renderer>().sharedMaterial.color == Color.yellow`;
await load(A);
check('they are still there when the level restarts', await S(isA), await S('string.Join(",", GameObject.FindObjectsByType<Transform>(FindObjectsSortMode.None).Select(t => t.name)) + " fog " + RenderSettings.fog'));
r = await run(`${F('New A')}.transform.localPosition = new Vector3(0, 7, 0); ${F('Gate A')}.transform.localPosition = new Vector3(0, 0, 8); ${F('New A/Kid')}.AddComponent<Light>().intensity = 3;`);
check('and can be changed again', !r.error, r);
await load(A);
check('and restarted again', await S(isA + ` && ${F('New A')}.transform.localPosition.y == 7 && ${F('Gate A')}.transform.localPosition.z == 8 && ${F('New A/Kid')}.GetComponent<Light>().intensity == 3`));

// Something that outlives its level.
human(`Object.DontDestroyOnLoad(${F('Keeper A')}); return 1;`);
await load(B);
r = await run(`${F('Keeper A')}.transform.localPosition = new Vector3(0, 2, 0);`);
check('things that outlive their level can change', /Keeper/.test(r.changes?.join()), r);
r = await run(`${F('Door B')}.transform.localPosition = new Vector3(3, 0, 0); Object.DestroyImmediate(${F('Junk B')}); RenderSettings.fog = true; RenderSettings.fogColor = Color.blue; var g = new GameObject("New B"); g.transform.SetParent(${F('Level B')}.transform);`);
check('changes level B', !r.error, r);

// What the game makes itself.
human(`var g = new GameObject("Enemy"); new GameObject("Gun").transform.SetParent(g.transform); return 1;`);
r = await run(`${F('Enemy')}.transform.position = Vector3.one; new GameObject("Hat").transform.SetParent(${F('Enemy')}.transform);`);
check('says so when a change cannot be kept', /Enemy/.test(r.note) && /Hat/.test(r.note) && /prefab/.test(r.note), r);
human(`${F('Enemy')}.transform.position = Vector3.zero; return 1;`);
r = await run(`${F('Box B')}.transform.localScale = Vector3.one * 2;`);
check('and not otherwise', /stays in the scene when it stops\.$/.test(r.note), r);

// By hand.
human(`var g = ${F('Mine B')}; Selection.activeGameObject = g; return 1;`);
await sleep(800);
human(`var g = ${F('Mine B')}; Undo.AddComponent<Light>(g).range = 44; Undo.DestroyObjectImmediate(g.GetComponent<BoxCollider>()); Undo.SetTransformParent(g.transform, ${F('Box B')}.transform, "Move"); return 1;`);
await sleep(800);
await load(A);
human(`EditorApplication.isPlaying = false; return 1;`);
await sleep(5000);
check('it stopped', await S('!EditorApplication.isPlaying'));
check('kept: level A', await S(isA + ` && ${F('New A')}.transform.localPosition.y == 7`));
check('kept: what outlived it', await S(`${F('Keeper A')}.transform.localPosition.y == 2`));
check('level B is open too', await S(`SceneManager.GetSceneByPath("${B}").isLoaded && SceneManager.GetSceneByPath("${B}").isDirty && SceneManager.GetActiveScene().path == "${A}"`));
check('kept: level B', await S(`${F('Door B')}.transform.localPosition.x == 3 && ${F('Junk B')} == null && ${F('New B')}.scene.path == "${B}" && ${F('Box B')}.transform.localScale.x == 2`));
check('kept: both fogs', await S('RenderSettings.fogColor == Color.red'));
check('gone: what the game made', await S(`${F('Enemy')} == null && ${F('Hat')} == null`));
check('kept: pieces added, taken off and moved by hand', await S(`${F('Box B/Mine B')}.GetComponent<Light>().range == 44 && ${F('Box B/Mine B')}.GetComponent<BoxCollider>() == null`), await S(`string.Join(",", GameObject.FindObjectsByType<Transform>(FindObjectsSortMode.None).Where(t => t.name == "Mine B").Select(t => State(t)))`.replace('State(t)', 't.parent + " " + string.Join("/", t.GetComponents<Component>().Select(c => c.GetType().Name))')));
check('the blue one too', human(`SceneManager.SetActiveScene(SceneManager.GetSceneByPath("${B}")); return RenderSettings.fogColor == Color.blue;`));

await tool('leave');
human('EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects); AssetDatabase.DeleteAsset("Assets/CrewLevels"); Crew.State.ReleaseAll("you"); return 1;');
p.stdin.end();
console.log(failures ? `\n${failures} failed` : '\nall passed');
process.exit(failures ? 1 : 0);
