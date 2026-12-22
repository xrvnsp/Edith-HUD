# Edith HUD

A heads-up display for VITURE Luma Ultra glasses, run from a Windows PC: a greeting, a clock and tracking
status, buttons you poke with your finger, and armoured gauntlets that assemble over your hands, with a palm
blast and a finger-snap finale. Built with Unity and OpenXR.

<p align="center"><img src="docs/demo.gif" alt="The gauntlet assembling from the fingertips, charging and firing" width="480"></p>

*The suit-up, the charge and the blast, rendered on a sample hand model (an animated picture, not a capture
through the glasses).*

| Back of the hand | Palm |
| --- | --- |
| <img src="docs/gauntlet-back.png" alt="Red and gold gauntlet, back of the hand" width="350"> | <img src="docs/gauntlet-palm.png" alt="Gauntlet palm with a glowing core" width="350"> |

## What it does

- **Greeting:** "Hello SP" with turning rings and a spoken welcome, fixed in the room.
- **Status:** a clock, head tracking (6DoF or 3DoF) and which hands are seen, following your view.
- **Buttons:** Replay, Suit up / Suit off and Quit. Poke them with your index finger. Pinch the bar under them
  to move them.
- **Gauntlets:** shaped to your hands from the tracked joints. When you suit up they assemble in about two and
  a half seconds: plates appear at the fingertips and slide on finger by finger, back toward the knuckles, then
  the knuckle guards and joint pins snap in, the back and palm plates close over the hand, the forearm cuff locks
  on and the palm core lights up, with a clank at each stage.
- **Palm blast:** hold an open hand with the palm facing away from you to charge it. Light gathers in the palm
  and sparks are drawn into it. Push forward, or hold on a moment, and it fires: a muzzle flash, a crackling
  white-cyan beam with a soft halo, shock rings, flying sparks and a flare where it lands.
- **Finger snap:** press the thumb and middle finger together and flick the middle finger onto the palm. A
  click, then a deep boom as the view washes white and the HUD disappears; "LOVE YOU 3000" types out as the
  white clears, stays a few seconds and fades, and the HUD returns. The flash is held to about 60% of full
  white, as a whole view at full brightness is a heavy load for the glasses.
- **PC window:** shows the glasses' camera with the HUD over it.

The greeting is followed by the gauntlets going on by themselves, once. The snap works with or without the suit.

### Keys in the PC window

| Key | Does |
| --- | --- |
| `C` | Lines the camera up with your hands: click your fingertips on the frozen picture |
| `,` `.` | How late the drawing is shown, to match the camera |
| `-` `=` | How far ahead the hands are drawn |
| `[` `]` and arrows | Size and position of the drawing |
| `R` | Forgets the camera measurement |
| `M` | Camera picture on or off |
| `N` | Plays the finger-snap finale, for trying it without a snap |
| `H` | Hides the help |

## What is in here

A complete Unity project with just the HUD.

| Folder | Holds |
| --- | --- |
| `Assets/Scenes` | The `AssistantHud` scene |
| `Assets/Assistant` | The HUD and gauntlet scripts, shaders (armour, HUD lines and a glow shader for flashes, beams and sparks) and the greeting sound |
| `Assets/Viture`, `Assets/Yoga` | Hand tracking, hand outlines, poke buttons and the PC window |
| `Assets/Editor` | The build menu |
| `Assets/Samples` | Unity sample hand models and input actions |
| `Assets/TextMesh Pro` | TextMesh Pro Essential Resources |
| `Assets/XR`, `Assets/XRI`, `ProjectSettings` | XR and project settings, with OpenXR on for Windows |
| `Packages` | The Unity packages, which Unity downloads on first open |

The sample assets and TextMesh Pro resources are under their own licences.

## What you need

- Unity 6000.0.60f1 with Windows build support
- To run it: VITURE Luma Ultra glasses, with VITURE Liquid as the active OpenXR runtime

The VITURE SDK is not needed, as the program reaches the glasses through OpenXR.

## Build

1. Clone this repository and open the folder in Unity.
2. Run **Build > PC VR HUD (OpenXR)**. The program is written to `Builds/PC/PcVrHud`.
