# Crew

Several AI agents live-editing one Unity Editor at the same time, where you can see who is doing what.

## Set up a project

1. In the project's `Packages/manifest.json`, under `dependencies`, add

       "com.raptor2012.crew": "file:D:/Teacher/unity-multi-agent/package"

2. Next to `Assets`, add `.mcp.json`:

       { "mcpServers": { "crew": { "command": "node", "args": ["D:/Teacher/unity-multi-agent/server/crew.mjs", "--project", "<project folder>"] } } }

Open the project in Unity, then start agents in the project folder. Claude asks once whether to allow the `crew` server.
An agent without MCP can call the same tools from a shell: `node server/crew.mjs --project <folder> help`.

## What you see

- **Toolbar:** a colored face per agent, bright while it edits. Click it for the Crew window (also Window > Crew).
- **Scene view:** an outline and a name tag on what each agent is changing.
- **Hierarchy and Project:** a stripe and badge on what each agent holds.
- **Inspector:** who holds the selected object.

## How agents stay out of each other's way

- Changing something holds it for that agent until 90 seconds after its last edit. `claim` holds it until released.
- Every `run` is compared with the scene before it. If it touched something another agent holds, or threw, all of its scene changes are put back and the agent is told why.
- Your own edits win. Anything you change by hand while agents are connected locks against them until you press Unlock in the Crew window or the Inspector.
- While agents are connected, Auto Refresh is off. `compile` imports and compiles once for everyone, and waits for agents that are mid-edit. Switching back to the Unity window also triggers it.
- Play Mode belongs to whoever started it. Other agents' edits wait.

## Limits

- Conflict rollback covers open scenes. Changes to materials, prefabs and other assets made from `run` are recorded but not rolled back.
- Agents that edit Unity some other way (another MCP server, the `unity` CLI) aren't seen.
- Your edits are noticed when the object you change is selected. Changes to assets aren't locked yet.
- No per-agent undo yet. Ctrl+Z is Unity's own.
- Windows only. Tested on Unity 6000.0.59f2.

## Test

With the project open in Unity (needs the `com.unity.pipeline` package and the `unity` CLI, to imitate your edits):

    node test/editor.test.mjs <project folder>

It uses throwaway objects and never saves the scene.
