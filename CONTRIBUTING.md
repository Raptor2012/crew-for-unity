# Contributing

`package/` is the Unity package. `package/Server~/crew.mjs` is what agents run: an MCP server and a shell command in one file, with no dependencies. Unity copies it to `Library/Crew` in each project.

To work on it, point a project's `Packages/manifest.json` at your clone:

    "com.raptor2012.crew": "file:<path to clone>/package"

## Test

Open a project in Unity that also has the `com.unity.pipeline` and `com.unity.inputsystem` packages, with the `unity` CLI on your path. The test uses them to imitate a person's edits. Then:

    node test/editor.test.mjs <project folder>

It uses throwaway objects and never saves the scene.

## Release

1. Set the version in `package/package.json` and `package/Server~/crew.mjs`, and add it to `package/CHANGELOG.md`.
2. Tag it: `git tag v0.2.0 && git push --tags`. GitHub builds the tarball and publishes the release.
