<p align="center"><img src="icon.png" width="160" alt="A pixel cup with a heart and an arrow going up"></p>

<h1 align="center">VL.PowerUps</h1>

<p align="center">A collection of <a href="https://visualprogramming.net">vvvv gamma</a> editor extensions with navigation and UI abilities that will give you quad damage.</p>

<p align="center"><img src="docs/images/live-view.png" width="640" alt="Live View: pulses run along the links of a patch"></p>

> **Please note:** These are my personal workspace tools. I develop them with Claude, without further code inspection. My only focus is prototyping my own work environment, and I'm happy to share it with everyone. Use it at your own risk, and keep backups of your patches.

## Get started

1. Get vvvv gamma 8.0 or newer.
2. Install the NuGet `VL.PowerUps` and add it to the dependencies of your document.
3. Press <kbd>Alt</kbd>+<kbd>W</kbd> to see all power-ups.

## Power-ups

| | |
|---|---|
| **Minimap** <kbd>Alt</kbd>+<kbd>M</kbd><br>The whole patch, like the map in a strategy game.<br><br><img src="docs/images/minimap.png" width="400" alt="Minimap"> | **Heatmap**<br>A mode of the Minimap. Shows which nodes take the most time.<br><br><img src="docs/images/heatmap.png" width="400" alt="Heatmap in the Minimap"> |
| **Fast Travel** <kbd>Ctrl</kbd>+<kbd>Tab</kbd><br>Jump to any process node of the running application.<br><br><img src="docs/images/fast-travel.png" width="400" alt="Fast Travel"> | **Tab Deck**<br>Your open tabs as small pictures.<br><br><img src="docs/images/tab-deck.png" width="400" alt="Tab Deck"> |
| **Radar** hold <kbd>Ctrl</kbd>+<kbd>Shift</kbd> while drawing a link<br>Snaps to matching pins in the direction you drag.<br><br><img src="docs/images/radar.png" width="400" alt="Radar"> | **Link Portal** hold <kbd>Ctrl</kbd>+<kbd>Alt</kbd> while drawing a link<br>Takes the link along into nested patches.<br><br><img src="docs/images/link-portal.png" width="400" alt="Link Portal"> |
| **Save Point**<br>What changed since you last saved.<br><br><img src="docs/images/save-point.png" width="400" alt="Save Point"> | **Respawn**<br>Brings back what vvvv saved on its own.<br><br><img src="docs/images/respawn.png" width="400" alt="Respawn"> |
| **Playtime**<br>When you patched, and on what.<br><br><img src="docs/images/playtime.png" width="400" alt="Playtime"> | **High Score**<br>Records and achievements for patching.<br><br><img src="docs/images/high-score.png" width="400" alt="High Score"> |
| **Cooldown**<br>A timer for work and breaks. When time is up, your nodes take a break too.<br><br><img src="docs/images/cooldown.png" width="260" alt="Cooldown"> | **Live View**<br>Events, nulls and what doesn't run, right in the patch. The picture is at the top.<br>Switch it on with the pulse button in the Minimap. |

Everything else is in the [manual](docs/Manual.md): shortcuts, settings and how to build it.

## License

[LGPL-3.0-only](COPYING.LESSER)
