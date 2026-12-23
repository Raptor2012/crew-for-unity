<h1><img src="docs/brand/banner.png" alt="Crew for Unity. See every agent."></h1>

[![M8ven Score](https://m8ven.ai/badge/mcp/raptor2012-crew-for-unity-wunekm?v=2aef1628707ec98dde84c89a8544cd4f)](https://m8ven.ai/mcp/raptor2012-crew-for-unity-wunekm?s=readme)

**Crew is a Unity MCP server for running several AI agents in one Unity Editor at once.** It puts each agent's name on what it is editing, stops agents overwriting each other, and shows what each one is doing. Press Play and they keep working in the running game. Press Stop, and what they built stays.

**Works with any AI agent** that speaks [MCP](https://modelcontextprotocol.io). Claude Code, Codex, Antigravity and Unity AI connect in one click. Use one, or mix several in the same Editor.

https://github.com/user-attachments/assets/dda11d53-19c9-453a-a787-af8016ea01e0

*One prompt, four agents, one Editor. The jump ramp was asked for while the game ran, and it was still there after Stop.*

[The film in 2K](https://github.com/Raptor2012/crew-for-unity/releases/download/v0.4.0/crew-for-unity.mp4) · [How it was made, and the benchmark](docs/benchmark.md)

**23% less time.** A lead and four agents built the same car with Crew and with Unity's own MCP server, three times each. Crew averaged 212 seconds against 277, and was faster every time. Its agents run C# in memory inside the Editor, and one call returns the camera view.

The Unity footage in the film is real and sped up. The agents built from a written design brief, and the prompt box is drawn. [Details](docs/benchmark.md#the-film).

## When to use it

- You want several agents or subagents to build one scene at the same time.
- You have more than one agent app open on the same Unity project, such as Claude Code and Codex.
- You want agents to change the game while you play it, and to keep the result.

For one agent with a large set of ready-made tools, for builds and profiling, or for Unity versions before Unity 6, another tool may suit you better. [How Crew compares](docs/comparison.md) covers CoplayDev, AnkleBreaker, IvanMurzak, Unity's own CLI, WorktreeBroker and separate worktrees.

## Install

You need Unity 6 (6000.0 or newer), [Node.js](https://nodejs.org) 18 or newer, and an AI agent.

1. In Unity, **Window > Package Manager > + > Install package from git URL**:

   ```
   https://github.com/Raptor2012/crew-for-unity.git?path=package
   ```

2. Open **Window > Crew** and connect the apps you use. Each button adds Crew to that app's settings for this project:

   | App | File |
   | --- | --- |
   | Claude Code | `.mcp.json` |
   | Codex | `.codex/config.toml` |
   | Antigravity | `.agents/mcp_config.json` |
   | Unity AI | `UserSettings/mcp.json` |

3. Open the Unity project folder in your agent app, not a folder above or inside. Trust the project or allow the `crew` server if it asks. Press Play in Unity, then ask:

   > Use crew. Make it a warm sunset with light fog.

4. Optional: press **Add Crew to AGENTS.md and CLAUDE.md**. It adds a short section to both files, so agents that open the project later know to use Crew.

If your app can start subagents, ask it to split up the work. You can also open separate agent sessions in the same project. Each agent joins Crew under its own job title.

> Use crew. Start three subagents, Layout, Lighting and Props, and build a small cafe at the origin.

### Plugin for Claude Code and Codex

The plugin holds one skill. It teaches your agent to set Crew up, split work between subagents and avoid clashes. It doesn't install anything by itself, and you still need the Unity package above.

```sh
claude plugin marketplace add Raptor2012/crew-for-unity
claude plugin install crew-for-unity@crew
```

```sh
codex plugin marketplace add Raptor2012/crew-for-unity
codex plugin add crew-for-unity@crew
```

### Unity AI

The button shows up once the `com.unity.ai.assistant` package is in the project. It opens **Project Settings > AI > Assistant MCP Extensions**: set **Tool Call Timeout** to 300 and press **Refresh File and Servers**. Then ask Unity AI to use Crew, because what it changes with its own built-in tools isn't coordinated with the others.

### Any other agent

Press **Copy config for any other agent** and paste it into that agent's MCP settings. Agents without MCP can use a shell: `node Library/Crew/crew.mjs help`.

## Working in a running game

Press Play once and leave it running. You and every agent can keep changing the game while you play it: move, add and delete things, light the scene, tune values, and write new scripts, which start working at once without a reload.

When you stop, Crew keeps what you and the agents changed and drops what the game moved by itself. It is one Undo step. To drop everything instead, press **Don't keep** in **Window > Crew** before you stop.

Your changes also survive the game restarting a level or loading another one. Changes to scripts the game was already using wait until you stop.

## Watch an agent test the game

When an agent starts the game and plays it to test something, the Game view and **Window > Crew** show the test as it happens:

- who is testing, what for, and how long it has run
- the sticks and buttons it presses, if it plays through a virtual gamepad or keyboard in the Input System
- what it runs, what the game logs, and any errors

Agents can add more from their test code. Crew tells them how.

```csharp
Crew.Playtest.Step("Fight 2: sell every hit", 0.4f);
Crew.Playtest.Show("health", hp);
Crew.Playtest.Check("the goon falls", goon.IsDown);
```

The result stays in **Window > Crew** after Stop. The panel in the Game view goes away with **Agents in Game view**. Crew can't see a test that runs in a second, hidden copy of Unity.

## Short edits

Give each agent a job title such as Level Designer, Gameplay Engineer or Lighting Artist. When it already knows what to change, it can send `layout`, `run` or `build` with a `name` and optional `role` in the first call. Use `join` for the scene overview and script context.

For example, run this in the project folder to place a grid of empty spawn markers in the active scene.

```sh
node Library/Crew/crew.mjs layout "name=Level Designer" role=builder root=Spawns prefix=Slot columns=8 rows=6 "step=[2,0,0]" "rowStep=[0,0,3]"
```

MCP keeps the agent connected and returns an `agent` ID for follow-up calls. A CLI edit with `name` disconnects automatically. To hold claims across CLI commands, use `join`, pass the returned `agent` ID and call `leave` when finished.

A layout creates a new root with up to 1,024 children in row order. Choose `kind` from `empty`, `point` (light), `cube`, `sphere`, `cylinder`, `capsule`, `plane` or `quad`. Set `origin` for the root and `rotation` and `scale` for the children. Give one row a positive `radius` for an XZ ring. In Edit Mode, each layout has its own Undo step. In Play Mode it uses the same persistence checks as scripted changes.

## What you see

- In both Edit Mode and Play Mode, Scene and Game views show who is editing each object. Objects without a renderer get a marker at their pivot in Game view. Toggle **Agents in Game view** to hide Game view overlays.
- Expand an agent card to read its last 12 public updates and jump to claimed objects. **Recent activity** shows three entries until you choose **Show all**.
- Agent apps can call `report` with an agent ID, a phase (`thinking`, `working`, or `done`), a short `overview` and an optional `response`. Thinking is an explicit status. Crew only displays the updates shared by the agent. Send follow-up requests in the same agent app.
- **Toolbar:** a face for each agent, bright while it edits. On Unity 6.3 and newer it's a count of agents instead, which you turn on by right-clicking the toolbar.
- **Hierarchy and Project:** a stripe and badge on what each agent holds.
- **Inspector:** who holds the selected object.
- **Crew window:** everyone here, and everything they have done.

Each kind of agent has its own character and color: builder, coder, lighting, painter, interface, effects, sound and lead. An agent picks one when it joins, or Crew picks from what it says it's doing.

## How agents stay out of each other's way

- Changing something holds it for that agent until 90 seconds after its last edit. Agents started from the same app can share. `claim` holds it until released.
- Every scripted run is compared with the scene before it. If it touched something another agent holds, or threw an error, all its scene and material changes are put back and the agent is told why.
- Anything you change by hand while agents are connected is locked against them until you press **Unlock**.
- Auto Refresh is off while agents are connected. `compile` waits for agents that are mid-edit, then imports and compiles once for everyone. Switching back to the Unity window triggers it too.

Agents run C# through Unity's own compiler, in memory, so ordinary edits never trigger a script reload. [Timings](docs/benchmark.md).

## Tools agents get

| Tool | What it does |
| --- | --- |
| `join`, `leave` | Arrive under a name, and go |
| `status` | Who is here and what they hold |
| `report` | Post an update to the agent's card |
| `layout` | Place a line, grid or ring under a new root |
| `run` | Run C# in the Editor |
| `build` | Several scripts and runs in one call, so there are fewer turns |
| `claim`, `release` | Reserve objects or files, and give them back |
| `edit_file` | Create or edit a script or text file |
| `compile` | Import and compile, once for everyone |
| `look` | See the scene from its own camera |
| `play`, `stop` | Enter and leave Play Mode. `play` takes a `goal` when the agent is testing |

## Safety

Agents run any C# they like in your Editor, with your permissions, so only connect agents you trust and keep the project in version control. Crew listens on your own machine only, and every request needs a token that changes each time the Editor starts.

## Limits

- Putting changes back covers open scenes and the materials in them. Changes to prefabs, meshes and other assets are recorded but not undone.
- Agents that edit Unity some other way, such as another MCP server or Unity AI's own tools, aren't seen.
- In a running game, changes to objects the game itself spawned aren't kept.
- Your edits are noticed when the object you change is selected. Asset edits you make aren't locked yet.
- No undo per agent. Ctrl+Z is Unity's own, and can undo an agent's work.
- Tested on Windows with Unity 6000.0.59f2, in URP and HDRP, and more lightly on 6000.3.14f1. The Unity package is untested on macOS and Linux. The server that agents run is checked on Windows, macOS and Linux on every change. If you try the package there, [say how it went](https://github.com/Raptor2012/crew-for-unity/issues).

## Develop

See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE.md). Crew is not affiliated with Unity Technologies, or with the makers of the AI apps named here.
