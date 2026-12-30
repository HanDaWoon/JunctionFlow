# Junction Flow

[Subscribe on Paradox Mods](https://mods.paradoxplaza.com/mods/175298/Windows) · [한국어 사용법](README.ko.md)

Junction Flow is a Cities: Skylines II code mod for signalized intersections where vehicles keep stopping one by one on green. It has two modes. Automatic checks are on by default. Skipping the exit check requires a separate choice at each junction.

## Automatic checks

At a long crossing with a short exit, the game may stop the next vehicle even while the leading truck is already moving away. When the game's exit space check fails, Junction Flow considers the vehicle's size, the space to the lead vehicle, its projected rear position and the downstream traffic.

The automatic rule is limited to straight green movements. The crossing must be 25–95 m long, the exit link 7–24 m, and the crossing at least 1.6 times the link length. The path must continue straight through an unsignaled junction with room beyond it. Vehicles pulling trailers are excluded from the automatic rule.

## Select a junction

1. Click the traffic light button **Junction exit checks** at the top left.
2. Click the center of a signalized road junction. The highlighted ring shows which junction you picked.
3. Choose **Skip exit check here**. The green ring indicates an override. Normal signals, pedestrian and vehicle conflict checks still apply.
4. Choose **Restore automatic checks** to undo it. **Restore all** asks for confirmation before clearing every override in the current city. Right-click or press Escape to leave the tool.

**Use this selectively.** An override allows eligible vehicles, including turning vehicles, to proceed on green even if there is no space beyond the junction. A blocked exit can result in vehicles standing inside the intersection and obstructing cross traffic. Restore automatic checks if queues spread into the crossing.

The selection belongs to that intersection in that city. Save normally to keep it. Rebuilding an intersection can replace the node and require a new selection. In **Options → Junction Flow**, turning the mod's rule off pauses both modes and retains your picks. Disable the mod and restart to unload the navigation patches.

## Scope and compatibility

- Targets Cities: Skylines II 1.7.0f1 on Windows. English and Korean follow the game language. Traffic and Traffic Tool Essentials (TTE) are optional.
- The rule only changes the result of a failed `CheckSpace` call for eligible cars. It cannot change the light sequence, force a stop sign green, change a lane connection, teleport a vehicle or turn off collision checks.
- No exception is granted for red, yellow or yield phases, physical gates, level crossings, stop signs, roundabouts, bicycles, ambulances, fire engines, police cars or emergency runs.
- TTE may suspend its own lane guidance when it detects navigation patches. Its traffic light control is separate. If Civic Service Traffic is active, its emergency vehicle job remains separate.
- Use one copy of the mod. Remove any local test installation before subscribing.

## Build and verify

Use PowerShell 7, the game's managed assemblies and an extracted copy of the official Lib.Harmony 2.2.2 NuGet package. Node.js runs the UI tests.

```powershell
pwsh -File ./build.ps1 -HarmonyPackageDirectory "C:\packages\Lib.Harmony.2.2.2"
pwsh -File ./verify.ps1
node ./verify-ui.mjs
```

Supply `-GamePath` to both PowerShell scripts if the game is installed outside the default Steam directory. The loadable files and notices are written to `dist/JunctionFlow`. No game assemblies or saves are included.
