<img src="images/icon.png" alt="PolyBoostXIV icon" width="160">

# PolyBoostXIV

A Dalamud plugin for FINAL FANTASY XIV that smooths the clothing and accessories you are wearing. Needs Penumbra.
Pieces replaced by your mods are left alone unless you add them on the Inclusions page. Weapons are not touched.
This is an early version.

Written by traugdor.

## Install
1. In game, open `/xlsettings` > Experimental > Custom Plugin Repositories.
2. Add this URL, then save:
   `https://github.com/traugdor/PolyboostXIV/releases/latest/download/repo.json`
3. Open `/xlplugins`, search for PolyBoostXIV and install it.
4. Type `/polyboost` to open the window. `/polyboost on`, `off` and `compare` work from macros.

## What it does to your setup
- Smoothed base-game models are stored as a normal Penumbra mod named PolyBoostXIV, built on your PC from your own
  game files. It is turned on at a low priority, so your other mods win.
- Included modded pieces go in a second mod, PolyBoostXIV Inclusions, at a high priority so it wins over the mod the
  piece came from. Your mods' files are not edited. When you change mod settings, your character is redrawn so the
  piece can be read again.
- Turning the plugin off in its window turns both mods off. Disabling or uninstalling the plugin leaves the
  PolyBoostXIV mod on and empties the Inclusions mod; delete them in Penumbra to remove them.
- The mods hold models made from the game's files or from other people's mods. Do not share them.
- Sync plugins may send the smoothed models to people paired with you.

Custom-repository plugins are not reviewed by the Dalamud team. Use at your own risk.

## Build
Set `DALAMUD_HOME` outside Windows, then `dotnet test PolyBoost.Tests` and `dotnet build PolyBoostXIV -c Release`.
To publish a release, set `<Version>` in `PolyBoostXIV/PolyBoostXIV.csproj` and push a matching tag such as `v0.2.0.0`.

## License
AGPL-3.0. Not affiliated with Square Enix.
