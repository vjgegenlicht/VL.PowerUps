# VL.PowerUps

A collection of [vvvv gamma](https://visualprogramming.net) editor extensions with navigation and UI abilities that will give you quad damage.

> **Please note:** These are my personal workspace tools. I develop them with Claude, without further code inspection. My only focus is prototyping my own work environment, and I'm happy to share it with everyone. Use it at your own risk, and keep backups of your patches.

Requires vvvv gamma 8.0 or newer.

## Start

Add `VL.PowerUps` to the dependencies of a document. The power-ups run while that document is open. Then press `Alt+W` to see them all.

## Power-ups

- **Minimap** (`Alt+M`): the whole active patch, with a heatmap of node timings
- **Tab Deck**: the open tabs as small pictures
- **Fast Travel** (`Ctrl+Tab`): jump to any process node of the running application and back
- **Save Point**: the documents with unsaved changes
- **Respawn**: brings back what vvvv saved on its own
- **Cooldown**: a timer for work and breaks
- **Playtime**: when you patched, and on what
- **High Score**: records and achievements
- **Live View**: events, nulls and what doesn't run

While you draw a link:

- **Radar** (hold `Ctrl+Shift`): snaps to matching pins in the direction you drag
- **Link Portal** (hold `Ctrl+Alt`): takes the link along into nested patches

## License

LGPL-3.0-only
