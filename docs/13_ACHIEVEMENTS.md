# Achievements (#189)

Every milestone (scripts/simulation/SectorState.Milestones.cs) is an achievement. Once reached in any game it is earned for good, kept in
`user://achievements.json` (never in a save). Runs started with command-line flags (dev and test runs) keep theirs for the run only.

## For the Steamworks page (#169)

Each achievement's API name is `ACH_` and its milestone id in capitals. Its icons are `assets/art/achievements/<id>.png` (earned) and
`<id>_locked.png` (not yet), 64x64, drawn by `tools/art/make_achievement_art.py`. None are hidden. The game unlocks them through
`IAchievementPlatform` (scripts/save/AchievementStore.cs); a Steam implementation of it, set in `Main._platform`, is all #169 needs to add.
When it is first set, everything already earned is sent too.

| API name | Name | Description | Icon |
|---|---|---|---|
| `ACH_AUTOMATED` | First automated ship | Give a ship a job. | `automated.png` |
| `ACH_SHIPS_10` | Ten ships | Build a fleet. | `ships_10.png` |
| `ACH_RESEARCHED` | First technology | Run a research lab and unlock something. | `researched.png` |
| `ACH_NEW_STAR` | Another star | Jump through a warp gate. | `new_star.png` |
| `ACH_STARS_5` | Five star systems | Intergalactic Empire. | `stars_5.png` |
| `ACH_CONTACT` | First contact | Meet your first civilization. | `contact.png` |
| `ACH_FRIEND` | A friend among the stars | Reach Friendly status with another Civilization. | `friend.png` |
| `ACH_TRADE` | Traders | Earn goodwill by trade or gifts. | `trade.png` |
| `ACH_VICTORY` | First victory | Defeat an enemy ship. | `victory.png` |
| `ACH_LIFE` | Life! | Find a living world. | `life.png` |
| `ACH_THRIVING` | A thriving world | Find a living world that thrives, or help one to. | `thriving.png` |
| `ACH_SWARM_1000` | A swarm of a thousand | Grow one swarm to 1,000 ships. | `swarm_1000.png` |
| `ACH_SHIPS_1000` | A thousand ships | Ships and swarms together. | `ships_1000.png` |
| `ACH_GIANT_SHIP` | A giant ship | Fly a ship of 200 parts. | `giant_ship.png` |
| `ACH_FUSION` | A star in a bottle | Build a fusion reactor. | `fusion.png` |
| `ACH_ANTIMATTER` | Antimatter | Hold some in containment. | `antimatter.png` |
| `ACH_QUANTUM` | Quantum jump | Jump across a system. | `quantum.png` |
| `ACH_DISMANTLED` | A world dismantled | Mine a body away completely. | `dismantled.png` |
| `ACH_MEGASTRUCTURE` | Builder of worlds | Finish a megastructure. | `megastructure.png` |
| `ACH_MOVED_WORLD` | Mover of worlds | Move a world to a new orbit. | `moved_world.png` |
| `ACH_COLONY` | A new home | Found a colony. | `colony.png` |
| `ACH_GARDEN` | A garden world | Bring a colony's world to 80% habitability. | `garden.png` |
| `ACH_PRECURSORS` | Those who moved their star | Follow the precursor trail to its end. | `precursors.png` |
| `ACH_NANO_BLOCK` | Smaller inside | Design a nano block in the ship builder. | `nano_block.png` |
| `ACH_REPLICATOR` | Copies of copies | Have a swarm build a copy of itself. | `replicator.png` |
| `ACH_CAPTURED` | Prize ship | Board and capture an enemy ship. | `captured.png` |
| `ACH_LIFEBOAT` | Back from the brink | Get away in a lifeboat when your ship is lost. | `lifeboat.png` |
| `ACH_STARLIFTED` | Star lifter | Lift matter off a star. | `starlifted.png` |
| `ACH_MOVED_STAR` | Mover of stars | Push a star's system into another's. | `moved_star.png` |
| `ACH_WORMHOLE` | A door held open | Anchor a wormhole. | `wormhole.png` |
| `ACH_ONEILL` | A world inside | Settle an O'Neill cylinder. | `oneill.png` |
| `ACH_DYSON` | A star in a shell | Finish a Dyson sphere. | `dyson.png` |
| `ACH_MILLION` | A million souls | Have a million people (or machines) in your colonies. | `million.png` |
| `ACH_TYPE_ONE` | Type I | Make 100 MW of power: a world's worth. | `type_one.png` |
| `ACH_TYPE_TWO` | Type II | Make 2 GW of power: a star's worth. | `type_two.png` |
| `ACH_TYPE_THREE` | Type III | Make 40 GW of power: a galaxy's worth. | `type_three.png` |
| `ACH_UNITED` | One galaxy | Have every civilization you've met friendly at once (at least 3). | `united.png` |
| `ACH_BEAT_DISMANTLE` | Planet breaker | Win the scenario: dismantle a planet in 50 hours. | `beat_dismantle.png` |
| `ACH_BEAT_TYPE_ONE` | Power rush | Win the scenario: Type I in 20 hours. | `beat_type_one.png` |

Adding one: add the milestone, add its icon to `BADGES` in the art tool, run it and `export_art.py`, and add its row here (a test checks all three).
