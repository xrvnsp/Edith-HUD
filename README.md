# Edith HUD

A hands-free display for **VITURE Luma Ultra** glasses on Windows. Charge a palm blast, draw a portal in the air or aim a web with your index finger. Edith uses OpenXR for head and hand tracking.

[Download the latest release](https://github.com/xrvnsp/Edith-HUD/releases/latest) · [Controls](#controls) · [Build from source](#build-from-source)


## Live demo

[![Watch the Edith HUD live demo](docs/edith-hud-demo.jpg)](docs/edith-hud-demo.mp4)

[Watch or download the 33-second demo (MP4, 6.7 MB)](docs/edith-hud-demo.mp4). See the gauntlets assemble and fire a palm blast, a gesture-drawn portal, and wrist webs. Recorded from the Windows app view; not through the glasses.

| Iron Man | Dr Strange | Web |
| :---: | :---: | :---: |
| <img src="docs/gauntlet-palm.png" alt="Gold gauntlet with a glowing palm core" width="245"> | <img src="docs/mystic-nebula.png" alt="Gold gateway looking into a nebula" width="300"> | <img src="docs/web-glove.png" alt="Crimson glove with gold trim and cyan channels" width="245"> |

*The images and animation here are Unity renders using sample hands. The glasses are see-through, so black areas leave the room visible.*

## Run on Windows

1. Connect the glasses to a Windows 11 PC with an NVIDIA GeForce GPU. Start VITURE Liquid and make it the active OpenXR runtime.
2. Download the **win-x64.zip** file from [Releases](https://github.com/xrvnsp/Edith-HUD/releases/latest). Extract the entire archive.
3. Launch **PcVrHud.exe**. Keep the data folder and DLLs beside it. The PC window shows the camera feed with the HUD overlaid.

### Choose a mode

After “Hello SP”, poke a button with your index finger. Pinch the bar below the buttons to move the menu. The greeting, clock, tracking indicators and buttons disappear when a mode starts.

<p align="center"><img src="docs/mode-buttons.png" alt="Web above Replay, Iron Man, Dr Strange and Quit, with a grab bar below" width="540"></p>

**Return to the menu** by pinching thumb and index finger on both hands for one second. You can also press the active mode’s number key again.

## Web

Point your index finger and center the dot on the target. Keep the index finger extended, spread your thumb and pinky, and fold the middle and ring fingers to make 🤟. The sight locks as you close your fingers. Open your hand to rearm.

| Wrist launcher | Web impact |
| :---: | :---: |
| <img src="docs/web-glove.png" alt="Satin red glove with a luminous cuff" width="320"> | <img src="docs/web-impact.png" alt="A web spreading into a blue radial pattern" width="320"> |

Both wrists fire independently. The strand follows your wrist while the far end stays fixed. It catches on virtual colliders or opens four metres away. Physical walls aren't mapped. Losing tracking hides the glove and won't fire a second shot when your hand returns.

## Dr Strange

Move either index finger to leave a gold trail. Draw a circle about 20 cm across in either direction within 2.5 seconds. The gateway opens at eye level two metres ahead. Draw another circle or press **W** to change skies. The view also changes every 18 seconds.

| Nebula | Multiverse | Twin dawn |
| :---: | :---: | :---: |
| <img src="docs/mystic-nebula.png" alt="Stars and nebula" width="300"> | <img src="docs/mystic-multiverse.png" alt="Folded bands of light" width="300"> | <img src="docs/mystic-dawn.png" alt="Two suns and a ringed planet" width="300"> |

Hold a palm facing away from you to see a small rotating circle. The portal shader draws all three skies procedurally.

## Iron Man

The gauntlets assemble from fingertips to cuff. Face an open palm away from you to charge the core. Push forward or keep holding to fire.

<p align="center"><img src="docs/demo.gif" alt="Gauntlet assembly, charge and palm blast" width="460"></p>

| Back of hand | Palm |
| :---: | :---: |
| <img src="docs/gauntlet-back.png" alt="Red and gold articulated plates" width="300"> | <img src="docs/gauntlet-palm.png" alt="Charged palm core" width="300"> |

**Flash warning.** The snap finale includes a bright full-view flash. To trigger it, press thumb and middle finger together and flick the middle finger toward your palm. “LOVE YOU 3000” appears as the flash fades.

## Controls

| Key | Action |
| --- | --- |
| `1` / `2` / `3` | Iron Man / Dr Strange / Web. Repeat the active key to return to the menu. |
| `W` / `N` | Change an open portal’s sky / test the Iron Man finale. |
| `M` / `H` | Toggle the camera picture / help. |
| `C` / `R` | Calibrate by clicking fingertips on the frozen picture / reset calibration. |
| `,` / `.` | Adjust the PC overlay delay. |
| `-` / `=` | Adjust hand motion prediction. |
| `[` / `]` and arrows | Resize and reposition the overlay. |

If the glasses disconnect, reconnect them and restart Liquid before relaunching the HUD. Short tracking gaps can hide the hand effects. Gesture thresholds and visual comfort still need testing on physical glasses.

## Build from source

Open the repository in **Unity 6000.0.60f1** with Windows build support. Let Unity restore packages, then select **Build > PC VR HUD (OpenXR)**. The executable is written to `Builds/PC/PcVrHud/PcVrHud.exe`. No separate VITURE SDK is required.

| Path | Contents |
| --- | --- |
| `Assets/Scenes/AssistantHud.unity` | XR rig and HUD entry point |
| `Assets/Assistant` | Runtime HUD, gesture effects, shaders and audio |
| `Assets/Viture`, `Assets/Yoga` | Tracking, hand prediction, poke controls and PC mirror |
| `Assets/Editor` | Windows build menu and glove mesh import |
| `Assets/XR`, `Assets/XRI`, `ProjectSettings`, `Packages` | OpenXR, input and Unity configuration |

### Publishing

Pushing a version tag such as `v0.1.0` runs [Publish release](https://github.com/xrvnsp/Edith-HUD/actions/workflows/release.yml). The workflow uses `docs/releases/<tag>.md` when available and otherwise generates notes. Build the Windows player locally, zip the contents of `Builds/PC/PcVrHud` and attach the ZIP and its SHA-256 checksum to the release.

Unity sample assets and TextMesh Pro resources retain their own licences. This independent fan project uses original armour, glove and gateway designs. It is unaffiliated with Marvel or Disney.
