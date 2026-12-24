# KK_SPCRSkirt

**Language:** English | [日本語](README.ja.md)

A skirt physics plugin (BepInEx 5) for **Koikatu (KK)** and **Koikatsu Sunshine (KKS)**.  
It replaces vanilla skirt behavior to reduce skirt splitting, leg clipping, and sitting penetration, delivering natural cloth motion and surface contact.

---

## What It Can Do

- **Natural, cohesive cloth simulation (XPBD)**
  - Simulates the skirt as a connected XPBD cloth sheet (independent horizontal tension/compression, shear, vertical/horizontal bending, and hem slack) rather than independent bone chains, reducing unnatural splitting, sitting jitter, and leg clipping.
  - Works with both vanilla skirts and modded outfits/accessories (capes, ribbons, single-chain accessories, etc.), with optional per-group **Weight Cleanup** to strip unintended body-bone weight leakage on modded outfits.
- **Surface indentation and fine clipping reduction (Surface Deform)**
  - Adds natural cloth indentation when hands, forearms, other characters, or Studio items press against the skirt.
  - Smooths out minor clipping around the thighs and buttocks at the mesh vertex level, with pre-validation safeguards for corrupted/unreadable meshes.
- **Skirt grabbing and lifting (Skirt Grab)**
  - Grab and lift skirt hems using the character's own hands, another character's hands, or Studio items/FK bones (up to 4 slots; multi-layered skirts in the same group lift together with horizontal cloth spread).
- **Per-part physics groups & full-body collider tuning**
  - Organize clothing parts and accessories into separate physics groups with independent presets and physics settings.
  - Auto-fitted full-body colliders adapt to the character's body shape and can be toggled, resized, positioned, or muted per part with a live preview.
- **Animation integration & automatic saving**
  - Supports Timeline (`[O]` button) and VNGE Clip keyframe animation, as well as deterministic recording with VideoExport.
  - Settings are automatically saved into Studio scenes, character cards, and outfits, and can also be exported/imported as XML files.
- **Built-in English & Japanese UI**
  - Automatically follows your OS language (`auto`), with manual switching in the **`Settings`** tab or BepInEx F1 menu, plus custom JSON translation support and a built-in `XUnity.AutoTranslator` guard.

![Main Window (Basic Tab)](docs/images/ui_main_basic.png)

---

## Installation

