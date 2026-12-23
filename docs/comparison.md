# Running several AI agents in Unity: how Crew compares

This page answers one question: what happens when several AI agents work on the same Unity project at the same time? It isn't a ranking of Unity tools in general.

It is written by the maker of Crew, from each project's own documentation, read on 23 December 2026. "Not stated" means the pages we read don't say. It doesn't mean the tool can't do it. If something is wrong or out of date, please [open an issue](https://github.com/Raptor2012/crew-for-unity/issues).

## Short answer

| You want | Use |
| --- | --- |
| Several agents building in one open scene, with clashes caught | Crew |
| Agents changing a running game, and the changes kept after Stop | Crew |
| One agent, a large set of ready-made tools, or Unity 2021 and 2022 | [MCP for Unity](https://github.com/CoplayDev/unity-mcp) or [AnkleBreaker Unity MCP](https://github.com/AnkleBreaker-Studio/unity-mcp-server) |
| Tools from Unity itself, or builds from a terminal or CI | [Unity CLI](https://docs.unity.com/en-us/unity-cli/) |
| AI tools inside a built game, or macOS and Linux support | [Unity-MCP by IvanMurzak](https://github.com/IvanMurzak/Unity-MCP) |
| Agents on separate features, reviewed and merged one by one | Git worktrees, with an Editor for each |
| Worktrees, but only enough memory for one Editor | [Worktree Broker](https://github.com/Cheesewizard/WorktreeBroker) |

## When two agents want the same Editor

| | How calls are ordered | When two agents change the same object |
| --- | --- | --- |
| **Crew** | One at a time. Compiling waits for agents that are mid-edit, then happens once for everyone. | The object is held for the agent that changed it, until 90 seconds after its last edit. A run that touches it has its scene and material changes put back, and the agent is told why. |
| **MCP for Unity** (CoplayDev) | "[A single Editor executes one command at a time](https://coplaydev.github.io/unity-mcp/guides/multi-instance)", and the rest queue. Agents can also be sent to different Editors. | Not stated |
| **AnkleBreaker Unity MCP** | "[Serializes writes and batches up to five reads per update](https://github.com/AnkleBreaker-Studio/unity-mcp-server)", in a fair queue. | "Simultaneous agents can still make conflicting edits to the same object, so assign clear ownership for shared scene work." |
| **Unity-MCP** (IvanMurzak) | Not stated | Not stated |
| **Unity CLI** (`unity mcp`) | Not stated | Not stated |
| **Worktree Broker** | A lock on each call, and a lease for longer work. | Each agent edits its own worktree. Scene and prefab edits reach the Editor after a merge. |

A queue stops two calls from running at the same moment. It doesn't stop the second one from undoing what the first one did. That gap is what Crew is for.

## The rest

| | Unity | License | Good to know |
| --- | --- | --- | --- |
| **Crew** | 6000.0 and newer | MIT | 14 tools. Most work is C# that the agent writes. The package is tested on Windows only. |
| **MCP for Unity** | 2021.3 to 6.x | MIT | 50 tools, with tests, profiling and builds. The most widely used of these on GitHub. Needs Python. |
| **AnkleBreaker Unity MCP** | 2021.3.18 and newer | AnkleBreaker Open License | About 350 operations, with builds, profiling and multiplayer scenarios. A dashboard shows agent sessions and the queue. |
| **Unity-MCP** (IvanMurzak) | 2022.3 and newer | Apache-2.0, with two parts under PolyForm Shield | Tested on Windows, macOS and Linux. Can run inside a built game. |
| **Unity CLI** | 6.0 and newer for a running Editor | Free, from Unity | [Replaces the MCP server](https://docs.unity.com/en-us/unity-cli/replace-mcp-server-unity-cli) in Unity's AI Assistant package, which Unity has deprecated. |
| **Worktree Broker** | Tested on 6000.4 | MIT | Windows only. Needs MCP for Unity. |

## One shared Editor, or a worktree each?

Use **one shared Editor** when the agents are making one thing together, such as a level, its lighting and its props. They see each other's work as it happens and there is nothing to merge. Everyone also shares one Play Mode and one compile.

Use **worktrees** when the agents are doing separate things that you want to review one by one. Each worktree needs its own `Library` folder, and its own Editor if the agent has to see the result. That costs disk and memory. Scenes and prefabs that two agents both changed still have to be merged.

You can do both: worktrees for separate features, and Crew inside the one where several agents work together.

## When Crew is the wrong choice

- You're on a version older than Unity 6.
- Your agents need ready-made tools for builds, profiling or tests. In Crew they'd write that C# themselves.
- You need macOS or Linux support today.
- Other MCP servers also edit the project. Crew can't see their edits, so it can't protect against them.
- You want prefab and asset changes put back after a clash. Crew does that for open scenes and their materials only.

Crew's own timings, and how small the samples are, are in [the benchmark notes](benchmark.md).
