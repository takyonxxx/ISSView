# ISS View - notes for an assistant session

Read `README.md` first: it describes what the program does, the controls and the files. This file holds what the
README does not: how the work is done here, what was learned the hard way, and what is still open.
Written on 1 Dec 2026 at the end of a long session; the code is the truth where the two differ.

## The project in one paragraph

Unity **6000.6.11f1**, URP, Input System (new only), OpenXR. A view of the Earth from the International Space Station
for Meta Quest and for Windows (keyboard and mouse). The scene file is empty: everything is built at run time by
`Assets/Scripts/Viewer.cs` (rig, controls, panels) and `OrbitScene.cs` (orbit, Earth tiles, Sun, Moon, stars). The
project settings are made by editor scripts (`Assets/Editor`), not by hand. The owner is Turkish, writes in Turkish
and wants short, plain answers in Turkish; code, comments and the README are in English.

## How the work is done

- **The owner builds, you do not.** Menu `ISS View > Build Windows` / `Build Quest APK`. You cannot run Unity.
  After changing code, say plainly that it has not been compiled or tried, and ask for a build and a screenshot.
- **Check compiles yourself** when the folder is connected: `Logs/Editor.log` (`grep "error CS\|Shader error"`), and
  compare the dates of `Library/ScriptAssemblies/Assembly-CSharp.dll` and the source you changed. Unity only
  recompiles when its window gets the focus.
- **Check a Windows run yourself**: the program writes everything it logs to `Build/Windows/IssView_log.txt` (first
  line: Unity version and when that copy was built). `Player.log` in AppData is not reachable.
- `Build/Windows/IssView.exe` is only a launcher; the program is in `IssView_Data`. The build script stamps the exe's
  date after a successful build.
- F12 in the Windows program saves a screenshot to `Build/Windows/Screenshots`.
- Keep the README up to date with every change in behaviour or controls. Comments say why, in full sentences.
- Do not run git from a sandbox that cannot delete files (it leaves `.lock` files in `.git`). The owner commits and
  pushes (`origin` = github.com/takyonxxx/ISSView).

## Things learned the hard way

- **No IMGUI input**: with the new Input System only, `OnGUI` neither receives input nor reliably draws. All UI is
  3D text (`TextMesh`) and quads fixed to the camera; text entry uses `Keyboard.onTextInput`.
- **Precision.** 1 unit = 1 km and the Earth's centre is 6371 units away, where a float resolves 0.5 m. So: time is
  kept as days since J2000 (not a Julian date), one clock reading per frame; every tile's vertices are measured from
  the tile's own origin and the tile is placed every frame in double precision (`OrbitScene.PlaceTiles`,
  `ToWorld`); labels the same way. Do not parent anything that must be steady near the ground to the `Earth` object.
- **The Earth is a sphere drawn at map latitude.** A place lies at its geodetic latitude on a sphere of 6371 km; the
  station is put at its geodetic lat / lon and its height above the ellipsoid. Do not mix in geocentric latitude
  (that was a 21 km error).
- **Levels of detail.** Finer tiles are drawn first and write their zoom to the stencil buffer; a coarser tile is not
  drawn where a finer one was (their shapes differ), and a tile whose four children are shown is not drawn at all.
  The Earth shader writes its own logarithmic depth; the atmosphere and the sky use no depth test.
- **Height data** (AWS Terrarium): never finer than zoom 13; a missing tile is filled in from the next coarser level
  (it used to fall to sea level and make pits). Requested around you independently of the imagery tiles.
- **Imagery**: Esri World Imagery to zoom 19; beyond zoom 15 a tile may be a grey "no data" picture, which is left out.
- **Orbit**: SGP4 (`Astro.cs`, checked against the reference implementation). The TLE and the device clock set the
  accuracy.
- **Cesium for Unity** (Google Photorealistic 3D Tiles below 30 km above the ground, `GoogleTiles.cs`):
  - scoped registry `https://unity.pkg.cesium.com`; it also needs `com.unity.ugui` and several built-in modules that
    it does not declare (they are in `Packages/manifest.json`; a "type could not be found" error from the package
    means another module is missing);
  - the tileset and georeference are created from code; the georeference's origin follows you every frame, turned by
    your heading and scaled 1 : 1000; the tiles are drawn with `Resources/IssView/GoogleTile.shader`;
  - the ion token is in `Assets/Resources/IssView/ion_token.txt`, which is **not in the repository** (the repository
    is on GitHub). On a fresh clone the Google ground is simply off until that file is put back. Never print or
    commit the token;
  - the ground height below you and under the pointer comes from Google's model by physics rays while it is shown.
- The cliff shading in `Earth.shader` (rock layers instead of smeared imagery) only matters where the Google ground
  is not available; it was tuned by eye over several rounds.

## Not verified / open

- **Quest**: nothing after the URP change was reported back from the headset. Zoom 19, 2x MSAA, the Google tiles and
  their collision meshes all cost more there. If it stutters: lower `maximumScreenSpaceError` / cache, switch the
  collision meshes off on mobile, cap the own tiles' finest zoom.
- Google ground in the real day / night lighting has no city lights (the own tiles have them, from NASA GIBS).
- Labels stand on the scene's own height data, not on Google's model (a few tens of metres off on a rock spire).
- Cesium's on-screen credit line is not visible in the headset; the left panel says `3D: on (Google)` instead.
- The world search in the "go to" box (Nominatim) had not been confirmed by the owner when this was written. (The
  panels' automatic width, the build date in the log and the F12 screenshot were seen working.)
- Ideas not done: clouds; a list of favourite places; flying to a place by animation instead of a jump.
