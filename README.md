# ISS View

A VR view of the Earth from the International Space Station, for Meta Quest 2 / 3. You are the station: you sit at
its current real position and travel along its orbit at its real speed, with the Earth scrolling below and the Sun,
the Moon and the stars in their real directions.

- Unity **6000.6.11f1**, built-in render pipeline, OpenXR, Input System.
- The scene file is empty; everything is built at run time by `Assets/Scripts/Viewer.cs`.

## What you see

| Thing | How it is done |
|---|---|
| Station position | A current TLE is downloaded (CelesTrak, with wheretheiss.at as a fallback; cached for 3 hours) and propagated (Kepler orbit plus the secular J2 drift). Checked against a live ISS position service: about 10 km off, which the station covers in 1.3 seconds. |
| Earth | Esri World Imagery tiles on a sphere, level of detail by ground distance: zoom 8 below you, 7 / 6 / 5 towards the horizon, zoom 3 for the whole globe. Tiles are downloaded as you move, cached on disk and released behind you. |
| Atmosphere | A thin bright line on the horizon fading through blue into black, computed per pixel from the height at which the view ray passes the Earth; a pale haze over the ground towards the limb; a faint green airglow band on the night side. |
| Place names | Cities, seas and landmarks are labelled on the globe as you pass over them (a hand-written list of about 250 places, with more detail over Türkiye). More names appear the lower you fly. |
| Day and night | By default the whole Earth is lit. With real lighting the terminator follows the real direction of the Sun. |
| Sun | A disc of the real angular size with a halo, in its real direction. It disappears behind the Earth when the station enters the Earth's shadow. |
| Moon | In its real direction, with the right phase and the real surface (NASA LRO colour mosaic, `MoonMap.jpg`); the near side faces the Earth. Drawn 3 times larger than real so the surface is visible in the headset. Libration is left out. |
| Sky | A real all-sky image (NASA SVS "Deep Star Maps 2020": Hipparcos, Tycho-2 and Gaia stars plus the Milky Way; `StarMap.jpg`, 8192 x 4096, tone-mapped from the 8k EXR), tied to the inertial frame in right ascension / declination. The Magellanic Clouds and the Andromeda galaxy are where they really are. Hidden by the daytime sky below about 70 km. |

Scale: 1 unit = 1 km (Earth radius 6371 units, the surface about 420 units below). Angular sizes and speeds are real.
Forward (+Z) is the direction the station is travelling in, up (+Y) is the zenith.

## Controls

The app starts on the station's real orbit at the **next time it passes over Türkiye**, so there is land to look at
straight away; the left panel shows how far ahead of real time that is (`ISS ORBIT  +6.2 h`). One button takes you to
where the station really is right now, the sticks let you fly freely.

| Input | Action |
|---|---|
| Head | Look around |
| Right stick | Fly over the Earth in the direction you are **looking**: forward / back along your view direction, left / right sideways. Faster the further you push and the higher you are. |
| Left stick forward / back | Climb / descend, from 100 000 km down to 1 km above the ground. From 1 500 km up the view tilts step by step so that the Earth comes in front of you as a globe (fully from 20 000 km); place names are hidden above 5 000 km. Below 150 km the orbital motion fades out and stops at the ground (the clock slows with it), so you can hover over a place; the right stick still moves you. |
| Left stick left / right | Turn by 30° |
| A or X button | ISS mode: the station's real position, in real time |
| B or Y button | Lighting: always day (the default, the whole Earth is lit) / real day and night |
| Editor / desktop, no headset | W / S fly forward / back, A / D sideways, E / Q up / down, R or Space = ISS mode, N = lighting, hold the right mouse button to look around |

Two telemetry panels (see-through blue) are fixed to the left and right of the view, a little above its centre:

- Left: mode (ISS LIVE / ISS ORBIT with the time offset / FREE FLIGHT), date and time in UTC, time in Türkiye (UTC+3),
  latitude, longitude, altitude, lighting mode.
- Right: orbital speed, speed over the ground, heading, orbit period, daylight / eclipse, source and age of the orbit
  data, and what the A / X and B / Y buttons do.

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

To check the scene without a headset: **ISS View > Capture preview images** (`Logs/cap_*.png`).

## Files

| File | Contents |
|---|---|
| `Assets/Scripts/Viewer.cs` | Camera rig, head tracking, free-flight controls, telemetry panels |
| `Assets/Scripts/OrbitScene.cs` | Station position, Earth tiles, Sun, Moon, stars |
| `Assets/Scripts/Places.cs` | Place names and their labels |
| `Assets/Scripts/Astro.cs` | Julian date, sidereal time, Sun and Moon formulas, TLE parsing and propagation |
| `Assets/Resources/IssView/*.shader` | Earth, atmosphere, stars, Moon, Sun and panel shaders |
| `Assets/Editor/ProjectSetup.cs` | Scene setup, Quest build, preview capture |
| `Assets/Editor/QuestXrSetup.cs` | Configures OpenXR from code |
| `Assets/Editor/QuestManifest.cs` | Marks the app as boundaryless, so the headset does not draw the Guardian grid |

## Limits

- If the orbit data cannot be downloaded and there is no cached copy, a sample orbit with the station's shape is
  shown instead and the position is not the real one. A warning is written to the log.
- The orbit propagation is not full SGP4; expect an error of the order of ten kilometres with a fresh TLE, more as
  the TLE ages. The TLE is refreshed every 6 hours.
- The imagery is a cloud-free mosaic, not a live picture: there are no clouds and no city lights on the night side.
- Esri World Imagery tiles are cached on the device but are not part of this repository.

## Image credits

- Earth: Esri World Imagery (downloaded at run time, not part of the repository).
- Sky: NASA/Goddard Space Flight Center Scientific Visualization Studio, Deep Star Maps 2020 (svs.gsfc.nasa.gov/4851).
- Moon: NASA's Scientific Visualization Studio, CGI Moon Kit (svs.gsfc.nasa.gov/4720), LRO camera colour map.
