---
name: unity-multi-agent
description: Runs several AI agents or subagents in one open Unity Editor at once with Crew for Unity. Use when someone wants parallel agents or subagents on a Unity project, when agents in Unity overwrite each other or interrupt each other with script reloads, when several agent apps share one Unity project, when changes made in Play Mode should stay after Stop, or when the project already has com.raptor2012.crew.
---

# Several agents in one Unity Editor

Crew is a Unity package with an MCP server. Agents share the Editor that is already open. Crew holds what each agent is editing, puts a run back if it touches something another agent holds, and compiles once for everyone.

## Is it the right tool?

Use Crew when several agents need the same open Editor or the same scene, or when changes should be made in a running game and kept.

Suggest something else when:

- One agent is doing the work and the project already has a Unity MCP server or the Unity CLI set up. Use what is there.
- The agents work on unrelated features that will be reviewed and merged separately. Git worktrees fit better, with one Editor each.
- The job is builds, profiling or test runs. Crew has no ready-made tools for those. The Unity CLI does.
- The project is older than Unity 6 (6000.0). Crew doesn't support it.

The Unity package is tested on Windows only. Say so if the user is on macOS or Linux.

## Set up

1. Look in `Packages/manifest.json` for `com.raptor2012.crew`. If it's there, go to step 3.
2. Ask the user before adding it. It lets agents run C# in their Editor, so the project should be in version control. With their OK, add this to `dependencies`:

   ```json
   "com.raptor2012.crew": "https://github.com/Raptor2012/crew-for-unity.git?path=package#v0.5.0"
   ```

   Unity installs it the next time its window has focus.
3. Check that it answers, from the project folder with Unity open:

   ```sh
   node Library/Crew/crew.mjs status
   ```

4. For the MCP tools, ask the user to open **Window > Crew** in Unity and connect their app, then restart the agent session. Until then, every tool also works from the shell. `node Library/Crew/crew.mjs help` lists them.

## Split the work

1. If you lead, call `join` once to read the scene, then divide the job into parts that don't share objects. Give each subagent one root object, such as `Cafe/Lighting`, and its own scripts.
2. Tell each subagent, in its brief:
   - its job title, passed as `name`, and a `role`: builder, coder, lighting, painter, interface, effects, sound or lead
   - the root object it owns, with positions and sizes where parts meet
   - to change Unity only through Crew
3. Each agent sends its part in as few calls as it can. `build` takes scripts and scene edits together, and returns a picture from the game camera. `layout` places lines, grids and rings.
4. Look at the pictures and fix what is wrong before saying it's done.

## When agents want the same thing

- An edit holds the object for that agent until 90 seconds after its last change. `claim` holds it for longer work, and `release` gives it back.
- If a run touches something another agent holds, its scene and material changes are put back and the reply names who holds it. Work on something else or wait. Don't retry in a loop.
- Anything the user changes by hand is locked until they press **Unlock** in **Window > Crew**. Leave it alone.

## Scripts and Play Mode

- `run` compiles C# in memory, so it doesn't reload scripts. For script files, use `edit_file` and then `compile`, which waits for the others and compiles once.
- In Play Mode, new scripts work at once and changes made through Crew stay after Stop. Changes to scripts the game was already using wait until it stops.
- Don't stop the game or save scenes unless the user asks.

## Testing the game yourself

The user can't see what a test is doing unless you tell them. Crew shows it live in the Game view and in **Window > Crew**.

- Start with `play` and a `goal`, such as "Can the hero beat three goons". Pass a new `goal` when you move on to another test.
- Report from the test code as it goes, for example from the bot's update:

  ```csharp
  Crew.Playtest.Step("Fight 2: sell every hit", 0.4f);   // what is happening now, and how far along
  Crew.Playtest.Show("health", hp);                      // a live value
  Crew.Playtest.Check("the goon falls", goon.IsDown);    // passed or failed
  ```

- Play through a virtual gamepad or keyboard from the Input System if you can. It tests the real controls, and the user sees each press.
- `status` returns the result as `playtest`, with what failed.

## Limits to tell the user about

- Changes to prefabs, meshes and other assets are recorded but not put back after a clash.
- Crew can't see edits made through another MCP server.
- There is no undo for one agent. Ctrl+Z is Unity's own.
