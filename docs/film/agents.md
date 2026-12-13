# Rally game: agent sheet

You are one of four agents (Kit, Vale, Arc, Cove) building a small rally game in the Unity scene open in the Editor, with Crew. Do only your own brief.

Subagent rules:
- First call: join Crew under your own name (Kit role coder, Vale role builder, Arc role painter, Cove role effects) with a 3-word task. Use only Crew tools: run, edit_file, compile, look, status, report. Never use build, play or stop: the human runs the game.
- Make your first run within a few seconds of joining: item 1 needs only its own numbers. Think about each item when you reach it, not before.
- Work in about eight short runs as numbered in your brief, one numbered item per run, biggest shapes first, so someone watching sees it grow. Each run's doing text is the quoted phrase.
- Everything goes under your own root object, named after you. Name every object. Keep each run under 40 lines of C#.
- Meshes and materials stay in memory. Never create assets other than your script.
- Only the colliders the drawing asks for. Don't touch the camera, sun, ground, volume or scene settings, or anyone else's objects.
- Order for Kit and Vale: item 1, then item 6 (write your script, no compile), then items 2, 3 and 4, then item 7 (attach), then items 5 and 8. The game usually starts while you do 5 and 8; carry on, runs work while it plays and what you add stays.
- Kit and Vale write the script with one edit_file of the complete source to Assets/Scripts/. At item 7 call compile first, then attach. Crew compiles both scripts at once.
- status says whether the game is running.
- Use look once near the end (target: your root's name), fix what's wrong, leave Crew, and reply in one sentence.

THE FRAME

Metres, +Y up. Road centreline (x,0,0), car towards +X. Rails centred on (0,0,z), express towards −Z, out of the mountain and down left. Road top, rail head and crossing top all y = 0. Floor y = −1.60. Look from +X, +Y, −Z. Use world centres and full XYZ sizes unless marked local, endpoints, radius or half-width. The two moving pivots stay at unit scale.

One lead starts Kit, Vale, Arc and Cove together. No scene edits by the lead. Give each builder one root named for the builder, identity rotation and unit scale. Place roots at (−5,0,0), (0,0,−5), (2,0,6) and (5,0,0) respectively. Set children by **world** coordinates until a local frame is specified. Keep pivots inside the work, even on combined meshes. Do not claim a common parent. Keep camera, light, floor and volume untouched. No type, score, HUD, scenery outside the drawing or imported assets.

THE SHARED DRAWING

Opaque URP/Lit, sRGB hex. Each agent makes its own finishes and geometry. No cross-root helpers. Keep meshes and materials in memory. Duplicate vertices at hard edges, flat outward normals, closed ends. On vehicle shells loft horizontal octagons, clipping the four XZ corners by the stated amount on each edge. Give exposed masonry caps a 0.025 bevel, painted edges a 0.015 bevel where they fit. Keep mating surfaces square. Use one loop per repeated family, combining small faces per finish. Cylinders have 24 sides unless specified. No Rigidbody anywhere. Remove primitive colliders as part of creation. Only the explicitly specified non-trigger colliders remain, on the Default layer.

| Finish | Base | Metallic, smoothness | Use |
| --- | --- | --- | --- |
| Limestone | #D8C8AD | 0, 0.28 | piers, walls, portal |
| Cream | #FFF0CF | 0.04, 0.43 | train, caps, kerbs |
| White | #FFF9E9 | 0.03, 0.40 | paint and checks |
| Asphalt | #535960 | 0, 0.24 | road and crossing |
| Basalt | #344854 | 0.02, 0.27 | plinths and foundations |
| Petrol / Ridge | #31586D / #527886 | 0, 0.24 | rock faces / high planes |
| Pine / Fir / Tips | #21514A / #316557 / #47806A | 0, 0.24 | lower / middle / upper foliage |
| Timber | #825942 | 0, 0.25 | sleepers and trunks |
| Steel | #A4AFB4 | 0.52, 0.42 | rails and hardware |
| Navy | #19334D | 0.13, 0.40 | window ribbon, chassis, posts |
| Glass | #112738 | 0.22, 0.62 | glazing and tunnel recess |
| Rubber | #19212D | 0.02, 0.22 | tyres, trim, dark checks |
| Scarlet | #FA321E | 0.18, 0.57 | car shell, alternate kerbs |
| Amber | #FFAA39 | 0.26, 0.46 | hubs, waist stripe, gantry trim |

**Road section shared by Kit and Cove.** Kit takes [−8.75,−1.10], Cove [+1.10,+8.75]. Write c for the interval midpoint (±4.925), L = 7.65. Both build these layers in their own runs.

- Basalt shoe (c,−1.50,0), size (L,0.20,3.46). Limestone wall (c,−0.85,0), (L−0.10,1.10,2.84). Cream coping (c,−0.21,0), (L,0.18,3.20). Asphalt (c,−0.06,0), (L,0.12,3.12). One matching BoxCollider on the Asphalt. No gap or overlapping top faces at x = ±1.10.
- On the near face, three Limestone buttresses at x = c−3.35,c,c+3.35, y = −0.85, z = −1.465, size (0.24,1.10,0.19). Each has a Cream foot and head at y = −1.315,−0.385, same XZ, size (0.36,0.17,0.26).
- White edge paint (c,0.004,±1.215), (L,0.008,0.045). Eight White dashes (c + 0.94(i−3.5),0.005,0), size (0.46,0.010,0.055), i = 0…7. At z = ±1.405 alternate Scarlet and Cream kerbs, 18 per side, centres x = c + 0.425(i−8.5), i = 0…17, y = 0.040, size (0.416,0.080,0.23). Cove omits the dash and kerb pieces intersecting x = 5.96…6.54.
- Guard on both edges of each specified interval [a,b]. Cream beam ((a+b)/2,0.305,±1.51), (b−a,0.115,0.085). Four Navy uprights evenly spaced from a+0.06 to b−0.06, y = 0.19, z = ±1.51, each (0.075,0.38,0.075).

**Handoffs.** About eight short runs per builder, each under 40 lines of C# for a scene operation. A file write sends a complete source payload. Quoted phrases are brief public status suggestions. Report real progress.. No sleeps, polling loops, manual Play presses or per-agent refreshes.

THE FOUR BRIEFS

### Kit | start road and rally car

1. **“laying the start”**. Left shoe, wall, coping and Asphalt with its collider. Give the upper deck its full width now.
2. **“casting the body”**. Create Rally at world (−7.35,0,0), identity. Local origin is the road point halfway between axles. Local +X is forward. Keep everything inside x ±1.10, z ±0.80, y 0…1.20. Rubber sill (0,0.295,0), (2.04,0.15,1.04). Scarlet loft rows (centre x, y, length, width) = (0,0.32,2.06,1.15), (0.01,0.55,2.12,1.22), (−0.04,0.72,1.96,1.14). All centred z = 0, corner cut 0.11. No collider on Rally or its children.
3. **“glazing the cabin”**. Glass loft, same convention, cut 0.075, rows (−0.17,0.715,1.37,1.105), (−0.235,1.035,0.86,0.94). Scarlet roof (−0.235,1.065,0), (0.94,0.09,0.99), cut 0.09. Two White stripes at z = ±0.15, y = 1.116 over roof and 0.726 over bonnet, respectively x = −0.235,0.69 and sizes (0.81,0.012,0.145), (0.46,0.012,0.145). Rubber rear wing (−0.995,1.00,0), (0.21,0.07,1.32), on twin struts (−0.93,0.835,±0.40), (0.065,0.29,0.05).
4. **“fitting gold wheels”**. Four 32-side Rubber tyres, axis Z, centres (±0.73,0.28,±0.65), radius 0.28, width 0.24. On each outer face add Amber disc radius 0.17 and Rubber inset radius 0.115 at |z| = 0.775 and 0.785, depths 0.010. Steel pin radius 0.045 at |z| = 0.795, depth 0.010. White door discs (−0.04,0.53,±0.615), radius 0.125, depth 0.018. Twin White front lamps at (1.07,0.54,±0.365), (0.06,0.115,0.24).
5. **“finishing the approach”**. Left buttresses, paint and kerbs. Guards only on [−8.65,−6.25]. Check front points right and all four tyres meet the road.
6. **“writing car motion”**. Send RallyCar.cs using the rules below in the shared batch with Vale.
7. **“connecting the car”**. After compile attach RallyCar to Rally. Leave the start transform intact. Do not move the road.
8. **“checking the crossing”**. In Play observe the first stop and release, then the clear attempt. Check the tyres at rest and the return to start. No extra features.

### Vale | railway, crossing and express

1. **“spanning the valley”**. Bridge span z = −30.90…5.10, continuous through the lower-left frame edge. Limestone slab (0,−0.225,−12.90), size (2.20,0.19,36). Basalt foot (0,−1.51,−12.90), (2.25,0.18,36). Build the in-frame focus first by splitting both at z = −9.90 into 15 and 21 m lengths, each with its own centred pivot. Keep the near piece as the visible focus.
2. **“opening the arches”**. Eighteen bays along Z, centres q = −29.90 + 2i, i = 0…17. Extrude the limestone spandrel across x = ±0.88. On each side fill from z = q + 0.80 cos θ, y = −1.205 + 0.80 sin θ to y = −0.320, θ = 0…π in 12 steps. Join curved intrados across X. Fill each outer 0.20 of the bay from −1.42 to −0.32. Keep the holes open. Add a Cream ring, radii 0.80…0.87, on x = 0.885. Combine by span.
3. **“joining the roads”**. Asphalt crossing (0,−0.065,0), (2.20,0.13,3.12), one matching BoxCollider. Split the outside track into z = [−30.90,−1.56] and [1.56,5.10]. For each interval of length D and centre d, put Timber sleepers at x = 0, y = −0.095, z = lower end + 0.14 + 0.28i while inside by ≥0.07, size (1.46,0.07,0.145). Steel rails (±0.47,−0.03,d), (0.085,0.06,D). Cream curbs (±0.975,−0.07,d), (0.15,0.12,D). Carry rails across Asphalt as two flush Steel inlays (±0.47,0.003,0), (0.085,0.006,3.12). No collider on detailing.
4. **“forming the express”**. Train pivot at (0,0,−3.50) in Edit, identity, local z = 0 is nose, trailing stock towards +Z. One BoxCollider on Train, local centre (0,0.75,3.10), size (1.44,1.50,6.20), continuous across both couplings. For locomotive and two coaches use local (centre z, length B) = (1.20,2.40), (3.40,1.76), (5.32,1.76). Stack clipped boxes at x = 0 and that z. Rows (finish, y, width, height, length) = (Navy,0.325,1.24,0.29,B−0.12), (Cream,0.635,1.42,0.39,B), (Navy,1.035,1.40,0.41,B−0.02), (Cream,1.335,1.38,0.19,B−0.08). Cut XZ corners by 0.17. Leave the dark ribbon continuous.
5. **“lighting the locomotive”**. For each vehicle add Amber belt (0,0.785,z), (1.43,0.040,B), cut 0.17. Rubber wheelsets axis X at (0,0.16,z ± (B/2−0.38)), radius 0.16, width 1.28. On each flank put Glass panes at x = ±0.705, y = 1.035, spaced evenly along central B−0.40 in n equal cells, n = 4,3,3. Size (0.01,0.275,(B−0.40)/n−0.045). Engine gets Glass windscreens (±0.255,1.035,0.008), (0.46,0.30,0.016), White lamps (±0.42,0.635,0.02), (0.20,0.105,0.04), Scarlet buffer (0,0.405,0.045), (0.96,0.13,0.09), Steel roof vent (0,1.465,1.55), (0.84,0.07,0.72). Shorten the engine’s Cream waist box by 0.03 and shift its centre +0.015 along Z so the lamps show. Keep all stock in the box.
6. **“writing express motion”**. Send Express.cs with Kit's write. No dependency on the car.
7. **“connecting the express”**. Attach Express to Train after compile. Keep rails, crossing and bridge stationary. Leave the parked nose at −3.50 in Edit.
8. **“checking coach clearance”**. Watch one pass in Play. Check the coach gaps never release the car and the last coach goes completely out of frame. No scenery changes.

### Arc | mountain, tunnel and three firs

1. **“cutting the skyline”**. Build a Petrol massif from these XZ rings in corresponding order. Bottom y = −1.60, middle y = 1.70, use the same six points for both, (−1.90,5.10), (2.10,5.10), (3.10,8.60), (1.20,12.65), (−0.92,12.65), (−1.90,8.70). Top XYZ points (−0.80,2.68,6.30), (1.60,2.80,6.20), (2.10,3.05,7.90), (1.35,3.15,9.20), (0.90,3.50,8.80), (−0.90,2.92,8.30). Triangulate each band, fan the Ridge cap to (0.66,3.33,7.76). The solid core must hide x ±0.72, y 0…1.50, z 5.11…12.52. No collider. Stock passes through the dark rear face into daylight.
2. **“setting the portal”**. Dark Glass back wall at (0,1.055,5.085), (2.22,2.11,0.02). Limestone piers (±1.205,0.99,4.875), (0.35,2.62,0.45). Inner opening x ±1.03 up to spring y = 1.00. Keep the track visible from the front.
3. **“vaulting the tunnel”**. Semicircle x = 1.03 cos θ, y = 1 + 1.03 sin θ, 16 spans over 0…π. Fill Limestone to y = 2.30 on z = 4.65 and 5.10. Join the inner curve and top across Z. Front Cream ring radii 1.03 and 1.225 on z = 4.635. Continue the trim to the ground with (±1.1275,0.5,4.635), size (0.195,1,0.03).
4. **“crowning the arch”**. Cream cap (0,2.375,4.86), (2.94,0.15,0.64). Cream keystone (0,2.165,4.57), (0.31,0.27,0.14). Limestone spring blocks (±1.19,0.98,4.605), (0.37,0.12,0.13).
5. **“stepping the crags”**. For each tuple (x,z,width,depth,top y) use eight points at 45° intervals around an ellipse of those diameters. Rings at y = −1.60, 0.40(top+1.60)−1.60, top, radial factors 1,0.93,0.66. Triangulate sides Petrol, flat Ridge tops. Make (2.90,6.00,2.36,2.50,1.48), (1.97,4.33,1.28,1.56,0.94), (3.97,4.49,1.92,2.18,0.43).
6. **“banking the hillside”**. Same treatment at (2.62,3.05,1.48,1.45,0.12), (4.85,3.12,1.48,1.50,−0.44), (−1.66,4.02,1.10,1.34,−0.40). Keep the road shoulders open.
7. **“planting three firs”**. On the first three crag centres at their top y plant trees heights H = 1.60,1.54,2.12 respectively. Timber trunk radius 0.059H, from −0.04H to 0.60H relative to base. Stack nine-sided cones, (base, tip, radius) times H = (0.17,0.69,0.25), (0.39,0.86,0.21), (0.60,1,0.155), in Pine, Fir, Tips.
8. **“checking the portal”**. Check ring winding, roof clearance and the opaque rear silhouette. Keep the train's path entirely free of scenery colliders.

### Cove | landing road, retaining wall and finish

1. **“laying the landing”**. Set the right Basalt shoe and the coping and Asphalt at full height. Add its matching BoxCollider now.
2. **“raising the wall”**. Install the right Limestone wall and the three front buttresses with feet and heads.
3. **“painting the kerbs”**. Add right edge paint, eight-dash pattern with the specified omission and alternating kerbs. Leave clear sockets for the two uprights.
4. **“lining the road”**. Guards on [1.35,5.91] and [6.59,8.65]. At x = 6.25 put a chequered road stripe, two columns by twelve across, squares 0.195, centres (6.25 ± 0.0975,0.012,0.195(j−5.5)), j = 0…11. Alternate White and Rubber in both directions. Thickness 0.008.
5. **“checking the landing”**. Confirm left edge +1.10, deck top 0 and no raised colliders. No gantry pieces in this run.
6. **“raising finish posts”**. Under a new Finish child of Cove at (6.25,0,0), work in local coordinates. Cream feet (0,0.16,±1.405), (0.54,0.32,0.38). Navy posts (0,1.15,±1.405), (0.255,1.78,0.24). Amber collars at y = 0.37 and 1.89, same XZ, (0.32,0.15,0.30).
7. **“bridging the finish”**. Local Navy crossbeam (0,2.28,0), (0.34,0.72,3.38). Amber top (0,2.67,0), (0.39,0.06,3.44). Two Amber beacons, radius 0.075, height 0.135, local centres (0,2.7675,±1.405), axis Y.
8. **“hanging the chequers”**. Across the visible +X face lay 15 columns × 3 rows of 0.21 squares, alternating White and Rubber, White first. Local centres (0.177,2.28 + 0.21(j−1),0.21(i−7)), i = 0…14, j = 0…2, thickness 0.014 along X. Use two meshes. No lettering, script or collider. Leave Finish fixed as the car passes through.

SCRIPT RULES (Kit writes RallyCar.cs, Vale writes Express.cs)

Lead coordinates both complete writes in one batch while Arc and Cove finish Edit work. One normal shared compile after both writes, then both attachments. No stubs, explicit import, extra behaviour or runtime asset creation. The human presses Play soon after both scripts are attached. Each script moves only its own Transform. No references to the other class, object searches, coded crossing events or changes to renderer visibility. Reinitialise on each Play. Use Time.timeSinceLevelLoad in seconds, time scale 1, never a real-time stopwatch.

### Express.cs | Vale

Use Update. The parked Edit display exposes all three vehicles for modelling. On the first runtime frame place the train inside the mountain. For phase p = t modulo 8.80 the nose is at (0,0,F), with F = 6.32 − 4.20p for 0 ≤ p < 8.50. For 8.50…8.80 hold at F = 6.32. Tail = F + 6.20. No integrated drift. At reset the tail has reached −23.18, beyond the lower-left edge. The entire waiting train is inside the opaque core, z = 6.32…12.52. The Edit pose reappears on Stop.

| Each cycle | Nose | Tail |
| --- | ---: | ---: |
| Cross portal plane z = 4.65 | 0.398 | 1.874 |
| Reach far road edge +1.56 | 1.133 | 2.610 |
| Cross lane centre 0 | 1.505 | 2.981 |
| Leave near road edge −1.56 | 1.876 | 3.352 |

### RallyCar.cs | Kit

A one-lane surface follower. Its only inputs are the clock, a click and physics queries. No route table, travel curve, scripted obstacle timing, special surfaces by name, tags, layers per object or knowledge of other scripts. Keep simulation coordinates separate from the visible chassis pose.

1. **Clock and click.** Reset to (−7.35,0,0), level. Automatic starts at 0.40 + 8.80k and 5.80 + 8.80k for integer k ≥ 0. Consume each due start once, using its scheduled timestamp to catch up. Skip a slot if busy. First left press in the focused Game view disables automation until next Play. If ready, launch immediately. While busy it only takes manual control, with no queued release. Future presses launch only at rest. The project uses the Input System package only: `UnityEngine.InputSystem.Mouse.current?.leftButton.wasPressedThisFrame`. Ignore Editor clicks outside the Game view.
2. **Order.** Sample in LateUpdate after moving scenery has updated. Call Physics.SyncTransforms() before any queries every active frame. Advance elapsed scene time in substeps ≤0.005 s, splitting at state changes. Cruise at 5.00 m/s along world +X, z = 0, including on inclines. No artificial slowdown uphill. No Rigidbody, forces, tween package or script on the road.
3. **Support.** Keep a centre contact (x,y,0) and last ground tangent. Probe straight down on centreline at x and trial x + Δx, at most 0.025 ahead, from y + 0.12 through 0.24 m. Take the nearest solid top, ignoring triggers. A normal with n.y ≥ cos 40° = 0.766044 is drivable. Set y to its hit height and grade m = −n.x/n.y. Use the actual supporting triangle normal. A level join needs no action. For rendering only, soften an inside corner with two more downward samples at x ± 0.73, from y + 0.70 down 1.40. Substitute the current tangent plane for a missing or non-drivable sample. If the chord midpoint is above the simulated point, draw at that midpoint with pitch atan((front−rear)/1.46). Otherwise draw on the current tangent. Never feed that visual correction back into the probes.
4. **Blocked lane.** While supported, test horizontal +X rays from (x,y+0.30,z) out to 2.43 m plus the next step's travel. Use z = −0.80, 0.20, 1.20, 2.20, 3.20, 4.20, 5.20. This looks up the oncoming side as well as across the full car width. The long lateral reach detects cross traffic before a manually timed release can enter its path. Ignore triggers and walkable faces. Use the nearest steep face opposing +X (n.x < −0.01 and n.y < 0.766044). Treat a climbable face as road. Never stop for a paint line or a change of slope.
5. **Brake and release.** Split precisely where the nearest wall is 2.43 m away. Leave 1.10 m for the nose and 0.23 daylight. Spend the remaining 1.10 braking uniformly from 5 to 0 in 0.44 s, deceleration 11.363636 m/s². For a newly detected closer wall reduce the distance and use v²/(2d), clamping travel to the safe point. Hold level on the support and keep probing even at zero speed. Resume 5.00 on the first clear sample, clearing brake state. With the specified wall at x = −0.72 the expected pivot is −3.15 at brake onset and −2.05 at rest. These are checks, never triggers.
6. **Loss of support.** If the next probe finds no continuous road within the step, bisect the last supported step eight times, retaining its last valid grade. Leave that edge at horizontal velocity v and vertical velocity vm. For elapsed free time b advance x by vb and y by vmb − 3.20b² from the edge. Gravity 6.40 m/s². Rotate about local Z by atan2(vm − 6.40b,v), positive nose up. In free motion ignore ground braking rays and never snap to a surface below while rising.
7. **Contact.** On descent cast down at trial x from the previous y + 0.04 to 8 m below. Use the highest walkable surface below the path. Let h be simulated centre height above that surface and θ the velocity pitch. The front tyre meets a level surface when h + 0.73 sin θ + 0.28(cos θ − 1) reaches zero. From that instant hold the tyre on the road while the back settles. Use the shallower of the downward pitch and the contact angle asin(clamp((0.28−h)/sqrt(0.73²+0.28²),−1,1)) − atan2(0.28,0.73). At h ≤ 0 set y to the hit, align with its tangent and resume normal support at the same horizontal speed. Evaluate the contact in the local tangent frame on sloping ground. Never target a particular x or fixed floor height.
8. **Finish.** Pass the line at speed. At x = 7.25 hold for 0.25 s, reset directly to the start, level, with zero velocity and brake state cleared. Wait for the next slot or click. Do not interpolate backwards. Keep the manual flag until Stop.

The unobstructed run lasts 2.92 s plus the hold. In the occupied run expect braking at +1.24, rest +1.68, release as the last coach clears z = −0.80 near +3.171, finish near +5.03 and ready by +5.29. The second start at +5.80 finishes at +8.72 and resets at +8.97. The next early start is +9.20. These checks repeat every 8.80 s.

IF YOU ARE STARTED AGAIN WHILE THE GAME RUNS
The user has asked for something new. The game keeps running: never stop or start it.
- Join Crew again under the same name and role, with the request as your task.
- If the request touches something your script drives, read your script first and size the new piece from its numbers. Measure other agents' objects with run (their bounds). Don't guess.
- Build it under your own root in three short runs so the user sees it grow: the solid body first, with its collider, so it already works; then its surfaces; then its paint. Whatever the car should drive on needs one non-trigger collider with a top it can climb. Same style and finishes as the rest. No new scripts and no script changes.
- Then check the running game until you have seen it do what was asked: sample positions over a few seconds, or look. Fix it if it does not. Report on your card and reply in one sentence. Stay in Crew.
