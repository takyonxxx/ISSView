# ISS View

A VR view of the Earth from the International Space Station, for Meta Quest 2 / 3. You are the station: you sit at
its current real position and travel along its orbit at its real speed, with the Earth scrolling below and the Sun,
the Moon and the stars in their real directions.

| From orbit | Monument Valley, close to the ground |
|---|---|
| ![The Earth from the station's orbit: the Black Sea, Anatolia and the Caucasus, with place names and the two telemetry panels](Docs/screenshots/orbit.jpg) | ![Monument Valley from 100 m above the ground: the Mittens and Merrick Butte in Google's 3D tiles](Docs/screenshots/monument-valley.jpg) |

Left: the station's orbit over the Black Sea, the scene's own Earth (Esri imagery on real relief). Right: below 30 km
the ground is Google's Photorealistic 3D Tiles; a wider view of the same place is in
[`Docs/screenshots/monument-valley-above.jpg`](Docs/screenshots/monument-valley-above.jpg).

- Unity **6000.6.11f1**, Universal Render Pipeline (URP), OpenXR, Input System.
- The scene file is empty; everything is built at run time by `Assets/Scripts/Viewer.cs`.

## What you see

| Thing | How it is done |
|---|---|
| Station position | A current TLE is downloaded (CelesTrak, with wheretheiss.at as a fallback; cached for 3 hours) and propagated with SGP4, the orbit model the TLE is made for (the code agrees with the reference implementation to better than a millimetre). With a fresh TLE the position is good to about a kilometre. |
| Earth | Esri World Imagery tiles on a sphere, level of detail by ground distance: zoom 9 below you at the station's height, 8 / 7 / 6 / 5 towards the horizon, zoom 3 for the whole globe; one zoom finer every time your height above the ground halves, down to zoom 19 (about 0.3 m per pixel, the finest the imagery has) below about 500 m. Where the imagery does not go that fine, the next coarser level is shown. The finest level present always wins: a coarser level is never drawn over it. Tiles are downloaded as you move, cached on disk and released behind you. |
| Atmosphere | A thin bright line on the horizon fading through blue into black, computed per pixel from the height at which the view ray passes the Earth; a pale haze over the ground towards the limb; a faint green airglow band on the night side. |
| Relief | The ground has its real height: every imagery tile is built from the open AWS "Terrain Tiles" elevation data (16 x 16 heights per tile, taken 4 zoom levels coarser, cached on disk). Mountains and valleys are in true scale, with no exaggeration. You cannot fly lower than 250 m above the real ground. The sea is drawn at sea level. |
| Sky names | The 45 best known stars and 11 galaxies, clusters and nebulae (Andromeda, the Magellanic Clouds, the Pleiades, the Orion Nebula, the centre of the Milky Way ...) are labelled on the sky. Hidden where the Earth covers them. |
| Place names | Cities, seas and landmarks are labelled on the globe as you pass over them (a hand-written list of about 250 places, with more detail over Türkiye). More names appear the lower you fly. Ancient ruins and archaeological sites (Ephesus, Troy, Göbekli Tepe, Petra, the pyramids ...: 48 in Türkiye, 34 elsewhere) are always shown while in range, in claret red. |
| Day and night | By default the whole Earth is lit. With real lighting the terminator follows the real direction of the Sun. |
| Sun | A disc of the real angular size with a halo, in its real direction. It disappears behind the Earth when the station enters the Earth's shadow. |
| Moon | In its real direction, with the right phase and the real surface (NASA LRO colour mosaic, `MoonMap.jpg`); the near side faces the Earth. Drawn 3 times larger than real so the surface is visible in the headset. Libration is left out. |
| Sky | A real all-sky image (NASA SVS "Deep Star Maps 2020": Hipparcos, Tycho-2 and Gaia stars plus the Milky Way; `StarMap.jpg`, 8192 x 4096, tone-mapped from the 8k EXR), tied to the inertial frame in right ascension / declination. The Magellanic Clouds and the Andromeda galaxy are where they really are. Hidden by the daytime sky below about 70 km. |

