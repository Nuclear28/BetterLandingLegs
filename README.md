# Better Landing Legs™

A lightweight Kerbal Space Program mod that improves landing leg stability on slopes, during time warp, and when loading vessels from KSC or entering physics range.

## Features
- **Load & Time Warp Stabilization** Temporarily locks landed vessels with a single `FixedJoint` on `rootPart` and softens landing leg springs for a few seconds after exiting time warp, loading from the Tracking Station, or entering physics range—helping prevent ships from bouncing or flipping.
- **Anchor Mode (Grip):** Increases landing leg friction safely (`1.0x–3.5x`) when grounded and nearly stationary.
- **Instant Throttle Release:** Applying throttle immediately releases the stabilization lock.
- **Localized UI:** Includes English (`en-us`) and Russian (`ru`) localization.
- **ReStock & ReStock+ Compatible:** Works automatically with stock, ReStock, and ReStock+ landing legs via ModuleManager.

## Dependencies
- **ModuleManager** (required)

## Installation
1. Download the latest release zip.
2. Copy `GameData/BetterLandingLegs` into your KSP `GameData` folder.
3. Make sure `ModuleManager` is installed in `GameData`.

## License
MIT License — see `LICENSE` for details.