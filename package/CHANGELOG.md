# Changelog

## 0.5.0

- When an agent plays the game to test it, you can see what it is doing. The Game view and **Window > Crew** show who is testing and for how long, what it runs, what the game logs, errors, and the buttons a virtual gamepad or keyboard presses.
- Agents can add a goal with `play`, and steps, live values and checks from their test code with `Crew.Playtest`. The result stays in **Window > Crew** after Stop, and `status` returns it.
- A game an agent starts keeps running while Unity is in the background, also when **Run In Background** is off in the project. Before, it stood still and the agent waited. The setting goes back when the game stops.
- Works on Unity 6.7. 6.7 made the InstanceID APIs compile errors, so Crew now goes through `CrewIds`, which uses EntityId there and keeps the old calls on earlier versions. Agent code can use `Crew.CrewIds.ToObject(id)` with the ids Crew reports.
- `run` works again on Unity 6.7, which moved the C# compiler into `DotNetSdk`. Before, every `run` failed to start the compiler.
- The tests read `unity command script eval --result-only` from both older and newer `unity` CLIs.
- A script an agent wrote and added while the game ran could be missing after Stop, if something else in the Editor threw an error at the wrong moment. It now always comes back.

## 0.4.2

- **Window > Crew** can add a short section about Crew to `AGENTS.md` and `CLAUDE.md`, so agents that open the project later know to use it. It only does so when you press the button.
- Crew has a plugin for Claude Code and Codex, with a skill for setting up and running several agents in one Editor.
- Crew is packaged for the MCP Registry.
- New icon: one large square for the lead and four small ones for its agents.

## 0.4.1

- Agents get shorter instructions, so a build takes fewer calls. `report` is optional, and `join` is only needed to look at the scene first.
- When an app sends a `build` step that arrives empty, Crew says so and points to `run`. Before, the agent retried the same way and lost its code each time. This happened most with Antigravity.
- Each `build` step needs `doing`.

## 0.4.0

- Each agent has its own character and color, picked from its job: builder, coder, lighting, painter, interface, effects, sound or lead.
- Name tags and outlines show who is editing what in the Scene view and the Game view, in Edit Mode and Play Mode. **Agents in Game view** in **Window > Crew** turns the Game view ones off.
- **Window > Crew** has a card for each agent with what it is doing. Agents post updates to their card with the new `report` tool.
- The window shows how many Play Mode changes will be kept, and how many were kept after Stop.
- New `layout` tool: a line, grid or ring of up to 1,024 objects in one call.
- New `build` tool: several scripts and runs in one call.
- `layout`, `run` and `build` can be an agent's first call, so a short edit needs no `join`.
- Subagents started from the same app can build on each other's work.
- With the Unity Pipeline package in the project, runs compile inside the Editor, which is quicker.
- A run that fails only because `0.5` should be `0.5f` is corrected and run, without a trip back to the agent.
- Removed: the ask box in **Window > Crew** and the `do` tool. Ask from your agent app instead.

## 0.3.1

- A sky painted while the game runs no longer turns grey when it stops.
- Stopping after a lot of changes is much quicker.
- Asking Crew not to start the game works.

## 0.3.0

- Type what you want in the box in **Window > Crew**, or have any connected agent use the `do` tool, and it is usually done in 10 to 40 seconds. It needs Claude Code or Codex.
- Everyone can keep working in a running game. What you and the agents change stays when it stops, and what the game did by itself doesn't. Your changes survive the game restarting a level too. Agents can write new scripts that start working without a reload.
- Fog, ambient light, gravity and time settings show up as changes, and are put back along with everything else.
- A run in a large scene freezes the Editor for about a quarter as long.
- Glowing materials made by agents keep their glow.
- Starting the game while scripts don't compile says so.
- A call made while Unity reloads no longer gets stuck.

## 0.2.2

- **Window > Crew** connects Unity AI, when its package is in the project.

## 0.2.1

- **Window > Crew** connects Codex and Antigravity too, each in one click.

## 0.2.0

First public release.

- Install from a git URL or a tarball. The agent server comes with the package, and **Window > Crew** connects Claude Code in one click.
- One name tag per agent in the Scene view, and outlines that fade once an agent moves on.
- Material edits and swapped materials or meshes show up as changes, and are put back along with everything else when a run is undone.
- Play Mode keeps running while the Editor is in the background, so agents can test what they build.
- An agent that goes quiet for ten minutes is dropped, and is back as soon as it calls again.
- If an agent disconnects during Play Mode, another can stop it.

## 0.1.0

First working version.
