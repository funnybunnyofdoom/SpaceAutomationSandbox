# Starjux

**Version 0.9.0** (in development, before the next 1.0 release candidate; see `CHANGELOG.md`). Copyright (c) 2026 funnybunnyofdoom, all rights reserved (`LICENSE`). Third-party assets and their licences are in `assets/ASSET_MANIFEST.md` and on the in-game credits screen.

A 2D top-down pixel-art space construction and automation sandbox: build ships and facilities from square-grid parts, fly to celestial bodies, mine them (they really lose mass), and automate fleets until your industry can dismantle planets. The repository, C# namespace and assembly keep the old working name `SpaceAutomationSandbox`.

This is a **separate project** from Agrigeddon. It shares the toolchain (Godot .NET/C#, Pixelorama, VS Code, Git) but no code, assets, settings or repository.

**Status:** Phase 1 in progress. A fixed-step simulation runs a seeded two-body sector and a player ship built from the grid design in `data/blueprints/starter_ship.json`. Controls: **W/Up** thrust, **X** reverse, **Q/E** strafe (with reverse- or side-facing thrusters), **V** cruise drive (1 km/s between planets, burns fuel), **M** system map, **A/D** turn, **S/Space** brake (matches the target's velocity), **G** anchor/release while landed, **K** dock/undock (Tab can target stations), **C** cargo (what you fly and your target's stock anywhere; moving cargo needs a dock; Eject cargo leaves it in a pod beside you; a teleporter, late in research, moves cargo and crew to your craft within 1 to 50 km without docking), **PageUp** discoveries: derelicts, ruins and anomalies to find, **J** job: mining, freight, survey, salvage, guard, trade, or a program of your own steps and conditions (automates the ship you're flying), **U** deploy a construction kit, **]** / **[** time faster / slower (up to 100×, same results as 1×), **P** pause, **F2** settings (window mode and size, interface size), **F11** fullscreen, **F3** debug menu (rate multipliers, cheats), **F4** diagnostics (seed and tick, tick cost, waiting jobs by reason, mass ledger), **H** or **F1** key help, **F** fleet manager (search, filter, sort, Fly/Target), **Tab** next target of the chosen kind (**Shift+Tab** back, **Ctrl+Tab** another kind, **Delete** none; or click things, right click to fly to them or take control of your own), **T** target the nearest body, **'** smart target (**Insert** enemy, **Home** dock, **Shift+Home** gate, **End** work, **Enter** what needs you, **Backspace** last), **/** find, **1-9** favourites (Ctrl keeps), **mouse wheel** zoom, **F7** renames what you fly (others: the pencil in the fleet list), **B** blueprint editor (undo, redo, mirrored drawing; a working Fabricator Mk3 opens a 101 x 101 grid with shape, select and copy tools and reusable modules), **Y** shipyard (order ships; plan their production down to ores, with what holds it back; refit, dismantle or pack craft docked there), **F** fleet list (pick which ship to fly), **F6** quicksave, **F9** quickload, **Esc** pause menu (save, load, settings, quit). Every key and controller input can be rebound in Settings → Controls; Settings also has text size and colourblind-safe colours. With a controller, A chooses and B goes back in menus, and Back (or `) moves into the open panel. The game opens on a title screen (Continue, New Game, Load, Settings, Quit); New Game asks for a name and a seed (the same seed gives the same world) lets you choose a race (or make your own) and the starting food and water (Lean, Standard, Generous), and offers a goal list for new players (survey, land, mine, refine, automate, build, design) in the HUD; loading a save shows where you left off (craft in trouble or waiting, research you can buy, contracts), which Settings can turn off; saves are kept in slots with timed autosaves. Sound: your ship's engines, docking, mining and warp, fights near you, alerts told apart by ear, the editor and interface, and music that turns tense or fierce when danger comes (captions in Settings) (volumes in Settings, F2). Closing the window autosaves, and Continue resumes the newest save (see `docs/08_SAVE_FORMAT.md`). Bodies are solid and have local gravity: near one, a ship left alone falls (hold brake to hover), touching it lands, and thrusting away lifts off. Craft over 15 parts need crew (1 per 10 parts) living in habitats, fed with food (from farms) and water (from ice), or robots (robot bays, power only); move crew between docked craft in the cargo panel. Most workhorse parts come in Mk2, Mk3 and Mk4 (twice, three and five times Mk1), unlocked by research; part cards compare each tier with the one before, the editor's upgrade button swaps every part for the best tier researched, and the shipyard upgrades a docked craft in one refit. A defunct craft can be marked as a wreck from its menu or the fleet list (Clean up marks every defunct one): its crew go home and salvagers clean it up, your own wrecks first. Seek repair (fleet list or a craft's menu) sends a damaged craft to the nearest shipyard and back to its job. The stardate (years since the start, a year being one trip of Home around its star; year, day and time in its tooltip) is at the right of the Messages heading. Each seed gives its own year, 20 to 120 hours of game time by default (New Game, Advanced). Programs can have choices ("Destination", "Cargo": up to four stations, bodies or materials), picked in the Job panel each time a ship is given the program. A repair job (Job panel) sends a repair ship to your damaged craft, the worst first and through warp gates, restocking at a home station. Repair drones mend other craft too: the station or ship they're docked at (from its stock or their own), others docked there, or any damaged craft of yours within 150 m. Paint ships with the blueprint editor's Paint button (brush, eraser, line, rectangle, ellipse, fill, picker, swatches stamped or tiled, mirroring); a shipyard with a Paint Bay builds and repaints them for 1 kg of metal a changed cell, and painted parts are hidden in flight. Click any material (cargo panel, a shipyard's bill, the planner) for where it comes from: surveyed bodies holding it, what makes it and from what, who sells it, and what it's for. Crewed stations automatically ask for a day's food and water, and crewed ships top up when docked; recruit crew for food and water in the cargo panel. Past their ore, bodies can be mined as rock (or ice) until they're gone. Build a station with a warp gate part: its first jump (N while docked) opens a new star system and builds the twin gate there; jobs route through gates on their own. **R** research (labs make points; spend them to unlock Mk2/Mk3 parts, robot bays and warp gates). Chemical rockets (hydrogen + oxygen) and ion drives (hydrogen, research Electric propulsion) burn propellant from the ship's stock while they push; a dry drive stops. **O** power: craft docked together share one power pool; fuel generators burn fuel only for what solar and batteries can't cover; solar dims to 25% in a body's shadow; electrolysers split spare water into hydrogen and oxygen on spare power, and fuel cells burn them back into water for power; stations with generators ask for 12 hours of fuel; geothermal taps give steady power anchored on hot spots (shown as HOT once surveyed) or on bodies near their star; fission reactors (research Nuclear physics) burn fuel rods refined from uranium ore (on Cinder at home) and leave spent fuel that slag ejectors throw out; large solar arrays (stations only), stellar heat collectors (close to a star), methane from methane ice (generators and rockets), fusion reactors burning deuterium from isotope separators, and nuclear-thermal rockets. **L** laws and civilizations: a new system may belong to another civilization; your laws (respect claimed systems, no planet dismantling, organic crews only, armed gates) shape how they see you, and hostile ones raid your gate in their system (gate defense batteries help, with the Armed gates law); a destroyed far gate is sent through again from the near gate's stock. In the map, **G** shows the galaxy. **PageDown** contracts: civilizations offer deliveries, surveys and rescues for goods, goodwill, research or mining rights. Mass drivers anchored on a rocky or icy body move it to a new orbit, throwing its own rock; a rock or moon can also be moved to orbit another planet or gas giant in its system, and with a World warp engine any world, Home too, can be warped to another star system. Late in research, megastructures (an orbital ring, a space elevator, a solar swarm, an orbital dock) are built in stages from the menu bar, with materials brought by freight. Solar flares, meteor showers and comets come with a forecast (each can be turned off in the advanced options); ships with jobs shelter unless the fleet list says to keep working. **.** lists milestones. **\\** opens the message log, and names in panels can be clicked. The menu bar at the top opens every panel with the mouse (**F10** hides it). Very hostile civilizations may raid through your gates; a gate lock part lets you close a gate from the fleet panel. Ships docked to a station act as tugs: fly the station (fleet list) and they push it the way they face. Other systems have red, yellow or blue stars, and some hold exotic ore for Mk3 parts. Landing or bumping faster than 6 m/s damages parts (they work worse, and break off at 0); shipyards repair craft docked at them, and automated jobs go for repairs on their own. A survey job scouts unsurveyed bodies automatically. Home orbits a star with three other planets (rocky Cinder, the Giant with two moons, icy Rime) and an asteroid belt. Around Home, three asteroids hold iron ore, silicate and copper ore, the Moon holds iron ore and silicate, and Ice-1 holds ice (refined into water and fuel); Home itself has a little iron ore, silicate, copper ore and ice to mine (New Game, Advanced: None to Rich), though Home can't be dug away. Fly a ship within 2 km of a body to survey it, or 5 to 50 km with a sensor array (Mk1 to Mk4). Each body's rim is split into sites (marked on the rim close up) with their own ores: you survey the sites you can see, and mining jobs land on a surveyed site that holds their ore. Mining jobs deliver ore, freight jobs move goods between stations, and station refineries turn ore into metal, composites and electronics (plus slag, which hull plates and foundations use and the yard's slag ejector throws out above a 20 t reserve), so every ship material can be produced. Station designs are built as construction kits: load one onto a ship in the cargo panel, carry it, and deploy it (U) on a surface or in orbit. Stations can post requests (cargo panel) that serve-requests freighters fill automatically. Solar panels power thrusters, drills, refineries and fabricators; batteries store spare power, and docked ships recharge from their station (the HUD shows NO POWER when something can't run). See `docs/04_PHASES_AND_ACCEPTANCE.md`.

## Toolchain (found on this PC during Phase 0)

| Tool | Version / location |
| --- | --- |
| Godot .NET editor | 4.7.2-stable mono, `C:\dev\Tools\Godot\Godot_v4.7.2-stable_mono_win64.exe` |
| C# SDK used by project | `Godot.NET.Sdk/4.7.2`, target `net8.0` |
| Pixelorama | `C:\dev\Tools\Pixelorama\Pixelorama.exe` |
| Renderer | Compatibility (`gl_compatibility`), nearest-neighbor texture filtering for pixel art |

## First-time setup

1. Optional but recommended: set a user environment variable so VS Code tasks can find Godot without a hard-coded path:
   ```powershell
   [Environment]::SetEnvironmentVariable('GODOT4', 'C:\dev\Tools\Godot\Godot_v4.7.2-stable_mono_win64.exe', 'User')
   ```
   Restart VS Code/terminals afterwards. Optionally do the same for `PIXELORAMA`.
2. From this folder, run the bootstrap check (build, headless smoke test, local `git init`):
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\tools\setup\Phase0-Setup.ps1
   ```
   Add `-Commit` to also make the local baseline commit. No remote is created or pushed.
3. Open the project in the Godot editor (Project Manager > Import > this folder's `project.godot`) and press **F5**. You should see a dark starfield with a "Phase 0 bootstrap OK" label.

Controls are Godot input actions (see `scripts/core/InputActions.cs`): rebind them by defining the same action names in Project Settings → Input Map. A gamepad works too (right trigger thrust, left stick turn, left trigger brake).

## Export

`export_presets.cfg` has a Windows Desktop preset that packs the `data/*.json` files. Export from the Godot editor (Project → Export) or with `godot --headless --path . --export-release "Windows Desktop" builds/windows/Starjux.exe`. The `builds/` folder is git-ignored. This needs Godot's export templates (4.7.2 mono).

Release check (#140): copy `builds/windows` to a folder outside the repository and run `Starjux.exe --log-file <somewhere>/export.log`. The log must say `[Audio] 44 of 44 sounds found` and show no errors; the title screen shows the version in its corner. An exported game has no loose art or sound files (only `.import` files point into the pack), so the game loads them with `ResourceLoader`, never from disk. The version is set once in `project.godot` (`application/config/version`); the exe's `file_version` and `product_version` in `export_presets.cfg` are its numbers with a `.0` (a test checks they match).

Player files live in `%APPDATA%\Godot\app_userdata\Starjux`. The first time Starjux runs it copies saves, designs, races and settings from the folder the game used before it had a name (`...\app_userdata\SpaceAutomationSandbox`), never overwriting, and leaves that folder as it was.

## Benchmarks

`dotnet run -c Release --project tools/Benchmarks` times the simulation with 10 to 10,000 automated ships. Results and how to read them are in `docs/09_BENCHMARKS.md`.

## Daily loop

```powershell
dotnet build SpaceAutomationSandbox.csproj   # or Ctrl+Shift+B in VS Code (the root also holds a .sln, so name the project)
dotnet test tests/Simulation.Tests   # pure C# simulation tests (VS Code task: test)
# Godot: F5 to test
git status --short    # review, then commit/push only when you decide to
```

VS Code: open **this folder only**. Tasks: `build`, `test`, `godot: open editor`, `godot: run main scene`. Launch config "Play main scene (debug C#)" attaches the C# debugger. Recommended extensions are listed in `.vscode/extensions.json`.

## Layout

```text
scenes/        main, ui, visuals (views only; never the source of truth)
scripts/       core, simulation, construction, logistics, physics, save
data/          parts, materials, recipes, blueprints (data-driven definitions)
art_source/pixelorama/   editable .pxo sources
assets/art/              exported .png used by the game (+ assets/ASSET_MANIFEST.md)
tools/         setup, art and VS Code template (tools/vscode -> .vscode) scripts
tests/         pure C# xUnit tests for scripts/simulation (no Godot runtime)
docs/          vision, architecture, setup, phases, decision log
```

## Art pipeline

Draw in Pixelorama, save the `.pxo` under `art_source/pixelorama/<group>/`, export the PNG with the same name to `assets/art/<group>/`, and record it in `assets/ASSET_MANIFEST.md`. `tools/art/Check-ArtPairs.ps1` reports missing or stale exports.

Ship parts are 16×16 pixel art per 2 m cell (rotation 0 faces up). `python tools/art/make_part_art.py` regenerates their sources; `python tools/art/export_art.py` exports changed sources with Pixelorama's command line (`--all` for everything) and checks each PNG against its source. Godot imports the PNGs the next time the editor or `--import` runs.

Celestial bodies (#71–#74): `python tools/art/make_body_art.py` draws their tiles and markers, drawn in the game by `assets/shaders/body.gdshader`. To look at one: `-- --new-game --view-body=Cinder --view-bearing=45 --zoom=0.5 --survey-all --dig` (test craters, nothing saved).

Swarms (#30): Fleet panel (F), Swarms. To look at one: `-- --new-game --demo-swarm=5000 --open-swarms` (cheats; nothing saved).

Combat (#84): `-- --new-game --demo-raid --zoom=1.2` puts you in a gunship facing a raid (cheats; nothing saved).
## Rules for agents

See `AGENTS.md` and `docs/06_DECISION_LOG_AND_OPEN_QUESTIONS.md`. Proposals in the docs aren't requirements until they're logged as decisions.
