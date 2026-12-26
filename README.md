<img src="images/icon.png" alt="PolyBoostXIV icon" width="160">

# PolyBoostXIV

A Dalamud plugin for FINAL FANTASY XIV that smooths the base-game head, body, hands, legs and feet gear you are
wearing. Needs Penumbra. Clothing replaced by your mods is left alone. This is an early version.

Written by traugdor.

## Install
1. In game, open `/xlsettings` > Experimental > Custom Plugin Repositories.
2. Add this URL, then save:
   `https://github.com/traugdor/PolyboostXIV/releases/latest/download/repo.json`
3. Open `/xlplugins`, search for PolyBoostXIV and install it.
4. Type `/polyboost` to open the window.

## What it does to your setup
- Smoothed models are stored as a normal Penumbra mod named PolyBoostXIV, built on your PC from your own game files.
  It is turned on at a low priority, so your other mods win.
- Turning the plugin off in its window turns the mod off. Disabling or uninstalling the plugin leaves the mod on;
  delete it in Penumbra to remove it.
- The mod holds models made from the game's files. Do not share it.
- Sync plugins may send the smoothed models to people paired with you.

Custom-repository plugins are not reviewed by the Dalamud team. Use at your own risk.

## Build
Set `DALAMUD_HOME` outside Windows, then `dotnet test PolyBoost.Tests` and `dotnet build PolyBoostXIV -c Release`.
To publish a release, set `<Version>` in `PolyBoostXIV/PolyBoostXIV.csproj` and push a matching tag such as `v0.2.0.0`.

## License
AGPL-3.0. Not affiliated with Square Enix.
