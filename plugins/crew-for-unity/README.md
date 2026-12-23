# Crew for Unity plugin

One skill that teaches Claude Code or Codex to run several agents in a single open Unity Editor with [Crew for Unity](https://github.com/Raptor2012/crew-for-unity). It covers setting Crew up, giving each subagent its own part of the scene, and what to do when two agents want the same object.

The plugin is text only. It has no hooks, no MCP server and no scripts of its own, and it sends nothing anywhere. The skill asks before it changes your project. What does the work is the Crew package, which you add to your Unity project, and the small Node.js server that comes with it. That server talks to Unity on your own computer only.

You need Unity 6 or newer and Node.js 18 or newer. The Unity package is tested on Windows. It is untested on macOS and Linux.

Install it in Claude Code:

```
/plugin install crew-for-unity --marketplace Raptor2012/crew-for-unity
```

Or in Codex:

```sh
codex plugin marketplace add Raptor2012/crew-for-unity
codex plugin add crew-for-unity@crew
```

Crew is MIT licensed, and is not affiliated with Unity Technologies, Anthropic or OpenAI.
