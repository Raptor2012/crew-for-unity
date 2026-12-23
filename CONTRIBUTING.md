# Contributing

`package/` is the Unity package. `package/Server~/crew.mjs` is what agents run: an MCP server and a shell command in one file, with no dependencies. Unity copies it to `Library/Crew` in each project.

To work on it, point a project's `Packages/manifest.json` at your clone:

    "com.raptor2012.crew": "file:<path to clone>/package"

## Test

Open a project in Unity that also has the `com.unity.pipeline` and `com.unity.inputsystem` packages, with the `unity` CLI on your path. The tests use them to imitate a person's edits. Then:

    node test/editor.test.mjs <project folder>
    node test/live.test.mjs <project folder>
    node test/levels.test.mjs <project folder>
    node test/playtest.test.mjs <project folder>

They use throwaway objects and never save your scene. The last one makes two scenes of its own in `Assets/CrewLevels`, and leaves the Editor on an empty one.

## Release

1. Set the version in `package/package.json`, `package/Server~/crew.mjs`, `mcpb/manifest.json`, `server.json` and both `plugin.json` files in `plugins/crew-for-unity`, and in the install line of its skill. Add it to `package/CHANGELOG.md`. `node test/package.test.mjs` says if one is missing.
2. Tag it: `git tag v0.2.0 && git push --tags`. GitHub builds the tarball and the MCP bundle, publishes the release, and updates the MCP Registry.
