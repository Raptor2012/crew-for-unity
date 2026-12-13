# Benchmark and film notes

## Car benchmark

Claude Sonnet ran in Claude Code as a lead with four subagents, all building one car in an empty Unity scene. The brief was the same in both modes. The only difference was the tool line: "Use crew" or "Use the unity tools", which is Unity's own MCP server. The clock runs from launching Claude Code until its process exits. The scene is reset outside the clock.

| Pair | Order | Crew | Unity MCP |
| --- | --- | ---: | ---: |
| 1 | Crew first | 200.66 s | 295.46 s |
| 2 | Unity MCP first | 230.94 s | 273.95 s |
| 3 | Crew first | 205.03 s | 260.22 s |
| **Mean** | **3 pairs** | **212.21 s** | **276.54 s** |

On average Crew took 23.3% less time. It was faster in every pair, by 95 s, 43 s and 55 s. Every run exited cleanly with no compile errors and left the game running with the wheels spinning. All six cars are complete.

Run on 13 December 2026, on Windows with Unity 6000.0.59f2. The film shows pair 3.

### Where the time goes

From the logs of the six runs:

- Crew agents send C# to the Editor, where it compiles and runs in memory. One `look` call returns the camera view.
- The Unity MCP agents wrote each script to a file before running it. To see their work they wrote a second script that saved a screenshot, then read the image file.

### Limits

- Three pairs is a small sample, and model and service speed vary between runs.
- One model and one task.
- Nobody scored quality. The final frames look alike.

## The film

The Unity footage is real. Each mode is one screen recording of the Editor, about five minutes long, and the film plays it at changing speeds. The Crew recording is never cut, and the clock in its corner shows the time since the prompt was sent.

- **The prompt.** The lead's first message is the sentence typed in the film, word for word. The app window and the prompt box in the film are drawn.
- **The design.** The agents did not invent the game from that sentence. The project held an [instructions page](film/lead.md) for the lead and a [design brief](film/agents.md) with the measurements, colors and build order for each agent. The agents wrote the C# that builds every mesh, material and script from it.
- **The ramp.** "Build a big yellow jump ramp so the car can fly over the train." was sent to the lead as a second message while the game ran. Nothing else was sent, and no size was given. The agent read its own car script and sized the ramp from it. We made three recordings, two with Crew and one without, and in each the car landed on the far side on its first flight.
- **Play and Stop.** A script pressed Play once the car and train scripts had compiled, and pressed Stop after the car landed. After Stop it pressed Play again for the replay.
- **Without Crew.** The second recording uses Unity's own MCP server, with the same prompt apart from the tool line, and its own [instructions page](film/lead-plain.md) and [brief](film/agents-plain.md) that differ only in the tools they name. Its agents built the ramp too, and the car flew over the train. Unity drops Play Mode changes on Stop, so the ramp was gone in the replay.
- **Not a timing test.** In this pair the Unity MCP build was ready to play 2:19 after the prompt, and the Crew build 2:38. The film's speed figure comes from the car benchmark above.
- **Music.** Written for the film and rendered from the Surge XT synthesizer. No samples or generated audio.

## Layout placement

This one measures the `layout` tool alone. Each client creates a new root with 48 empty children in eight columns and six rows, in Edit Mode, on Windows with Unity 6000.0.59f2 and Unity Pipeline 0.9.1-exp.1. The clock stops when the last edit returns. CLI times include starting each command. MCP times use servers that are already connected. Each comparison is one warm-up and 20 measured rounds in alternating order.

| Clients | Interface | Unity Pipeline | Crew layout | Ratio of medians |
| ---: | --- | ---: | ---: | ---: |
| 1 | CLI | 1,330.1 ms | 180.45 ms | 7.37x |
| 1 | MCP | 100.5 ms | 34.85 ms | 2.88x |
| 4 | CLI | 1,454.4 ms | 271.2 ms | 5.36x |
| 4 | MCP | 358.5 ms | 150.8 ms | 2.38x |

[All 20 samples per row, in milliseconds](placement-ms.json).

The Unity side sends one C# loop per client through `script eval`. Crew uses `layout`, which also records ownership and Undo. Model time is not included.

This is the best case for Crew. On the same loop sent as ordinary C#, Crew's `run` had a median of 424.85 ms, because it checks every run for conflicts and can put it back. Unity MCP ran that loop faster.

To repeat it, open a throwaway copy of a scene named `SpeedTrial` in Edit Mode with no agents connected, then run this from the repository root. It leaves the scene changed.

```sh
python test/speed.py /path/to/project --rounds 20
python test/speed.py /path/to/project --rounds 20 --clients 4
```
