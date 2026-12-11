# Changelog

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
