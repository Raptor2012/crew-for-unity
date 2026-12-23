// Checks the package is fit to publish. Needs no Unity.
import { execFileSync, spawn } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import assert from 'node:assert';
import { fileURLToPath } from 'node:url';

const root = path.join(path.dirname(fileURLToPath(import.meta.url)), '..');
const pkg = JSON.parse(fs.readFileSync(path.join(root, 'package/package.json'), 'utf8'));
const server = path.join(root, 'package/Server~/crew.mjs');

// One version everywhere.
assert.match(fs.readFileSync(server, 'utf8'), new RegExp(`VERSION = '${pkg.version}'`), 'server version');
assert.match(fs.readFileSync(path.join(root, 'package/CHANGELOG.md'), 'utf8'), new RegExp(`## ${pkg.version}`), 'changelog entry');
const json = (file) => JSON.parse(fs.readFileSync(path.join(root, file), 'utf8'));
const plugin = 'plugins/crew-for-unity/';
for (const file of ['mcpb/manifest.json', 'server.json', plugin + '.claude-plugin/plugin.json', plugin + '.codex-plugin/plugin.json']) assert.equal(json(file).version, pkg.version, 'version in ' + file);
const skill = fs.readFileSync(path.join(root, plugin, 'skills/unity-multi-agent/SKILL.md'), 'utf8');
assert(skill.includes(`crew-for-unity.git?path=package#v${pkg.version}"`), 'version in the skill');
assert(/^---\r?\nname: unity-multi-agent\r?\ndescription: .{1,1024}\r?\n---/.test(skill), 'skill frontmatter');
assert(json('server.json').packages[0].identifier.endsWith(`/v${pkg.version}/crew-for-unity-mcp-${pkg.version}.mcpb`), 'bundle address');
assert(json('server.json').description.length <= 100, 'registry description');
for (const file of ['.claude-plugin/marketplace.json', '.agents/plugins/marketplace.json']) assert.equal(json(file).plugins[0].name, json(plugin + '.claude-plugin/plugin.json').name, file);

// Unity needs a .meta beside every file it imports, and ignores files without one in an installed package.
const seen = new Set();
(function walk(dir) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    if (e.name.endsWith('~') || e.name.startsWith('.')) continue;
    const p = path.join(dir, e.name);
    if (e.name.endsWith('.meta')) {
      assert(fs.existsSync(p.slice(0, -5)), 'stray ' + p);
      const guid = /guid: (\w{32})/.exec(fs.readFileSync(p, 'utf8'))[1];
      assert(!seen.has(guid), 'duplicate guid in ' + p); seen.add(guid);
    } else assert(fs.existsSync(p + '.meta'), 'no .meta for ' + p);
    if (e.isDirectory()) walk(p);
  }
})(path.join(root, 'package'));

// The tarball holds what it should.
const list = JSON.parse(execFileSync('npm', ['pack', '--dry-run', '--json', './package'], { cwd: root, shell: true, stdio: ['ignore', 'pipe', 'ignore'] }))[0].files.map((f) => f.path);
for (const f of ['Server~/crew.mjs', 'Editor/CrewBridge.cs', 'Editor/CrewBridge.cs.meta', 'LICENSE.md', 'README.md', 'CHANGELOG.md']) assert(list.includes(f), f + ' is missing from the tarball');

// The server answers MCP, and explains itself when there is no Unity project.
const empty = fs.mkdtempSync(path.join(os.tmpdir(), 'crew-'));
const p = spawn(process.execPath, [server], { cwd: empty });
let out = '';
p.stdout.on('data', (d) => { out += d; });
p.stdin.write(['initialize', 'tools/list', 'tools/call'].map((method, i) => JSON.stringify({ jsonrpc: '2.0', id: i + 1, method, params: { name: 'status' } })).join('\n') + '\n');
await new Promise((r) => setTimeout(r, 1500));
p.stdin.end();
const replies = Object.fromEntries(out.trim().split('\n').map((l) => JSON.parse(l)).map((m) => [m.id, m.result]));
assert.equal(replies[1].serverInfo.version, pkg.version);
assert.equal(replies[2].tools.length, 14);
for (const name of ['layout','run','build']) {
  const schema = replies[2].tools.find(t => t.name === name).inputSchema;
  assert(schema.properties.agent && schema.properties.name && schema.properties.role);
  assert(!schema.required.includes('agent'));
}
assert.deepEqual(replies[2].tools.find(t => t.name === 'report').inputSchema.required, ['agent','phase','overview']);
assert.deepEqual(replies[2].tools.find(t => t.name === 'layout').inputSchema.required, ['root','columns']);
const guidance = replies[1].instructions + ' ' + replies[2].tools.find(t => t.name === 'build').description;
assert.match(guidance, /inspect the game camera image/i);
assert.doesNotMatch(guidance, /without checking again|stop when it comes back clean/i);
assert(replies[3].isError && /No Unity project/.test(replies[3].content[0].text), 'helpful error');
console.log(`Crew ${pkg.version} is fit to publish.`);
