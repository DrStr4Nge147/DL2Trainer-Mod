# Dying Light 2 Trainer

A standalone trainer for offline single-player. It runs in the system tray and its menu is an in-game overlay. Made for game version 1.31.0; with any other version it does not connect.

## Use

1. Start `dist\DL2Trainer.exe`. It opens no window, only an icon in the system tray, which may sit under the taskbar's `^` arrow.
2. Start the game and load your save. The status at the bottom left of the overlay shows `Connected`.
3. Press `Insert` in the game for the overlay, or click the tray icon. The game must run borderless or windowed.

Press `Ctrl+Insert` in the game to get an item without opening the overlay. A box asks `What do you need?` in the middle of the screen: type part of a name, ID or type, choose with Up and Down, and press Enter or click. Items go to your backpack. Blueprints are left out unless you start with `bp`: `bp medkit` searches only blueprints, and `bp` alone lists them all. Otherwise it offers the same items as the `Add item` page. Tab moves to the quantity, and `Esc` or `Ctrl+Insert` closes the box. Cheat hotkeys do nothing while it is open.

Hover over the tray icon to see the status. The trainer closes by itself when the game it is connected to closes. To close it earlier, right-click the icon and choose `Exit`.

| Key | In the menu |
|---|---|
| Up, Down | Choose a row |
| Enter | Switch on or off, or run |
| Left, Right | Lower or raise a number |
| 0-9 | Type a number, then Enter |
| Letters, Ctrl+F | Search all cheats, Esc ends the search |
| Tab, Shift+Tab, Page Up, Page Down | Next or previous page |
| Esc, Insert | Close the overlay |
| Right click in the game | Bring the mouse back to the open overlay |

Hotkeys work in the game and are shown on each row. Click one to change it. A short sound plays when a hotkey switches a cheat on (rising) or off (falling). To turn it off or on, right-click the tray icon and choose `Hotkey sounds`. Hotkeys, multipliers, the cheats that are on and the tray choices are saved in `%LOCALAPPDATA%\DL2Trainer\settings.json`.

The cheats you leave on are switched on again the next time, a few seconds after your save has loaded. This works after restarting the trainer, the game or both. To stop this and forget them, right-click the tray icon and switch off `Remember cheats`. Amounts such as money, the time of day and a saved location are not set again.

## Time of day

On the World page. `Time of day` shows the game's clock: Left and Right move it by an hour, or type a time, such as `7` for 07:00 or `2130` for 21:30. `Skip to morning`, noon, evening, night and midnight go straight there and can have hotkeys. The time only moves forward, so an earlier hour is that hour on the next day. This also goes for Left.

Time changes are part of your save and closing the trainer does not undo them.

`Day and night speed` changes how fast the time of day passes and nothing else. Closing the trainer undoes it. After a forced close, restart the game to reset it.

## Finder

Lists what is still to be found on the map you are on, nearest first, with the distance and how far each is above or below you. Each kind has a list of its own:

| List | The city | Bloody Ties |
|---|---|---|
| Inhibitors | 53 | none |
| Postcards | 71 | none |
| Tapes | 60 | 4 |
| Notes | 95 | 24 |
| Main quests | 31 | 3 |
| Side quests | 180 | 16 |
| New Game+ (inhibitors that are only there in New Game+) | 30 | none |

Collectibles you already have are left out, because the game says which ones you have. Those that are not lying on a map are not listed, such as the 73 other inhibitors and the tapes and notes that come from quests or events. Three collectibles can be in one of two places and have a line for each.

Quests you have finished are left out. Those you have started come first, at their next step: if a quest wants several things, each has a line, and one you already took is gone. The other quests are where they start: with a person, at a quest board, or at the first spot the quest leads to. The search also finds the person in brackets. The start may be empty while the quest is not unlocked. Those marked `Survivors` or `Peacekeepers` are only there if that side holds the place. The arrow stays with a quest and goes on to its next step until it is finished. Some steps have no fixed place, such as following someone; then the line says so. Not listed are quests without a starting place on these two maps: `Pilgrim's Path`, `Hope Plaza Tower`, one of the two called `Space Cock`, and the outfit hunts `Data Collection`, `Keep the Balance`, `Master the Night`, `Wolf Cub`, `Grown Wolf`, `Let Gravity Do the Work`, `Escape Velocity` and `Cold Space`.

Choose a line and press Enter for an arrow at the top of the game. Up means straight ahead of where you look, and next to it are the distance and the height. When you collect the target, the arrow goes on to the nearest one that is left in the same list. Enter on the same line or `Arrow off` removes it. The arrow is hidden while you are on another map than its target.

`Teleport` takes you there, looking for the floor right at that spot. Some places are inside buildings that the game opens in a quest or at a certain time, so save first.

| Key | On the Finder page |
|---|---|
| Letters, Ctrl+F | Search by name |
| Up, Down | Choose a line |
| Enter | Arrow on or off |
| Ctrl+Enter | Teleport there |
| F2 | Next list |
| F5 | Read again and sort by distance |
| Page Up, Page Down | Previous or next page |
| Esc | Clear the search, then close the overlay |

## My items

Lists what you have in the backpack and in the storage, with the quality, level, quantity and durability of each item as the game holds them. `?` means the trainer cannot tell a value for this kind of item.

Two values can be changed, one per item. Choose an item, type the new value and press Enter or `Change`:

- The quantity of a stack, from 1 to the most that stack can hold in the game. Ammo, tokens and quest items can only be viewed, because their limit is not known or a quest may depend on them. A few kinds of ammo that stack like other items are the exception.
- The durability of a weapon, from 1 to that weapon's own maximum. Broken weapons, and weapons whose maximum is not known such as some guns and crossbows, can only be viewed.

If the game used, moved or reloaded the item since the list was read, the trainer changes nothing, reads the list again and says so. Quality, level and maximum durability cannot be changed, and items cannot be moved here.

A whole stack of materials, consumables or throwables can also be deleted for good, from the backpack or the storage:

1. Choose the item and press Ctrl+Delete or `Delete…`. The page names the item, the quantity and the place, and asks.
2. Press Ctrl+Enter or `Delete for good`. Esc or `Keep it` keeps the item. Deleting cannot be undone.
3. Go back to the game and open the inventory within a minute. The game deletes the item itself at that moment, and the trainer checks that only this item is gone and says so.

Until then you can press `Cancel` or Ctrl+Delete. The trainer also drops the request if the item changes, the save is closed or a minute passes, and the game ignores it once the trainer is no longer running. Weapons, outfits, ammo, tokens, quest items, special gear, items the game does not let you drop, and items that you hold or that have a place in the game's item grid, such as a quick slot, cannot be deleted.

| Key | On the My items page |
|---|---|
| Letters, Ctrl+F | Search by name, kind, quality or ID |
| Up, Down | Choose an item |
| Enter | Go to the value, then change it |
| Ctrl+Delete | Ask to delete the item, or cancel a waiting deletion |
| Ctrl+Enter | Confirm the deletion |
| Tab | Move between search and value |
| 0-9, number pad | Type the value; the number pad does not switch cheats while the value has the keyboard |
| F2 | Switch between backpack and storage |
| F5 | Read the items again |
| Page Up, Page Down | Previous or next page |
| Esc | Keep the item, leave the value, clear the search, then close the overlay |

Changes are part of your save and closing the trainer does not undo them, so back up the save first.

## Add item

The last page adds weapons, outfit parts, consumables, ammo, materials, tokens, blueprints and the like to the backpack without replacing anything. Entries the game cannot add or find again, such as developer test items and enemy weapons, are not listed. Weapons and other gear are added one at a time as separate copies, a blueprint only once, and a full backpack still takes them: the trainer lifts the limit of consumables, throwables and weapons while it adds (up to 500 stacks each), but the game itself picks up no new ones until you are below its limit again. Some fights, such as tournaments, put your backpack away and lend you other items; what you add then goes to those and is gone after the fight. Set a quantity from 1 to 9,999, then press Enter or click an entry. Each entry shows what type it is, and its ID in a tooltip. Where several share a name, a few dimmed words after it tell them apart, such as `Upgrade 3`, `Rank 12, Dukes` or `Large`; they come from the ID. You can search by name, those words, ID or type. Names that start with what you typed come first and blueprints come last; start with `bp` to see only blueprints. The list stays open, so you can add several in a row.

| Key | On the Add item page |
|---|---|
| Letters, Ctrl+F | Search |
| Up, Down | Choose an entry |
| Enter | Add it |
| Tab | Move between search and quantity |
| F5 | Read the item list again |
| Page Up, Page Down | Previous or next page |
| Esc | Clear the search, then close the overlay |

Added items are part of your save and closing the trainer does not undo them, so back up the save first.

Closing the trainer switches every cheat off and restores the game's code. Money, items, XP, skills, blueprint upgrades, time changes, changed quantities and durability, and added or deleted items stay in the save. Do not use it together with other trainers or cheat tables.

## Build

Needs the .NET 10 SDK. There are two builds of the same trainer:

- `dist\DL2Trainer.exe` is compact and needs the .NET 10 Desktop Runtime.
- `dist\standalone\DL2Trainer.exe` is much larger because it contains .NET, so nothing has to be installed.

```powershell
dotnet publish src\DL2Trainer -c Release -o dist
dotnet publish src\DL2Trainer -c Release --self-contained -o dist\standalone
dotnet run --project tests\DL2Trainer.Tests -c Release
dotnet run --project tests\DL2Trainer.Tests -c Release -- live
```

The first two commands make the builds. The third tests everything against a fake game in memory. The fourth compares a running game with what the trainer expects, without changing it.

`tools\build-cave.ps1` rebuilds the native code in `src\DL2Trainer.Core\Native` and needs the Visual C++ build tools.

## Layout

- `src\DL2Trainer.Core`: memory access, cheats, menu logic. `Catalog.cs` lists every cheat, `Game.cs` holds the addresses, `Pack.cs` reads the items that can be added and `PackMenu.cs` is the logic of the Add item page. `Owned.cs` reads and changes the player's items, `Removal.cs` deletes them and `OwnedMenu.cs` is the logic of the My items page. `Places.cs` has the locations: inhibitors from the game's files, and the rest from `places.tsv`. `Quests.cs` reads how far each quest is, with the steps from `quests.tsv`. `python tools\places.py "<game folder>"` makes both tables again after a game update; it only reads the game and stops if its positions do not agree with the game's own. `Finder.cs` works out the way to one and `FinderMenu.cs` is the logic of the Finder page.
- `src\DL2Trainer`: tray icon, overlay and hotkeys (WPF). `PackView` is the Add item page, `OwnedView` the My items page and `FinderView` the Finder page. `GuideWindow` is the arrow.
- `tests\DL2Trainer.Tests`: tests, without a test framework.
