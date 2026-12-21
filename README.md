# Edith HUD

A heads-up display for VITURE Luma Ultra glasses, run from a Windows PC: a greeting, a clock and tracking
status, buttons you poke with your finger, and armoured gauntlets drawn over your hands with a palm blast.
Built with Unity and OpenXR.

| Back of the hand | Palm |
| --- | --- |
| <img src="docs/gauntlet-back.png" alt="Red and gold gauntlet, back of the hand" width="350"> | <img src="docs/gauntlet-palm.png" alt="Gauntlet palm with a glowing core" width="350"> |

*Renders of the gauntlet on a sample hand model, not captures through the glasses.*

## What it does

- **Greeting:** "Hello SP" with turning rings and a spoken welcome, fixed in the room.
- **Status:** a clock, head tracking (6DoF or 3DoF) and which hands are seen, following your view.
- **Buttons:** Replay, Suit up / Suit off and Quit. Poke them with your index finger. Pinch the bar under them
  to move them.
- **Gauntlets:** shaped to your hands from the tracked joints. The pieces fly in when you suit up.
- **Palm blast:** hold an open hand with the palm facing away from you to charge it, then push forward.
- **PC window:** shows the glasses' camera with the HUD over it.

The greeting is followed by the gauntlets going on by themselves, once.

### Keys in the PC window

| Key | Does |
| --- | --- |
| `C` | Lines the camera up with your hands: click your fingertips on the frozen picture |
| `,` `.` | How late the drawing is shown, to match the camera |
| `-` `=` | How far ahead the hands are drawn |
| `[` `]` and arrows | Size and position of the drawing |
| `R` | Forgets the camera measurement |
| `M` | Camera picture on or off |
| `H` | Hides the help |

## What is in here

This repository holds the HUD scene and the assets it uses, not a whole Unity project.

| Folder | Holds |
| --- | --- |
| `Assets/Scenes` | The `AssistantHud` scene |
| `Assets/Assistant` | The HUD and gauntlet scripts, shaders and greeting sound |
| `Assets/Viture`, `Assets/Yoga` | Hand tracking, hand outlines, poke buttons and the PC window |
| `Assets/Editor` | The build menu |

## What you need

- Unity 6000.0 (made with 6000.0.60f1), Built-in render pipeline
- Packages: XR Hands 1.5.1, XR Interaction Toolkit 2.6.5, XR Plug-in Management 4.5.1, OpenXR 1.18.1,
  Input System, uGUI 2.0
- The VITURE XR SDK (`com.viture.xr`), from VITURE
- Imported samples: XR Hands "HandVisualizer" and XR Interaction Toolkit "Starter Assets"
- TextMesh Pro Essential Resources (Window > TextMeshPro)
- VITURE Liquid as the active OpenXR runtime

## Build

1. Copy `Assets` into a Unity project that has the list above.
2. Turn on XR Plug-in Management for Windows.
3. Run **Build > PC VR HUD (OpenXR)**. The program is written to `Builds/PC/PcVrHud`.
