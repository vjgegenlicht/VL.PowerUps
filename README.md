# <img src="icon.png" width="40" alt=""> VL.PowerUps

Power-ups for the patch editor of [vvvv gamma](https://visualprogramming.net): small extensions that make patching easier and more fun. They run inside the editor and add nothing to your patches.

Requires vvvv gamma 8.0 or newer.

## Power-ups

<kbd>Alt</kbd>+<kbd>W</kbd> opens the **power-ups**: one slot for each that has a window. Press the key in the corner of a slot, click it, or go there with the arrow keys and <kbd>Enter</kbd>. An orange dot marks what is open. That is the one shortcut to remember.

| Power-up | Shortcut | What it does |
|---|---|---|
| Minimap | <kbd>Alt</kbd>+<kbd>M</kbd> | Shows the whole active patch, like the map in a strategy game. The frame is the part you see right now. |
| Tab Deck | | Shows the open tabs as small pictures, grouped by document, and closes the ones you no longer use. |
| Fast Travel | <kbd>Ctrl</kbd>+<kbd>Tab</kbd> | Jumps to any process node of the running application and back, without leaving a trail of tabs. |
| Save Point | | Lists the documents with unsaved changes, says how much changed, and saves or resets them. |
| Respawn | | Brings back what vvvv saved on its own, for example after a crash: for one document or a whole project folder. |
| Cooldown | | A timer for work and breaks, with five watch faces. When the time is up, your nodes take a break. |
| Playtime | | Tells when you patched and on what, from the times of vvvv's own backups. |
| High Score | | Counts how far your mouse travels, what you place and what you regret, with records and achievements. |
| Live View | the pulse button in the Minimap | Shows events, nulls and what doesn't run in the patch. |
| Summon | <kbd>Tab</kbd> in the patch, <kbd>Shift</kbd>+<kbd>Tab</kbd> at the selection | A node browser: type a few letters and the node, IO box or pin is there. |

Three more are tools for the link you are drawing. **Hold the keys and they are there, let go and they are gone.** Without the keys, drawing a link is what it always was.

| Tool | While you draw a link, hold | What it does |
|---|---|---|
| Radar | <kbd>Ctrl</kbd>+<kbd>Shift</kbd> | Snaps to matching pins in the direction you drag. |
| Link Portal | <kbd>Ctrl</kbd>+<kbd>Alt</kbd> | Takes the link along into nested patches and makes the pins on the way. |
| Combo | <kbd>Tab</kbd> | A ring around the mouse with what usually comes next. |

An empty shortcut means that there is none at first. You can give every power-up its own in the settings.

## Without the mouse

Open a power-up with its key, in the inventory or with a shortcut, and the keyboard is in its window. Open it with the mouse, and you just keep patching. If the window is open already, the same key leads into it, and from there it closes it. The Minimap is the exception: <kbd>Alt</kbd>+<kbd>M</kbd> only shows and hides it, <kbd>Alt</kbd>+<kbd>W</kbd> <kbd>1</kbd> leads into it.

These work in every window. A frame shows where you are:

| Key | Left hand | |
|---|---|---|
| <kbd>↑</kbd> <kbd>↓</kbd> <kbd>←</kbd> <kbd>→</kbd> | <kbd>W</kbd> <kbd>S</kbd> <kbd>A</kbd> <kbd>D</kbd> | Go to the next row or button |
| <kbd>Enter</kbd> | <kbd>E</kbd> or <kbd>Space</kbd> | Click |
| <kbd>Menu</kbd> or <kbd>Shift</kbd>+<kbd>F10</kbd> | <kbd>F</kbd> | The right-click menu, with the settings |
| <kbd>Tab</kbd> / <kbd>Shift</kbd>+<kbd>Tab</kbd> | | One after the other |
| <kbd>Page Up</kbd> <kbd>Page Down</kbd> <kbd>Home</kbd> <kbd>End</kbd> | | Scroll |
| <kbd>Esc</kbd> | <kbd>Q</kbd> | Back to the patch. A floating window closes |
| <kbd>F1</kbd> | | Shows the keys of the window |

Some windows have more:

| Window | Key | |
|---|---|---|
| Tab Deck | <kbd>X</kbd> or <kbd>Delete</kbd> | Close the tab. On the name of a document: all of its tabs |
| | <kbd>C</kbd> | Keep it open |
| | <kbd>R</kbd> | Bring back what was closed last |
| | <kbd>Ctrl</kbd>+<kbd>←</kbd> / <kbd>→</kbd> | Move the tab |
| Cooldown | <kbd>Space</kbd> or <kbd>E</kbd> | Start, pause, go on |
| | <kbd>→</kbd> / <kbd>←</kbd> | Work / break |
| | <kbd>↑</kbd> / <kbd>↓</kbd> | Longer / shorter |
| | <kbd>R</kbd>, <kbd>X</kbd> | The full time again, stop |
| Minimap | Arrows | Move the patch |
| | <kbd>Z</kbd> / <kbd>X</kbd>, or <kbd>+</kbd> / <kbd>−</kbd> | Zoom |
| | <kbd>M</kbd>, <kbd>F</kbd>, <kbd>G</kbd> | Next mode, filters, fog of war |
| | <kbd>1</kbd> to <kbd>4</kbd> | Filter banks. With <kbd>Ctrl</kbd> to save, with <kbd>Shift</kbd> for their menu |
| | <kbd>Tab</kbd>, <kbd>E</kbd> | Next match, or next definition. Open the definition |
| Fast Travel | <kbd>Ctrl</kbd>+<kbd>+</kbd> / <kbd>−</kbd> | Zoom. Letters are for searching there |
| | <kbd>Ctrl</kbd>+<kbd>Home</kbd> | To the root |
| Inventory | <kbd>F</kbd> | Settings of the slot |

Radar, Link Portal and Combo need a link in the hand, and that one is drawn with the mouse. Without it, [Summon](#summon) places and connects nodes.

## Settings

Choose **Power-up Settings** in vvvv's menu, the last slot in the power-ups, or **Settings…** in the right-click menu of a power-up. There is a page for each one:

- **Switched on**: a power-up you don't use can be switched off. Then its menu entry, shortcuts and window are gone, and it does nothing in the background. Switch it on again and it comes back.
- **Options**, for example after how long a tab is idle, or how the heatmap looks. They are valid at once, without a restart.
- **Shortcuts**: click a field and press the new keys, <kbd>Tab</kbd> included. Backspace removes them. The window warns when vvvv or another power-up already uses them.

Nothing changes before **OK**.

Everything is stored in your vvvv documents folder, `Documents\vvvv\gamma`: options in `VL.PowerUps.settings.json`, shortcuts in `VL.PowerUps.shortcuts.json`. **General** has a button that opens it. Several running vvvv can store there without losing each other's changes, but each reads the files only when it starts. If a file is damaged, the defaults are used, and the damaged one is kept next to it with the ending `.damaged`.

They follow one rule: **a power-up shows something only when you ask for it, or when something is out of the ordinary.** So buttons appear when you point at a window, and the windows leave when they are done or with <kbd>Esc</kbd>. Only the Minimap is meant to stay open. Dock another window if you want to keep it too.

### Minimap

- **Click or drag** on the map to move there, turn the **mouse wheel** to zoom the patch.
- It always shows the patch in the active tab.
- It opens in the top right corner of the patch. Move, resize or dock it like any other vvvv window; vvvv remembers its place.
- Frames in your patch become landmarks: the map shows their colors and titles.
- Pins, pads, IO boxes and what regions have on their borders have the same symbols as in the patch. Only the colors for inputs and outputs are added, because on the map the links are too thin to tell them apart.
- Markers show what matters in the patch:

| Marker | Meaning |
|---|---|
| Blue circle with a box | IO box that feeds a value into the patch |
| Green circle with a box | IO box that shows a result |
| Gray circle | Pad. With a box: IO box in the middle of the data flow |
| Blue square | Input pin of the patch itself |
| Green square | Output pin of the patch itself |
| Gray diamond, trapezoid or square on a region | Accumulator, splicer or simple border point |
| Orange triangle, pointing up | Warning |
| Red dot | Error |
| Pink dot | Runtime error |
| Outline | Selected. More than 40 selected elements are tinted instead |
| Violet glow | Edited within the last minute, or deleted there. It shows what lies outside of the frame, so that you find the way back. Point at the map to see all of it |

Warnings and errors use the colors of vvvv's theme, keep their size at any zoom and are never dimmed. Click one to go there. Where several are close together, the worst one is shown. They come from the same source as the outlines in the patch, so both always agree. In a large package they appear once vvvv has compiled it, which can take a while.

#### Definitions view

In the Definitions view of a document (<kbd>Alt</kbd>+<kbd>Shift</kbd>+<kbd>A</kbd>) the map becomes a table of contents. Groups inside other patches look the same.

- Every definition and group shows its name. Definitions have the letter vvvv uses: **P**rocess, **C**lass, **R**ecord, **I**nterface, **F**orward, **O**peration. Groups have a folder.
- The marker in front of a name is the worst warning or error anywhere inside, so you see where the problem is without opening anything. vvvv itself only passes errors on to the groups around them, the map does it with warnings too.
- **Double-click** a name to open its patch. Operations are patched right in the view, so there a click is enough.
- **Hover** a name to read it in full, with the number of errors and warnings inside. Where many are close together, names get shorter or only the letter is left.

#### Connect with the arrow keys

Start a link as usual. The map then marks every pin that accepts it, the same ones vvvv highlights in the patch: a dot is free, a ring has a link already. While the link hangs on the mouse:

The sign on the map names the node and the pin.

| Key | What it does |
|---|---|
| <kbd>→</kbd> / <kbd>←</kbd> | Carry the link to the next or previous pin. The mouse goes along, and the view too if the pin isn't well visible |
| <kbd>↓</kbd> | Connect to that pin. A click does the same |
| <kbd>Esc</kbd> | Cancel, and return to where you started |

The order is by distance only: the closest pin first, then further and further out. Nothing changes in the patch until you connect. This works with the map closed too, and with <kbd>Alt</kbd> held down. As soon as no link hangs on the mouse, the keys do what they always do in vvvv.

#### Snap by direction

Hold <kbd>Ctrl</kbd>+<kbd>Shift</kbd> while a link hangs on the mouse. The link then snaps to a matching pin **in the direction you drag**, and of those to the one **closest to the mouse**. Move further out and it goes on to the pins behind. More than 60° off the direction doesn't count.

- A pin outside of the view counts as being where its **arrow at the edge** is. Move the mouse to the arrow to take it. The amber arrow is where the link is. Gray arrows are pins outside of the beam: turn towards them and they become amber and get a name.
- **Aim on the map**: keep the keys held and move the mouse onto the Minimap. There the pin closest to the mouse is chosen, in any direction, and a click or letting go of the button connects.
- **Click**, let go of the button, or press <kbd>↓</kbd> to connect.
- <kbd>→</kbd> / <kbd>←</kbd> go on to the next best pin in the same direction, and back. It stays until you move the mouse a bit further.
- Let go of the keys and the link is back at the mouse.
- **The beam** has arcs to compare distances. The clearer one is where the mouse is. It is faint in the patch and stronger on the map.
- **The pins** that fit have a filled mark if they are free. If it is only a ring, the pin has a link already and connecting would replace it. The patch marks those in the beam, because vvvv highlights the others itself, and the map marks all of them. The chosen one is amber on the map and has a double ring in the patch.
- The view doesn't move, so the direction keeps its meaning.

vvvv itself uses <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+click while linking to end the link in a new splicer. That still works where no matching pin lies in the direction. If you need it more often, choose other keys in **Settings…**, for example <kbd>Alt</kbd>: click the field "Snap in the direction of the mouse" and press them.

#### Modes

Point at the map to see the round buttons at its bottom right (below it, if the window is tall enough). They switch what it shows. The button of a mode that is on stays visible:

- **Map**: everything above. The map lies like a sheet on a slightly different shade, so you see where it ends. Its faint **dots** are those of the patch editor, 80 apart and each fifth one stronger: the closer they are, the larger the patch. In a huge patch only each second, fourth and so on is there. The settings can turn them off.
- **Filter** (funnel): lights up what matches and dims the rest. See below.
- **Heatmap** (flame): shows the time each node takes per frame as clouds of heat, from blue to red. In the settings you can choose colored nodes instead. The three slowest nodes show their time. Regions include everything inside them, and a node counts for all instances of the patch together. Nodes that vvvv doesn't call stay gray.
- **Live** (pulse): turns on the Live View, in the patch and on the map. There you also see what happens outside of the view: a pulse runs along the link and lights up what it reaches, links with constant changes are stronger, a small ring is a null, and what doesn't run fades. See below.

<kbd>Alt</kbd>+<kbd>Q</kbd> goes from one to the next while the map is open.

- **Fog of war** (cloud): a switch of its own, it works together with the plain map. What you never looked at lies in the fog. What you looked at is clear, and after two days without a visit it slowly disappears again, until it is nearly gone after 45 days. A place counts as visited when the view rests there for a second and isn't zoomed out below 50 %. While the switch is off, nothing is remembered. The visits are in `VL.PowerUps.fog.json` next to vvvv's settings.

The scale adapts to the patch: it goes from the fastest to the slowest node and is shown below the map. It always covers at least a factor of 10, so that small differences don't look dramatic, and at most a factor of 1000. So the same color can mean different times in two patches.

In the Definitions view, each definition shows its **total time per frame**: all calls of all instances together, wherever they come from. A group shows the time spent in any of its definitions. If one of them calls another, that time counts once.

The heatmap listens to the same trace as the timing in vvvv's node tooltips. It measures only while the mode is on and the map is visible: switch back to the map, close or minimize the window, and it lets go of the patch completely. While it's on, expect roughly 0.1 to 0.2 ms per frame for 1000 nodes. Very short times are upper limits, because measuring takes a moment itself.

vvvv only builds that trace into patches that were opened once. So when you turn on the heatmap in a Definitions view, the map has vvvv compile the document's definitions again, the same way opening each of them would. That happens once, adds no undo step and doesn't change the file. They stay that way until vvvv is closed. Packages that vvvv runs precompiled have no trace, so they show no times.

#### Filter and step

The funnel button opens a menu, and so does a right-click on the map. It lists only what this patch contains, with the count:

- **Like the selection**: the type, library or name of what you selected in the patch
- Input boxes, output boxes, pads, inputs and outputs of the patch, regions, public channels, warnings and errors
- **Type**, for example every node and pad that has a `Vector3` somewhere
- **Library**, for example every node from `VL.Fuse`
- **Node**, by name

With a filter or the heatmap on, you can step from one match to the next. The patch scrolls there if needed and selects it, and a sign on the map shows its name.

| Key | With a filter | With the heatmap |
|---|---|---|
| <kbd>Alt</kbd>+<kbd>↑</kbd> / <kbd>↓</kbd> | Previous / next, row by row | Next slower / next faster |
| <kbd>Alt</kbd>+<kbd>Home</kbd> / <kbd>End</kbd> | First / last | Slowest / fastest |

#### Filter banks

Four numbered buttons at the bottom left keep filters for you. They show up when you point at the map, and the one in use stays visible. Above them are the keys.

- **Save**: turn a filter on and click an empty number. Without a filter, the click lets you choose one.
- **Use**: click the number or press <kbd>Alt</kbd>+<kbd>Shift</kbd>+<kbd>1</kbd> to <kbd>4</kbd>. The same again turns it off.
- **Replace**: add <kbd>Ctrl</kbd> to the shortcut, or right-click the number. There you can also empty it.

They are the same in all documents and stay after a restart. The keys can be changed in **Settings…** and only count while the map is open.

#### Step buttons

The buttons below the map do the same as the keys above. While you step through the heatmap its order holds still, although the times keep changing.

#### Performance

The map only draws when something changes. When nothing does, it costs a few microseconds per frame. While you edit a very large patch, redrawing is limited to about a tenth of the time. While you drag the frame, it follows the mouse at once; the patch editor, which takes much longer to draw, follows up to 60 times a second and gets at most about half of the time.

### Save Point

One row for each document with unsaved changes. The verdict comes from comparing it with the file on disk:

| Verdict | Meaning |
|---|---|
| Only moved | Things have other positions, nothing else |
| Nothing patched | vvvv updated the pins of some nodes, because their definition changed. That's why documents you never touched want to be saved |
| Small edit, Edited, Heavily edited | Up to 8, up to 50, or more nodes, pads and links that were added, removed or changed |

Point at a row to see its buttons.

- **Disk**: save this document. **Save all** saves every one in the list. When nothing is left, the window closes. vvvv has a shortcut for that as well: <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>S</kbd>.
- **Arrow**: go back to the file on disk. It asks first. You stay in the patch where you are, or get to the main patch if yours is gone with the reset. The row then offers to bring your changes back, until you edit the document again or close the window.
- **Click a row** to open the patch where most of the changes are. The tooltip lists all places.
- An amber bar marks what would hurt to lose: heavily edited documents, and those that were never saved.

It never saves or resets anything by itself, and keeps no history. It compares only while its window is open.

The list follows while you work: the bar of a document lights up with each edit, and the time of the last one is on the right. During a long drag the numbers are renewed every one or two seconds. If something else writes the file, version control for example, it is compared again.

**Patches from installed packages**, like help patches, have an amber bar and say **In a package**. vvvv doesn't ask about these when it closes, so your changes would just be gone. The disk saves a copy somewhere else. **Save all** leaves them alone, and those where vvvv only updated some pins while loading aren't listed.

### Respawn

vvvv saves every edited document on its own every few minutes, in `Autobackup` in your vvvv documents folder. Respawn finds those backups and puts one in place of your document.

**Document** shows the backups of the active document, the latest first, with your file in between: what is above it is newer. Each row says how much newer or older it is and what would be different.

**Project** looks through a folder and everything below. It lists the documents that have a newer backup, with a tick. Click the time to choose another version, or untick what you want to keep. Click the folder name to choose another folder; at first it is the one of the active document.

- An amber bar marks the suggestion: the latest backup, if it is newer than your file and has something else in it. If a document has unsaved changes, those are the latest and nothing is suggested. Backups that are damaged are skipped.
- The stable and the preview versions of vvvv have a folder each. Both are listed, and those from the other one say so, for example **from gamma-preview**. They are never suggested, and Respawn warns before it uses one: a document from a newer vvvv may not work in an older one.
- **What gets replaced is put aside first**, in a new folder like `Backups\2026-12-27 20-34-57` next to the document or in the project folder. Unsaved changes too: then there are two files, and the one on disk gets "(last saved)" in its name. If a copy can't be made, nothing is replaced.
- These versions are in the list as well, so you can always go back.
- **Undo** brings everything back as it was, until you edit one of the documents or close the window.
- vvvv loads open documents again by itself.
- A right-click opens the folders.

vvvv doesn't note which folder a backup came from. Respawn recognizes a document by its file name and the id inside. Two copies of the same document in different folders share both, so their backups are listed together. A document that was never saved has no file to replace; open its backup from the folder.

It reads the disk only while its window is open.

### Playtime

Helps you remember when you worked on what, for example to fill in a timesheet afterwards. It shows a month with one bar per day, colored by document, and the documents with their hours.

- **Click the month** to choose another one, or use the arrows next to it.
- **Click a day** to see its sessions: from, to, and the documents.
- **Click a tick** if a document isn't work. It fades in the days, so that you still see it, and stays that way in all months and after a restart. The documents that don't count are at the end of the list, where you can tick them again.
- **Right-click a document** to leave out everything that starts the same, for example all "HowTo" patches, also future ones. The same menu brings them back.
- **Click a name** to see only that document, with its share of the hours.
- **Copy as table** copies one line per session: date, from, to, hours, documents. Paste it into a spreadsheet. If you look at a single document, only that one is copied.
- **Breaks** at the bottom sets how long nothing may be saved within a session, 30 minutes at first.

How it counts: every five minutes vvvv saves all documents that were changed since the last time, together. So each backup means that someone worked on these documents shortly before. The time between two backups counts unless it is longer than a break, and five minutes count before the first one. Documents saved together share the time equally. Backups of the stable and the preview versions are put together.

It is an estimate:

- It sees only changes in patches. Thinking, testing, reading, C# and everything outside of vvvv are missing.
- Opening an old document can make a backup too, because vvvv updates its pins. That counts as five minutes.
- If you delete backups or turn off auto-backup, those days are empty.
- It knows documents only by their file name, not which project they belong to.

It reads only the names of the backups, and only while its window is open. Nothing leaves your computer.

### High Score

One panel with everything about your patching that nobody needs to know: how far the mouse, the wheel, the view and your links went, what you placed and deleted, what you deleted and then wanted back, how often you opened the node browser for nothing, your longest link, the node you can't stop moving, and 18 achievements. A hexagon fills up as you get closer. Point at it to see what it takes.

- A placed node is 10 points, a link 5, any other edit 1.
- A new achievement shows a small badge in the corner of the patch for a few seconds. There is an option to turn that off.
- It also counts while the panel is closed, and achievements unlock too. That costs a few microseconds per frame.
- **Right-click** to turn counting off, or to start over.
- It stores only sums and names of nodes, in `VL.PowerUps.highscore.json` next to vvvv's settings. Nothing leaves your computer.
- Distances on the screen are computed for 96 pixels per inch.

### Cooldown

A timer for work and breaks that you set by hand. **Choosing a time starts it**, like on an egg timer. When it's up, it counts how long ago that was until you start the next one.

With the mouse on it the controls appear. You can use them without looking, because only the direction from the center counts, all the way to the edges of the window:

| Where | What |
|---|---|
| Center | Start, pause, go on. When the time is up: start what comes next, with the last time you chose |
| Right | Work: 5 to 60 minutes, longer is higher up |
| Left | Break: 3 to 30 minutes, longer is higher up |
| Straight up | Reset: the full time again |
| Straight down | Stop |

You can also hold the button, slide along the times and let go. The mouse wheel goes to the next time, on the right for work and on the left for the break. If the mouse doesn't move, the controls leave again. In a flat window they are in a row, in a tiny one there is only the center.

Right-click for the rest:

- **Watch face**: **Cube** turns until the new time is on top, **Line** runs around the window, **Dots** has one for each minute, **Level** runs empty while you work and fills up in the break, **Digits** is only the time. All of them fit any window.
- **When the work time is up**:
  - **Subtle**: the edge of the patch glows for a few seconds.
  - **Mild**: a note at the top of the patch. Click it to start the break, and later the next work time.
  - **Forced**: the patch is closed until the break is over, in other tabs too. The break starts by itself. If you really have to go back, hold <kbd>Esc</kbd> or the mouse button for three seconds. Saving still works.
  - **Forced, but fun**: the same, with the silly nodes and the jokes of **Fun**.
  - **Fun**: the nodes fall down, go to sleep, float away, dance, or run from your mouse, and tell dad jokes about vvvv beta and gamma. One click or key and all are back where they were.
- **The break starts** by hand or by itself.

It can't cost you any work:

- What you see is a picture on top of the patch, in a window of its own. The document isn't touched, and your application keeps running.
- The click or key that ends the fun doesn't get to the patch. Shortcuts with <kbd>Ctrl</kbd>, like saving, do.
- Forced and Fun wait until you didn't touch mouse and keyboard for two seconds, and until vvvv is in front. They never start while you draw a link.
- If you click the fun away within ten seconds, you're busy. Then the next time only the edge glows.

### Combo

Start a link from an output and hold <kbd>Tab</kbd>. Around the mouse appears a ring with what is usually connected there, at most six suggestions. The most frequent one is straight below, the next ones at the lower right and left.

- **Move towards one and let go of the key**: the node is placed there, with the link. The direction is enough, you don't have to reach it. After a while your hand knows the way.
- **Tap** <kbd>Tab</kbd> instead of holding it, and the ring stays open. Then a click chooses.
- Let go in the middle, or press <kbd>Esc</kbd>, and only the ring closes. The link is still in your hand.
- One undo takes back the node and the link together.

- The suggestions come from a **dictionary** in the folder `habits`. It was made from published patches only: the libraries and help patches of vvvv, VL.Audio, VL.CEF, VL.OpenCV, VL.IO.OSC, VL.IO.WebSocket and VL.Fuse.
- For a node that isn't in there, it suggests what others connect to an output with that name.
- It only suggests what the document can use and where the types fit.
- It looks downwards only, from an output to the next node. IO boxes aren't suggested.
- vvvv draws some new nodes pale, for example **S+H** or **Switch**. They wait for a type, that's the same when you place them yourself.

**Add your own patches:** choose **Settings… > Combo > Dictionary: add patches…**. Choose files, a folder or the patch you're in, or drop them onto the window. You see what was found before anything is kept, then click **Add to my dictionary**. The ring uses it at once, and your habits count five times as much as the others.

- **Combo never reads your patches by itself**, only those you choose there. Nothing leaves your computer.
- A habit is only the names of two nodes and their pins, for example LFO, Phase, SineWave, Phase. No values, comments or file names.
- Nodes that aren't from a library the dictionary knows are marked **maybe private** and not ticked. Tick a library if it is a public one.
- The same patch counts only once, however often you add it.
- What you add is in `Documents\vvvv\gamma\VL.PowerUps.combo.tsv`. Delete the file to start over.

**Share it:** **Show my file** opens the folder. Copy the file into the folder `habits` of this package under another name. Combo reads every `.tsv` there and adds them up, so each person can have a file of their own. It is plain text with one habit per line, sorted: in how many patches it is, node, category, output, next node, its category, input, kind. Look through it before you give it away. All of it together loads in about 20 ms, when you open the ring for the first time.

### Summon

A node browser that is drawn into the patch. It works next to vvvv's own one, or in its place.

Press <kbd>Tab</kbd> in a patch, type, press <kbd>Enter</kbd>. What is chosen shows up in the patch before you take it, with its pins and links.

**It depends on what is under the mouse:**

| Mouse on | |
|---|---|
| an empty place | Places it there. |
| a link | Puts it into the link. Lists only what fits at both ends. |
| a node | Puts another one in its place. Its other versions come first. Links stay if the pins have the same name, others move to a free pin that fits. |
| a link in the hand | Connects it. From an output, tap <kbd>Tab</kbd> for the ring of [Combo](#combo) and start to type. From an input, <kbd>Tab</kbd> opens it directly. |

<kbd>Backspace</kbd> in the empty field forgets about the link or node, and just places.

**What you can type:**

| Text | |
|---|---|
| `damper`, `skia circle`, `ks`, `keyboradstate` | A node. Initials and typos are fine. |
| `0.5` `12` `1,2,3` `#f80` `"text` `C:\folder` `true` | An IO box with that value. Several numbers can be a vector or a spread. |
| `float` `bang` `color` `spread string` | An IO box. <kbd>Tab</kbd> or a click on the switch changes between one value and a spread. |
| `float Speed` `float 0.5` | An IO box with that label or value. |
| `input Speed` `output Result` `pad Position` | A pin or pad with that name. |
| `node Foo` `process Foo` `class Foo` `record Foo` | A new definition. `node` also places one of it. |
| `// text`, or a web address | A comment. |
| `fuse` | A library, see below. If the document doesn't use it yet, it can be added. |
| `>texture` `<spread blur` | Only nodes with an output (`>`) or an input (`<`) of that type, alone or with a name. |

**Without the mouse:** select a node, an IO box or a link and press <kbd>Shift</kbd>+<kbd>Tab</kbd>. It opens right there, for what comes after it. <kbd>Shift</kbd>+<kbd>Tab</kbd> again goes to the next place. What you place gets selected, so the same key goes on from there. With nothing selected the node goes to a free place in the middle. Everything that can be clicked has a key too, and the left hand can do it alone. Hold <kbd>Ctrl</kbd> or <kbd>Alt</kbd>, and the keys show up at the bottom.

**Keys:**

| Key | Left hand | |
|---|---|---|
| <kbd>Enter</kbd> | <kbd>Alt</kbd>+<kbd>E</kbd> | Takes it. |
| <kbd>Shift</kbd>+<kbd>Enter</kbd> | <kbd>Alt</kbd>+<kbd>Shift</kbd>+<kbd>E</kbd> | Takes it and goes on: the next node is connected to this one. |
| <kbd>Ctrl</kbd>+<kbd>1–9</kbd> |  | Takes that line. |
| <kbd>↑</kbd> <kbd>↓</kbd> | <kbd>Alt</kbd>+<kbd>W</kbd> <kbd>Alt</kbd>+<kbd>S</kbd> | Up and down. In the empty field, ↑ on the first line brings back what you typed the last time. |
| <kbd>Ctrl</kbd>+<kbd>↑</kbd> <kbd>Ctrl</kbd>+<kbd>↓</kbd> | <kbd>Alt</kbd>+<kbd>Shift</kbd>+<kbd>W</kbd> <kbd>Alt</kbd>+<kbd>Shift</kbd>+<kbd>S</kbd> | To the previous or next section. |
| <kbd>←</kbd> <kbd>→</kbd> | <kbd>Alt</kbd>+<kbd>A</kbd> <kbd>Alt</kbd>+<kbd>D</kbd> | All, ★, Process, Operation, Type, Region, New. A type is a class, record or interface, these are its members. New is everything that is no node. |
| <kbd>Tab</kbd> |  | Goes into the library or category that is offered. With an IO box: one value or a spread. |
| <kbd>Backspace</kbd> | <kbd>Alt</kbd>+<kbd>Q</kbd> | One step back. Backspace does that once the field is empty. |
| <kbd>Shift</kbd>+<kbd>Tab</kbd> | <kbd>Alt</kbd>+<kbd>C</kbd> | The next place for the node: after each output, instead of the node, before each input, on its own. Places where nothing fits are skipped. With Alt+Shift+C the other way round. |
| <kbd>Alt</kbd>+<kbd>1–9</kbd> |  | Switches a label on or off. |
| <kbd>Alt</kbd>+<kbd>Shift</kbd>+<kbd>1–9</kbd> |  | Removes a label. |
| <kbd>Alt</kbd>+<kbd>0</kbd> |  | All labels off, and back on again. |
|  | <kbd>Alt</kbd>+<kbd>R</kbd> | Brings back what you typed the last time, at any moment. |
| <kbd>Ctrl</kbd>+<kbd>D</kbd> |  | Makes the node a favorite, or not any more. |
| <kbd>Ctrl</kbd>+<kbd>Space</kbd> |  | Chooses several nodes, also from different searches. Enter then places them all in a row. |
| <kbd>Ctrl</kbd>+<kbd>A</kbd> |  | Chooses all that were found. Again: none. |
| <kbd>Ctrl</kbd>+<kbd>F</kbd> |  | More filters: advanced, experimental and obsolete nodes, and types of pins. |
| <kbd>F2</kbd> <kbd>F3</kbd> <kbd>F4</kbd> |  | Advanced, experimental, obsolete nodes on or off. |
| <kbd>Ctrl</kbd>+<kbd>Backspace</kbd> |  | Empties the field. |
| <kbd>F1</kbd> |  | Opens the help patch of the node. |
| <kbd>Ctrl</kbd>+<kbd>Enter</kbd> |  | Opens vvvv's node browser with the same text. |
| <kbd>Esc</kbd> |  | Closes it. |

- **Instead of vvvv's node browser**: switch on **Use it instead of vvvv's node browser** in the options. Then a double-click on an empty place, a link or a node opens it too, and so does typing with a link in the hand. Double-clicks on IO boxes and with the right button stay with vvvv. It's off at first.
- **Labels**: type `fuse` and press <kbd>Enter</kbd>, and it only looks in VL.Fuse. The library leaves a label below the field. Click it to switch it off and on, with its × you remove it. Several labels that are on add up. Go into a folder and the label goes along, so the next time you start where you left off. If you'd rather start with all nodes, choose that under **It opens** in the options. Up to six labels are kept, also when vvvv closes. A document that doesn't use the library doesn't show its label.
- **Nothing gets lost behind a label**: what fits but isn't in it comes below, under **Elsewhere**.
- **Favorites**: nodes with a star come first before you type, higher in a search, and the ★ tab lists only them.
- **Advanced, experimental and obsolete nodes** are hidden at first, as in vvvv. That's more than half of all nodes. The last lines of the list tell how many there are, and switch them on. They are listed anyway if little else is found, if you typed the whole name, or if you took one before.
- **Look around**: a library or category lists what is in it, step by step like folders.
- **New libraries**: when a library arrives, its nodes are in the list at once, even while it is open. It is on top with the mark **new** until you use it. Installed libraries the document doesn't use come below, and <kbd>Enter</kbd> adds one. Those that aren't installed are listed last when you type their name, and are only downloaded from nuget.org after a second <kbd>Enter</kbd>. The order of its nodes comes from their names, and from what you take. What usually follows them comes from the dictionary of [Combo](#combo), which only changes when someone adds patches to it.
- **All nodes of a category**: inside a category, the first line is **Place all**. It puts them into the patch in rows, one block for each category below it, at most 200, without the advanced ones. One undo takes them back. They run as soon as they are placed, so be careful with nodes that write files or open devices. Members of types are only included when you look at **Type**.
- **The order** comes from how well the text fits, how often a node is used in the dictionary of [Combo](#combo), and how often you took it here.
- **Before you type** it shows what usually comes next, and what you took lately.
- **In a patch that only holds definitions** it only offers new definitions, groups and the like.
- **What it can't do**: choosing between overloads of a node. It takes the one vvvv would take, <kbd>Ctrl</kbd>+<kbd>Enter</kbd> lets you choose.
- What you took is counted in `Documents\vvvv\gamma\VL.PowerUps.summon.json`: names of nodes, how often and when. Labels, stars and filters are in `VL.PowerUps.summon.view.json` next to it. Delete a file to start over.

A search mostly takes 1 to 4 ms with 13,000 nodes (CoreLib, Skia, Stride and Fuse), and up to about 20 ms with a link, because then it checks types. The nodes are read once, in the background when you open it for the first time, which takes about a second. After that only what you edit is read again. While it is closed, it only looks at which key was pressed.

### Tab Deck

- The deck adapts to its window and to the number of tabs: the pictures get smaller until all tabs fit, and in the end only the names are left. It scrolls only if even those don't fit.
- **Click** a picture to go to that tab, which closes the deck unless it is docked. **Drag** it to reorder tabs within the same pane. Near the upper or lower edge the deck scrolls along.
- Tabs you haven't looked at for a while fall **asleep**: they fade and have a **Zz**. These are exactly the ones **Close idle** would close, and pointing at that button outlines them. Pinned tabs stay awake, and so does the last tab of a document that would close with it. The clock stands still while you're away from the computer.
- **Without pictures**: switch off **Show pictures** in the right-click menu. Then there are only buttons with the names, below the name of their document.
- **The pictures** are miniatures in vvvv's own look, drawn the same way for every patch: nodes, links, frames in a soft tint of their color, and comments as lines. A simple patch has a few marks and a lot of space, a complex one is packed. Nothing gets darker than a medium gray, so dark frames and dense patches stay calm.
- **Every file has its own headline.** If only its main patch is open, the picture below has no name of its own. In a list without pictures such a file is just one button.
- **Close idle** appears when there are tabs you haven't used for 30 minutes, and closes them. The time is always at the bottom. Click it or right-click to change it, from 5 minutes to 2 hours. It is remembered. Nothing closes by itself.
- **Pin** a tab to protect it.
- The round arrow appears after you closed something, and brings it back. A right-click has a command to sort the tabs by document.

Closing the last tab of a document can also close the document, which stops what it runs. So **Close idle** always leaves one tab of such a document open.

Pins and the chosen time are forgotten when vvvv closes.

### Fast Travel

Gets you from the root of an application into any nested patch and back.

There are four views to look around in. <kbd>Ctrl</kbd>+<kbd>1</kbd> to <kbd>Ctrl</kbd>+<kbd>4</kbd> or the buttons that appear when you point at the window switch between them, and all of them stay at the same place:

| View | How it shows the application |
|---|---|
| **Cascade** | Fans out from the root to the right, like the Finder of vvvv beta. Moving on zooms in there |
| **Columns** | One column for each patch on the way |
| **Tree** | Everything below each other, nested patches indented. <kbd>Shift</kbd>+<kbd>→</kbd> opens or closes all levels inside |
| **Map** | Each patch is a box with the patches inside it, down to any depth |

In Cascade and Map the **mouse wheel** zooms and **dragging** moves. In Tree, <kbd>Ctrl</kbd>+wheel zooms. A red dot or frame means there is an error somewhere in there, orange shows where you are.

- **Type** to search at once. It finds patches, and the nodes, pads, IO boxes and comments inside them. One letter and a space in front limits it: `n` nodes, `p` pads, `i` IO boxes, `c` comments. So `c todo` finds each comment with "todo".
- It opens where you left its window. There is an option to have it **large, over the patch** instead.
- With several words the last one is the name, the others are on the way: `mixer lfo` finds each LFO inside a Mixer. <kbd>Tab</kbd>, or the button next to the field, switches between everywhere and only inside the patch you are in. The views show the hits in their own way: Cascade and Tree shrink to them, Map highlights them.
- You arrive at exactly the instance you chose, so its values show up. On the way up, the node you come from is selected.
- Tabs that were only opened to travel close again. The last two stay, and those where you changed something. **Keep the tabs I pass** in the right-click menu turns that off, also for the next time.

| Key | What it does |
|---|---|
| <kbd>Ctrl</kbd>+<kbd>Tab</kbd> | Open the window. Pressed again in there: to the previous patch |
| <kbd>Ctrl</kbd>+<kbd>1</kbd> to <kbd>Ctrl</kbd>+<kbd>4</kbd> | Cascade, Columns, Tree, Map |
| <kbd>←</kbd> <kbd>→</kbd> <kbd>↑</kbd> <kbd>↓</kbd> | Look around. In search results, <kbd>→</kbd> shows the surroundings of the hit |
| <kbd>Home</kbd> | Select the root |
| <kbd>Enter</kbd> or double-click | Go there |
| <kbd>Esc</kbd> | Clear the search, then close the window |

**Back** and **Root** can have shortcuts of their own, which work without the window. Set them in the settings.

Patches from precompiled packages aren't listed, because vvvv doesn't have them open.

It looks at each definition once, no matter how often it is used, and after an edit only at what changed. In a test project with 3000 patches and 11,750 placed nodes a search took up to 4 ms and drawing between 0.3 and 3 ms, depending on the view. With the window closed it only remembers where you are.

### Link Portal

Carries a link into nested patches. The pins and links on all levels in between get made at once, and the result is an ordinary patch.

1. Start a link from a pin or an IO box and **hold** <kbd>Ctrl</kbd>+<kbd>Alt</kbd>. The patch goes dim, and the nodes you can go into light up blue. The one under the mouse is orange and says where it leads, also if that is another document.
2. **Click a node** to go in, with the link still in your hand. Repeat that to go deeper.
3. Let go of the keys and drop the link in there:
   - on one of the highlighted pins. The arrow keys go from one to the next, the closest first.
   - on **empty space**: that makes a new pin. With <kbd>Shift</kbd> there is a pad as well. The new pins get the type of the link.

- To get out again, hold the keys and click **Back out**, or press <kbd>Backspace</kbd>.
- Started at an input, it works the other way round: choose an output inside, and its value comes out.
- A text at the bottom warns you if the patch is used in other places too, or if a link gets replaced. Hollow pins are connected already.
- Nothing changes until you drop the link. Undo and redo then work on all patches at once, no matter in which of them you do it.
- <kbd>Esc</kbd> or a right click brings you back to where the link started.

It doesn't go into patches of packages, read-only files or recursions, and tells why when you point there. As long as no link is drawn, it only checks for one, which takes less than 0.001 ms per frame. You can switch it off in the settings.

### Live View

Shows on the links of the patch what is out of the ordinary right now. Turn it on with the pulse button in the Minimap, where it takes turns with the heatmap and the filter. In the settings you can give it a shortcut: **hold** the keys to take a look, **tap** them to keep it on.

| You see | It means |
|---|---|
| An amber pulse that runs along the link | It changed once, or started to change. For a bang it is larger and slower. |
| A broken link with a ring in the middle | The value is null |
| A thick link with a number | A spread or another collection with 1000 slices or more |
| A node or link that fades away | It doesn't run right now, for example inside an **If** that is off |
| A slightly stronger link | The value changes all the time |
| Nothing special | It runs, but the value stays the same |

- It follows the active tab, and shows the same instance of the patch as vvvv's tooltips.
- While you draw a link it shows nothing, so you only see where the link can go.
- In a loop it looks at the first iteration only.
- "Changes" means another value. An object that is only modified inside, for example a mutable list, looks the same from outside. A new spread counts as a change, unless it has at most 16 values and they are all the same as before.
- It only listens to what is visible, and to nothing when it is off. While the Minimap shows it too, that is the whole patch: with 2000 nodes and 1500 links that all changed several times a second, that took about a third of one processor core, without a lower frame rate.

## Try it

Double-click `Start-vvvv-PowerUps.bat` in the folder above this one. It starts the newest installed vvvv gamma 8.x with this package and opens a large example patch. Press <kbd>Alt</kbd>+<kbd>M</kbd> for the map, and <kbd>Alt</kbd>+<kbd>W</kbd> for all power-ups.

## Use it in your own patches

vvvv runs an editor extension while an open document references its package. So add `VL.PowerUps` to the dependencies of your document. While the package isn't installed as a NuGet, start vvvv with the `.bat`, so that it finds the package.

## Folders

```
VL.PowerUps.vl          the package's main document
VL.PowerUps.HDE.vl      starts all power-ups: one group each, with its command and node
help/                   example patches
src/VL.PowerUps/
  Core/                 shared: active patch, pending link, selection, messages, names, shortcuts, options, settings window, editor tabs, theme colors, window, round buttons
  Minimap/              one folder per power-up
  SavePoint/
  TabDeck/
  FastTravel/
  LinkPortal/
  Respawn/
  Playtime/
  HighScore/
  Cooldown/
  Combo/
  Summon/
  Inventory/            the slots of all power-ups
  LiveView/
  Import.cs             one line per power-up, makes its node available
lib/                    the built DLL
habits/                 the dictionary of Combo, one file per person or source
deployment/             nuspec
icon.png                the package icon
```

vvvv loads exactly one `.HDE.vl` document per package. That's why all power-ups share it.

## Add a power-up

1. Create a folder in `src/VL.PowerUps` with two classes: a window that derives from `PowerUpWindow` (implement `Tick` and `Render`, call `Repaint` only when something changed) and a node that derives from `PowerUp<YourWindow>`. The minimap shows both.
2. Add a line for the node to `Import.cs`.
3. Build, see below.
4. In `Core/PowerUpInfo.cs`, add it with its name and a short description. That is its page in the settings window. Work it does while its window is closed has to stop while `IsOn` is false.
5. In `VL.PowerUps.HDE.vl`, copy the Save Point group. Replace the node, and set the menu entry (the same name) and the default keys, or none. Most commands aren't visible in vvvv's menu, to keep it short. Then add a slot in `Inventory/InventoryWindow.cs`. The links from **Is Enabled** to the Command hide it when it's switched off. Its shortcut appears in the settings window by itself.

For an option, add a line to `Options` in `Core/Option.cs` and read its value where you need it. The settings window shows it by itself.

### Try another view in Fast Travel

Derive a class from `TravelView`, implement `Draw`, and add it to the list in `FastTravelWindow`. Search, keys, going there and coming back work by themselves.

## Build

Close vvvv first, it locks the DLL.

```
dotnet build src/VL.PowerUps -c Release
```

It compiles against vvvv gamma 8.0 in its default folder. For another one add `-p:VvvvDir="C:\path\to\vvvv"`. The reference to `VL.HDE.dll` comes from the NuGet cache (`%USERPROFILE%\.nuget\packages\vl.hde\2026.8.0`). If that version isn't there, point to another one with `-p:VlHdeDir="folder\of\the\dll"`.