Scale: 1 unit = 1 km (Earth radius 6371 units, the surface about 420 units below). Angular sizes and speeds are real.
Forward (+Z) is the direction the station is travelling in, up (+Y) is the zenith.

## Google 3D ground (close to the ground)

Below 30 km above the ground the Earth is drawn with Google's Photorealistic 3D Tiles, streamed through Cesium ion by
the Cesium for Unity package: a 3D model made from photographs taken from all sides, so cliffs and buildings have
their real faces and shapes. Higher up (from 36 km) the scene's own Earth is used again. See `Assets/Scripts/GoogleTiles.cs`.

- It needs a Cesium ion access token in `Assets/Resources/IssView/ion_token.txt` (not in the repository; the token ends
  up inside the built program). Without it the scene's own tiles are used everywhere.
- The Google tiles take a few seconds to load when you come down; the scene's own tiles stay until then. The left
  panel shows the state (`3D: off / loading 40% / on`).
- With the Google ground you can go down to 60 m above it (250 m otherwise), flying slows down near the ground, and
  the tiles get the scene's day / night lighting and haze (`Resources/IssView/GoogleTile.shader`).
- On the desktop everything the program logs is also written to `IssView_log.txt` next to the program.

## Controls

The app starts on the station's real orbit at the **next time it passes over Türkiye**, so there is land to look at
straight away; the left panel shows how far ahead of real time that is (`ISS ORBIT  +6.2 h`). One button takes you to
where the station really is right now, the sticks let you fly freely.

