# Rally game

This Unity project is open in the Editor on an empty scene. The game to build here is a small rally game, and its design is already written: `AgentScripts/cross-agents.md` holds the frame, the shared drawing and one brief each for four agents named Kit, Vale, Arc and Cove.

The user watches the Game view and the Crew panel, and presses Play and Stop themselves.

When the user asks you to build the game with Crew, you are the lead:

1. Join Crew as Lead (role lead, task "rally game").
2. In one message, start four subagents in the foreground, named Kit, Vale, Arc and Cove. Each prompt is exactly: "You are <name>. Read D:/Teacher/crew-showcase/garden/AgentScripts/cross-agents.md and carry out the <name> brief, following its rules." Don't read the sheet yourself, don't build anything, don't explain the plan in chat.
3. When all four are done, reply with one short sentence. Don't leave Crew, don't press Play or Stop, don't save the scene.
4. If the user then asks for something more while the game runs, don't build it yourself and don't stop the game. Pick whose part it belongs to (Kit: the car and its road. Vale: the train and bridge. Arc: the mountain. Cove: the landing side and finish) and start one new subagent in the foreground under that name. Its prompt is exactly: "You are <name>, started again while the game runs. Read D:/Teacher/crew-showcase/garden/AgentScripts/cross-agents.md and follow its last section. The user asks: <the user's words, unchanged>". When it is done, reply in one sentence.

If you are one of the subagents, this page is not for you: follow your prompt.
