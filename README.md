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

## Add item

The last page adds weapons, outfit parts, consumables, ammo, materials, tokens, blueprints and the like to the backpack without replacing anything. Entries the game cannot add or find again, such as developer test items and enemy weapons, are not listed. Weapons and other gear are added one at a time as separate copies, a blueprint only once, and adding stops when the backpack is full. Set a quantity from 1 to 9,999, then press Enter or click an entry. Each entry shows what type it is, and its ID in a tooltip. Where several share a name, a few dimmed words after it tell them apart, such as `Upgrade 3`, `Rank 12, Dukes` or `Large`; they come from the ID. You can search by name, those words, ID or type. Names that start with what you typed come first and blueprints come last; start with `bp` to see only blueprints. The list stays open, so you can add several in a row.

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

Closing the trainer switches every cheat off and restores the game's code. Money, items, XP, skills, blueprint upgrades, time changes and added items stay in the save. Do not use it together with other trainers or cheat tables.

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

- `src\DL2Trainer.Core`: memory access, cheats, menu logic. `Catalog.cs` lists every cheat, `Game.cs` holds the addresses, `Pack.cs` reads the items that can be added and `PackMenu.cs` is the logic of the Add item page.
- `src\DL2Trainer`: tray icon, overlay and hotkeys (WPF). `PackView` is the Add item page.
- `tests\DL2Trainer.Tests`: tests, without a test framework.