| Input | Action |
|---|---|
| Head | Look around |
| Right stick | Fly where you are **looking**: forward / back along your line of sight in all three directions (look at a place on the ground and push forward to fly down towards it, look at the sky to climb), left / right sideways at the same height. Faster the further you push and the higher you are, so an approach slows down by itself. When you let go, you keep drifting at orbital speed in the direction you last flew in (forward or back); ISS mode puts you back on the station's own track. |
| Left stick forward / back | Climb / descend, from 100 000 km down to 250 m above the ground (60 m with the Google 3D ground). From 1 500 km up the view tilts step by step so that the Earth comes in front of you as a globe (fully from 20 000 km); place names are hidden above 5 000 km. Below 150 km the orbital motion fades out and stops at the ground (the clock slows with it), so you can hover over a place; the right stick still moves you. |
| Left stick left / right | Turn by 30° |
| A (right hand) | ISS mode: the station's real position, in real time, facing the way it travels (a turned view is set straight again) |
| B (right hand) | Lighting: always day (the default, the whole Earth is lit) / real day and night |
| X (left hand) | Names on / off: place names on the Earth and star / galaxy names on the sky |
| Left stick, pressed | "Go to": opens the search box and the headset's own keyboard. Type a part of a name; the list follows what you type. Close the keyboard, choose a row with the right stick (up / down) and take it with the right trigger. The last row searches the whole world for what you typed. Pressing the left stick again closes the box. |
| Right stick, pressed | Fly to the name you are looking at (the small dot in the middle of the view): you arrive 8 km above it (a place with a view of its own, like Monument Valley, is approached from that side: 500 m up, 4 km away, looking at its three buttes) |
| Y (left hand) | Far view: jump up to 20 000 km, where the Earth is a globe in front of you; press again to go back to the height you came from |
| Editor / desktop, no headset | W / S fly forward / back, A / D sideways, E / Q up / down, R or Space = ISS mode, N = lighting, L = names, G = far view, hold the right mouse button to look around, mouse wheel = move towards / away from what you look at (like W / S, this also sets the direction you keep drifting in), Tab = "go to" box (type a part of a name, arrows + Enter; the last row searches the whole world with OpenStreetMap's place search), F12 = screenshot (into `Screenshots` next to the program), F = fly to the name under the mouse pointer, drag with the left mouse button = slide the ground like a map |

Two telemetry panels (see-through dark grey) are fixed to the left and right of the view, a little above its centre (in the Windows version: in the top left and top right corners of the window):

- Left: mode (ISS LIVE / ISS ORBIT with the time offset / FREE FLIGHT), date and time in UTC, time in Türkiye (UTC+3),
  latitude, longitude, altitude, lighting mode, and the ground you point at (`CURSOR`: under the mouse pointer; in the
  headset `AIM`: the middle of your view, marked by a small dot): that spot's own latitude, longitude and height above
  sea level, not the values of the point below you.
- Right: orbital speed, speed over the ground, heading, orbit period, daylight / eclipse, source and age of the orbit
  data, and what the A / B and X / Y buttons do when pressed now.

In free flight the tiles follow your height: the higher you are, the coarser the zoom and the wider the area. While
flying fast only the coarse tiles are requested, so the ground is blurry until you slow down.

## Build

1. Open the folder in Unity Hub (Unity 6000.6.11f1 with the **Android Build Support** module).
2. Menu: **ISS View > Build Quest APK (Build folder)**. The first time the platform is switched to Android (a long
   import), then the build starts by itself. OpenXR and Meta Quest support are configured by the script; nothing has
   to be set by hand.
3. Output: `Build/IssView.apk`; the result is also written to `Logs/BuildResult.txt`.
4. Install on the headset with SideQuest or `adb install -r Build/IssView.apk`.

The headset needs an internet connection: the orbit data and the Earth imagery are downloaded while the app runs.

### Windows (desktop, no headset)

Menu: **ISS View > Build Windows (Build folder)**. The platform is switched to Windows if needed, then the build is
written to `Build/Windows/IssView.exe` (64 bit, Mono). XR is not started in this build, so it never waits for a
headset; you fly with the keyboard and mouse controls listed above. The whole `Build/Windows` folder is the program:
to pass it on, zip that folder. Switching between the Quest and the Windows build re-imports the textures for the
other platform each time.

To check the scene without a headset: **ISS View > Capture preview images** (`Logs/cap_*.png`).

## Files

| File | Contents |
|---|---|
| `Assets/Scripts/Viewer.cs` | Camera rig, head tracking, free-flight controls, telemetry panels |
| `Assets/Scripts/OrbitScene.cs` | Station position, Earth tiles, Sun, Moon, stars |
| `Assets/Scripts/Elevation.cs` | Ground heights: download, cache and lookup of the AWS terrain tiles |
| `Assets/Scripts/Places.cs` | Place names and their labels |
| `Assets/Scripts/SkyLabels.cs` | Names of bright stars, galaxies, clusters and nebulae on the sky |
| `Assets/Scripts/Astro.cs` | Julian date, sidereal time, Sun and Moon formulas, TLE parsing and propagation |
| `Assets/Resources/IssView/*.shader` | Earth, atmosphere, stars, Moon, Sun and panel shaders |
| `Assets/Editor/ProjectSetup.cs` | Scene setup, Quest build, preview capture |
| `Assets/Editor/RenderPipelineSetup.cs` | Creates the URP assets (`Assets/Settings`) and sets them as the default render pipeline |
| `Assets/Editor/QuestXrSetup.cs` | Configures OpenXR from code |
| `Assets/Editor/QuestManifest.cs` | Marks the app as boundaryless, so the headset does not draw the Guardian grid |

## Limits

- If the orbit data cannot be downloaded and there is no cached copy, a sample orbit with the station's shape is
  shown instead and the position is not the real one. A warning is written to the log.
- The position is as good as the TLE: about a kilometre when it is fresh, more as it ages (it is refreshed every 6
  hours). The clock of the device must be right: one second off is 7.7 km along the orbit.
- The imagery is a cloud-free mosaic, not a live picture: there are no clouds. The city lights on the night
  side (real day / night lighting) are NASA's "Earth at Night" picture of 2012, not tonight's.
- Esri World Imagery tiles are cached on the device but are not part of this repository.

## Image credits

- Earth: Esri World Imagery (downloaded at run time, not part of the repository).
- Ground heights: Terrain Tiles on AWS Open Data (Mapzen / Tilezen terrarium tiles; SRTM, GMTED, ETOPO1 and other public sources), downloaded at run time.
- Sky: NASA/Goddard Space Flight Center Scientific Visualization Studio, Deep Star Maps 2020 (svs.gsfc.nasa.gov/4851).
- Moon: NASA's Scientific Visualization Studio, CGI Moon Kit (svs.gsfc.nasa.gov/4720), LRO camera colour map.
