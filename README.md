# Edith HUD

A heads-up display for VITURE Luma Ultra glasses on a Windows PC: a greeting, a clock and tracking status, a
button dock you poke with your finger, and armoured gauntlets drawn over your hands with a palm blast.

This repository holds the HUD scene and the assets it uses, not a whole Unity project.

## What you need

- Unity 6000.0 (built with 6000.0.60f1), Built-in render pipeline
- Packages: XR Hands 1.5.1, XR Interaction Toolkit 2.6.5, XR Plug-in Management 4.5.1, OpenXR 1.18.1,
  Input System, uGUI 2.0
- The VITURE XR SDK (`com.viture.xr`), from VITURE
- Imported samples: XR Hands "HandVisualizer" and XR Interaction Toolkit "Starter Assets"
- TextMesh Pro Essential Resources (Window > TextMeshPro)
- VITURE Liquid as the active OpenXR runtime

## Use

Copy `Assets` into your project, turn on XR Plug-in Management for Windows, then run
**Build > PC VR HUD (OpenXR)**. The program is written to `Builds/PC/PcVrHud`.

Hold an open palm facing away from you to charge the blast, then push forward.
In the PC window: C lines the camera up with your hands, H hides the help.