Place the DLL matching your game into `BepInEx\plugins\` inside your game directory:

- **Koikatu (KK)**: `KK_SPCRSkirt.dll`
- **Koikatsu Sunshine (KKS)**: `KKS_SPCRSkirt.dll`

---

## Basic Usage

### Quick Start

1. With a character selected, press **`LeftAlt + S`** to open the configuration window (customizable via `Toggle Window Key` in BepInEx settings).
2. Turn **ON** the toggle switch in the top-left corner of the window to switch the character's skirt to SPCR physics.
3. In the **`Edit`** tab on the left pane, pick a preset from **`Preset`** (`MMDD_PleatedSkirt` / `MMDD_FlareSkirt` / `TightSkirt` / `SoftCloth`) and click **`Load`** to get started quickly.
4. Fine-tune stiffness, gravity, wind, and other parameters in the **`Basic`** tab on the right pane. If the skirt clips in a sitting pose, click **`Settle`** at the top of the right pane to drape it cleanly over the thighs.

### Common Features

- **Adding and grouping modded outfits or accessories**
  - Open the **`Assign`** tab on the left pane to assign unassigned outfits or accessories to a physics group.
  - To give different parts separate physics, create a new group under `Physics Groups` in the **`Settings`** tab.
- **Enabling hand/item indentation and fine clipping reduction (Surface Deform)**
  - In the **`Settings`** tab, enable **`Enable Surface Deform (Layer 2)`** and also turn ON **`Surface Deform (L2)`** for the target group.
- **Tuning body colliders**
  - Click **`Colliders`** at the bottom of the left pane to open the Colliders window, where you can toggle body parts per group, adjust collider sizes/offsets, or mute individual left/right parts.
  - Enable **`Debug Lines`** in the bottom bar of the main window to visualize colliders and cloth constraints in the 3D viewport.
- **Grabbing and lifting the skirt (Skirt Grab)**
  1. In the **`Settings`** tab under `Physics Groups`, turn ON **`Allow Grab`** for the target group.
  2. Click **`Grab`** at the bottom of the left pane and expand a slot (`Slot 0`–`3`).
  3. Move the character's hand (or choose another character's hand / a Studio item in Studio) near the skirt hem, click **`Pick`**, and turn **`Enabled`** ON.
- **Animating with Timeline**
  - When Timeline is installed, supported parameters display an **`[O]`** button on the right. Clicking `[O]` sends that parameter to Timeline's addable list so you can add a track and keyframe it.
- **Saving and sharing settings**
  - Settings are automatically saved with Studio scenes, character cards, and coordinate cards (Studio scene data takes priority on load).
  - Use **`Export`** / **`Import`** in the top-right corner of the window to save or load a character's full configuration as an XML file.

| Colliders Window | Skirt Grab Window |
|---|---|
| ![Colliders Window](docs/images/ui_colliders.png) | ![Skirt Grab Window](docs/images/ui_grab.png) |

### UI Tips

- The numeric box next to each slider supports direct keyboard input.
- Use the mouse wheel (including horizontal tilt wheel) over sliders to adjust values (hold **`Shift`** for fine steps, **`Ctrl`** for larger steps).
- Use **`[C]`** (Copy), **`[P]`** (Paste), and **`[R]`** (Reset) on rows or section headers to duplicate or reset values.
- Click **`Dark`** / **`Light`** in the header to switch the UI theme.
- Change the UI language (`auto` / `English (en)` / `日本語 (ja)`) or toggle **`Block AutoTranslator`** in the **`Settings`** tab (`Interface` card) or the BepInEx F1 menu.

---

## Config & Preset File Locations (KK / KKS)

- **BepInEx config file**: `BepInEx\config\spcr.skirt.cfg`
- **Built-in / user presets**: `BepInEx\config\SPCRSkirt\Presets\`
- **Custom language JSON overrides (optional)**: `BepInEx\config\SPCRSkirt\lang\` (or `lang\` next to the DLL)
- **Default XML export folder**: `BepInEx\config\SPCRSkirt\Exports\` (`Export` / `Import` remembers the last used folder)
- **Diagnostic log**: `BepInEx\config\SPCRSkirt\diagnostics.txt`

### Upgrading from v0.1.x to v0.2.0

The cloth solver was replaced with XPBD, so the settings format changed from `SchemaVersion 13` to `14`. v13 settings are **not converted**.

- **Scenes, character cards, and outfits**: v13 settings are not applied, so SPCR Skirt starts OFF with default values on those characters. The original data is kept until you explicitly turn SPCR Skirt on, change a setting, import XML, or load a preset for that character. After that, the next save stores the new v14 settings instead, so save under a new name if you want to keep the original.
- **Presets**: Built-in presets that still match the v0.1.7 defaults are updated automatically at startup. Other v13 presets are left untouched and shown with `[v13]`. `Restore Built-in` does not overwrite them; see [Updating Presets from v0.1.x](docs/PARAMETERS_REFERENCE.md#updating-presets-from-v01x) for the steps.
- **Going forward**: Load a v14 preset, readjust it if needed, and save the scene, card, or preset again.

---

## Bug Reports

When reporting an issue, please include as much of the following information as possible:

- **Environment**: Game (`KK` or `KKS`), mode (`Main`, `Maker`, `CharaStudio`, or `VR`), and plugin version
- **Steps to reproduce**: What actions trigger the issue (e.g., outfit/accessory change, loading a preset, clicking `Settle` or `Rebuild`, Grab `Pick`, saving/loading a scene)
- **Expected vs. actual behavior**: What you expected to happen and what actually happened
- **Log file**: `BepInEx\LogOutput.log` after reproducing the issue
- **Helpful extras**:
  - `BepInEx\config\SPCRSkirt\diagnostics.txt`, generated via **`Dump Skirt & Collider Info to Log`** in the `Debug & Info` window (for performance issues, follow the [recording steps](docs/HOW_IT_WORKS.md#25-performance-optimizations--diagnostics) first)
  - Screenshots of UI or visual/physics issues, or an exported XML config if applicable
  - Relevant outfit/accessory mods and notable installed plugins (such as `IllusionFixes`, `KKABMX`, `MoreAccessories`, `Timeline`, `VideoExport`, `VNGE`, or `StudioSoftBody`)

---

## Requirements & Compatibility

| Item | KK (`KK_SPCRSkirt.dll`) | KKS (`KKS_SPCRSkirt.dll`) |
|---|---|---|
| **Supported Games** | Koikatu (KK) Main Game, VR, CharaStudio | Koikatsu Sunshine (KKS) Main Game, VR, CharaStudio |
| **OS** | Windows | Windows |

### Required Plugins

The following plugins are required for your respective game (typically included in HF Patch, etc.):

| Plugin | Requirement | Role |
|---|---|---|
| **BepInEx 5** (with HarmonyX) | `5.x` (Mono) | Plugin loader and hooking framework |
| **IllusionModdingAPI (`KKAPI` / `KKSAPI`)** | **`1.45` or newer** | Character/scene controllers, Studio save/load, and Timeline integration API |
| **BepisPlugins (`ExtensibleSaveFormat`)** | KK / KKS edition | Automatic saving to character cards, outfits, and Studio scenes |

### Optional Integrations & Compatible Plugins

| Plugin | Integration / Compatibility |
|---|---|
| **Timeline** | Displays `[O]` buttons in the UI when installed, enabling keyframe interpolation for Grab, wind, gravity, BlendRatio, Surface Deform, and more |
| **VideoExport** | Provides deterministic fixed-step simulation during recording (`Exact Capture Step` ON) independent of frame rate |
| **VNGE (VNAnime2 / Clip2)** | Supports keyframe animation via VNGE's built-in `Generic Component Tracker (GCT)` |
| **ABMX (`KK_ABMX`)** | Automatically tracks body/bone edits and refits colliders and rest lengths |
| **MoreAccessories** | Automatically detects outfits and accessories beyond the default 20 accessory slots |
| **KKShadersPlus** | Enable `Surface Deform Update Tangents` to preserve normal-map/tangent shading quality |
| **StudioSoftBody** | Automatically detects mesh-ownership conflicts on the same `SkinnedMeshRenderer` and safely suspends/skips Layer 2 & Weight Cleanup while keeping Layer 1 active (see [`docs/HOW_IT_WORKS.md`](docs/HOW_IT_WORKS.md) for single-mesh dress limitations) |
| **IllusionFixes** | Works alongside outfit-change safeguards to avoid errors from destroyed bones |
| **XUnity.AutoTranslator** | Built-in IMGUI guard (`Block AutoTranslator`, ON by default) prevents unwanted machine translation, layout breaks, and translation burst errors on SPCR Skirt windows |

---

## Detailed Documentation

For technical internals and the complete parameter reference, see the files under `docs/`:

| Document | Description |
|---|---|
| [`docs/HOW_IT_WORKS.md`](docs/HOW_IT_WORKS.md) | Detailed overview of skirt/bone detection, two-layer physics architecture, colliders, Grab, Timeline / VNGE integration, and save behavior |
| [`docs/PARAMETERS_REFERENCE.md`](docs/PARAMETERS_REFERENCE.md) | Full reference of all parameters, ranges, defaults, expected behavior, built-in presets, and tuning recipes |
| [`docs/REFERENCES.md`](docs/REFERENCES.md) | List of referenced physics engines, algorithms, and related plugins with links |

---

## Building from Source (For Developers)

With the .NET SDK installed, reference assemblies are restored automatically via NuGet—no local game path configuration is required:

```powershell
dotnet build src/KK_SPCRSkirt/KK_SPCRSkirt.csproj -c Release
dotnet build src/KKS_SPCRSkirt/KKS_SPCRSkirt.csproj -c Release
dotnet run --project tests/SkirtSurfaceSolverTests/SkirtSurfaceSolverTests.csproj -c Release
```

---

## License

- This repository is licensed under the **MIT License** ([`LICENSE`](LICENSE)).
- See [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md) for third-party licenses and referenced algorithms.
