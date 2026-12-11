# Crew for Unity

**Build your Unity game while you play it.** Press Play, type what you want, and AI agents change the game as it runs. Press Stop, and it all stays.

Several agents can work in the same Editor at once. You see who is changing what, they stay off each other's work, and your own edits always win.

**Works with any AI agent** that speaks [MCP](https://modelcontextprotocol.io). Claude Code, Codex, Antigravity and Unity AI connect in one click. Use one, or mix several in the same Editor.

[![A car driving past a gas station at sunset, in the Game view of the Unity Editor](media/crew.jpg)](https://github.com/Raptor2012/crew-for-unity/releases/download/v0.3.1/crew.mp4)

*The sunset, trees, coins and gas station were all asked for while the car kept driving. [Watch the video](https://github.com/Raptor2012/crew-for-unity/releases/download/v0.3.1/crew.mp4) (56 seconds).*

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

3. With Claude Code or Codex installed and signed in, press Play, type this in the box at the top of **Window > Crew**, and press Enter:

   > Make it a warm sunset with light fog.

To work from the app instead, open the Unity project folder in it, not a folder above or inside. Trust the project or allow the `crew` server if it asks, and try:

> Use crew. Start three subagents, Layout, Lighting and Props, and build a small cafe at the origin.

### Unity AI

The button shows up once the `com.unity.ai.assistant` package is in the project. It opens **Project Settings > AI > Assistant MCP Extensions**: set **Tool Call Timeout** to 300 and press **Refresh File and Servers**. Then ask Unity AI to use Crew, because what it changes with its own built-in tools isn't coordinated with the others.

### Any other agent

Press **Copy config for any other agent** and paste it into that agent's MCP settings. Agents without MCP can use a shell: `node Library/Crew/crew.mjs help`.

## Working in a running game

Press Play once and leave it running. You and every agent can keep changing the game while you play it: move, add and delete things, light the scene, tune values, and write new scripts, which start working at once without a reload.

When you stop, Crew keeps what you and the agents changed and drops what the game moved by itself. It is one Undo step. To drop everything instead, press **Don't keep** in **Window > Crew** before you stop.

Your changes also survive the game restarting a level or loading another one. Changes to scripts the game was already using wait until you stop.

## Say what you want

Type what you want in the box at the top of **Window > Crew** (Ctrl+Shift+K, or Cmd+Shift+K on a Mac) and press Enter. Agents in other apps get the same thing as the `do` tool.

Most of the time an agent takes goes on taking turns: ask for something, wait, read the answer, ask again. Here the AI gets the scene up front, splits a big job between several writers, and each piece appears in Unity the moment it is written.

You can ask for several things at once. A quick change takes about 10 seconds and a small scene about half a minute. It needs Claude Code or Codex installed and signed in, uses that plan, and is about twice as fast with Claude Code.

### How fast

"Add 16 spinning gold coins along the road", with a score, from sending the request to playing the result:

| Crew | Claude Code | Antigravity | Codex |
| --- | --- | --- | --- |
| **12 s** | 34 s | 115 s | 134 s |

Timed on 11 December 2026 in the same small project. Each of the others had one run, using Unity's own MCP server, and Crew's is the slowest of several. Crew and Claude Code both ran Claude Sonnet, Codex ran GPT-6.2 Sol, and Antigravity ran Gemini 4 Hydrogen. The others also think longer and test what they made, which Crew mostly skips: it acts on errors, and looks at a picture of bigger builds.

## What you see

- **Toolbar:** a colored face for each agent, bright while it edits. On Unity 6.3 and newer it's a count of agents instead, which you turn on by right-clicking the toolbar.
- **Scene view:** an outline and a name tag on what each agent is changing.
- **Hierarchy and Project:** a stripe and badge on what each agent holds.
- **Inspector:** who holds the selected object.
- **Crew window:** everyone here, and everything they have done.

## How agents stay out of each other's way

- Changing something holds it for that agent until 90 seconds after its last edit. `claim` holds it until released.
- Every run is compared with the scene before it. If it touched something another agent holds, or threw an error, all its scene and material changes are put back and the agent is told why.
- Anything you change by hand while agents are connected is locked against them until you press **Unlock**.
- Auto Refresh is off while agents are connected. `compile` waits for agents that are mid-edit, then imports and compiles once for everyone. Switching back to the Unity window triggers it too.

Agents run C# through Unity's own compiler, in memory, so ordinary edits never trigger a script reload. With four agents working at once, an edit takes about a third of a second.

## Tools agents get

| Tool | What it does |
| --- | --- |
| `join`, `leave` | Arrive under a name, and go |
| `status` | Who is here and what they hold |
| `do` | Say what you want, and get it the quick way |
| `run` | Run C# in the Editor |
| `claim`, `release` | Reserve objects or files, and give them back |
| `edit_file` | Create or edit a script or text file |
| `compile` | Import and compile, once for everyone |
| `look` | See the scene from its own camera |
| `play`, `stop` | Enter and leave Play Mode |

## Safety

Agents run any C# they like in your Editor, with your permissions, so only connect agents you trust and keep the project in version control. Crew listens on your own machine only, and every request needs a token that changes each time the Editor starts.

## Limits

- Putting changes back covers open scenes and the materials in them. Changes to prefabs, meshes and other assets are recorded but not undone.
- Agents that edit Unity some other way, such as another MCP server or Unity AI's own tools, aren't seen.
- In a running game, changes to objects the game itself spawned aren't kept.
- Your edits are noticed when the object you change is selected. Asset edits you make aren't locked yet.
- No undo per agent. Ctrl+Z is Unity's own, and can undo an agent's work.
- Tested on Windows with Unity 6000.0.59f2, in URP and HDRP, and more lightly on 6000.3.14f1. macOS and Linux are untested.

## Develop

See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE.md). Crew is not affiliated with Unity Technologies, or with the makers of the AI apps named here.

Music in the video: "Enthusiast" by [Tours](https://freemusicarchive.org/music/Tours/), [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/), edited.
