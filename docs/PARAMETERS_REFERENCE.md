# Parameters Reference & Expected Behavior

**Language:** English | [日本語](PARAMETERS_REFERENCE.ja.md)

Target plugin: `KK_SPCRSkirt` / `KKS_SPCRSkirt` v0.2.1 (GUID: `spcr.skirt` / Toggle window: `LeftAlt + S`)

> The screenshots on this page were taken on v0.1.0. Where a label or value differs, the tables below describe v0.2.0.

---

## 1. UI Layout & Common Controls

- **4-Window Layout**:
  - **Main Window**: Left pane (`Edit` / `Assign (N)` tabs, search filter, Group dropdown, per-group Preset bar, slot list, and `Colliders` / `Grab` launchers), right pane (`Basic` / `Advanced` / `Settings` tabs), bottom Debug bar (`Debug Lines` / `Selected Only` + 13-color legend), and footer (`Debug` launcher).
  - **3 Independent Sub-Windows**: **`Colliders`**, **`Grab`**, and **`Debug & Info`** (each can be dragged and toggled independently).
- **Slot Selection & XYZ Axis Gizmo**: Clicking a slot card in the left pane (`Edit` or `Assign`) draws a small XYZ axis gizmo at that part's position on the character (visible while the window is open, even with `Debug Lines` OFF).
- **Sliders & Direct Input**: Drag along a slider track/thumb for continuous adjustment, or type directly into the numeric box on the right (`Enter` to confirm).
- **Mouse Wheel & Horizontal Tilt Wheel**:
  - **Horizontal tilt wheel (Win32 `WM_MOUSEHWHEEL`)**: Tilt right to increase or left to decrease over any slider or numeric field across Main, `Colliders`, and `Grab` windows (responds immediately even right after vertical scrolling).
  - **Vertical wheel**: Protected against accidental changes during pane scrolling (`0.45s` after scrolling or `< 0.20s` hover). Pause briefly on the control, or hold `Shift` / `Ctrl` while scrolling to adjust the value.
  - Modifiers: **`Shift`** = 1/10 fine step, **`Ctrl`** = 5× coarse step.
- **`[C]` / `[P]` / `[R]` Buttons**:
  - On section headers / collider part accordions: Copy, Paste, or Reset the entire section or part to baseline.
  - On individual rows: Copy, Paste (auto-clamped to valid range), or Reset that single value.
- **`[O]` Button (Timeline installed only)**: Sends only that parameter to Timeline's addable list (highlighted while active; click again to deselect). Physics parameters (`phys.*`) are sent **per physics group**.
- **2-Point Curves (`Root (t=0)` → `Tip (t=1)`)**: Set values at the waist/root and hem/tip; intermediate bones interpolate linearly.

---

## 2. Main Header, Left Pane & Slot Management

| Control | Type / Options | Scope | Description & Expected Behavior |
|---|---|---|---|
| **Enable SPCR Skirt** (top-left toggle) | Toggle (default `OFF`) | Character global | Turns ON SPCR skirt physics and pauses vanilla `DynamicBone`. Turns OFF to restore vanilla behavior. |
| **Export / Import** (top-right) | Button (native dialog) | Full character | Exports/imports all groups, slot assignments, and global settings for the selected character via native Windows file dialogs (remembers last folder). Only `SchemaVersion = 14` XML is accepted; importing v13 or earlier (or v15 or later) leaves the current settings unchanged. |
| **Settle / Warp / Reset / Rebuild** (top of right pane) | 4 Buttons | Character global | `Settle`: Force-drapes the skirt over the thighs for the current pose.<br>`Warp`: Clears velocity/inertia after teleporting.<br>`Reset`: Resets Layer 1 and Layer 2 to initial state.<br>`Rebuild`: Re-runs outfit detection, bone build, colliders, and Layer 2 setup. |
| **Edit / Assign (N)** (left pane tabs) | Tab | View switch | `Edit`: Manage slots assigned to the selected group and load group presets.<br>`Assign (N)`: Browse unassigned (OFF) slots (`Other Accessory / Cloth Groups` and `Single-Chain Accessories`) and assign them to groups. Both tabs support `Filter:` search across slot names and clothing/accessory item names. |
| **Group Selector** (top of `Edit`) | Dropdown | Active group | Selects the physics group to edit (scrollable for many groups). Empty groups with 0 slots can still be selected and configured ahead of time. |
| **Preset (`<` / `{name}` / `>` / `Load`)** | Preset bar | Selected group physics only | Overwrites the selected group's `Basic` / `Advanced` physics values without touching `Settings` or `Enabled`. `CustomPhysics` is created lazily only when values are edited afterward. Presets that cannot be read show a tag such as `[v13]`, and `Load` on them leaves the settings unchanged. |
| **Per-Slot Group Assignment** | Dropdown | Per slot (Rebuild) | Assigns a slot to `OFF (Unassigned)` or any physics group. Single-chain accessories (`Single-Chain Accessories`) default to OFF; when assigned manually, horizontal constraints, `RingAntiTwist`, and loop closure are automatically disabled. |
| **Max Depth** (`Auto` / `<` `2`..`16` `>`) | Stepper (default `Auto`) | Per slot (Rebuild) | Limits how many bone levels down each chain are simulated. Useful to restrict mini-skirts or jacket hems to `2`–`3` for stability. |
| **Colliders / Grab / Debug** Launchers | Toggle buttons | Windows | Opens/closes each independent sub-window (`Colliders` and `Grab` at bottom of left pane; `Debug` at bottom-right footer). |

---

## 3. `Basic` Tab (Selected Group Core Physics)

![Main Window - Basic Tab](images/ui_main_basic.png)

### Core Physics

| Parameter | Range / Options | Default | Timeline `[O]` | Description & Expected Behavior |
|---|---|---|---|---|
| **SubSteps** | `1 .. 8` | `2` | — | Time subdivisions per physics step. **Higher** values reduce clipping and jitter during fast dances or turns at the cost of CPU time. Typical: `2`–`4`. |
| **Relaxation** | `1 .. 8` | `3` | — | Constraint and collision solver iterations per substep. **Higher** values resist stretching and reduce leg clipping but feel stiffer and cost more CPU. |
| **Hardness (Root→Tip)** | `0.0 .. 30.0` | `3.00 → 0.15` | — | Spring force pulling bones back toward their animated pose. **Higher** keeps the skirt rigid to the animation; **lower** lets gravity, wind, and grabs move it freely (higher Root, lower Tip looks most natural). |
| **Resistance (Root→Tip)** | `0.0 .. 20.0` | `1.00 → 5.00` (default preset: `1.50 → 4.50`) | — | Air drag / damping. **Lower** creates light, fluttering motion; **higher** feels heavier and settles quickly. |
| **Gravity Y** | `-25.0 .. 25.0` | `-9.80` | Vector3 row | Vertical gravity acceleration (m/s²). **More negative** hangs heavier; **`-4` to `-6`** gives a light chiffon feel; **positive** values lift the skirt upward. |
| **Horizontal Tension** | `0.0 .. 1.0` | `0.65` | Yes (group) | Horizontal stiffness when the hem spreads **wider** than its rest width. **Primary control for flare**: lower allows wider flaring; higher keeps the hem tight. |
| **Horizontal Compression** | `0.0 .. 1.0` | `0.45` | Yes (group) | Horizontal stiffness when the hem collapses **narrower** than its rest width. Lower lets pleats fold inward; higher preserves cylindrical volume. |
| **Shear Stiffness** | `0.0 .. 1.0` | `0.30` | — | Diagonal stiffness of the cloth sheet. Higher resists skewing; lower drapes more loosely. Requires `Compute Shear` ON. |
| **Point Radius** | `0.000 .. 0.050` | `0.008` | — | Collision radius (m) of each bone point. **Higher** adds clearance and reduces clipping, but too high makes the skirt float off the body. |
| **Surface Collision (Pushout)** | Toggle | `ON` | — | Resolves body collisions against **polygon faces** between adjacent chains, strongly reducing legs poking through gaps between bone chains. |
| **Loop Mode** | `Auto` / `Loop` / `Open` | `Auto` | — | Controls whether the circumference closes. `Auto` closes full skirts and leaves open coats/panels open; override manually only if detection disagrees. |
| **Angle Limit (Prevent Flip)** | Toggle | `ON` | — | Enables bend-angle limits to prevent extreme folding or permanent flip-ups. |
| **Limit Angle (deg)** | `45 .. 160` (Adv: `0..180`) | `115` | — | Maximum allowed bend angle (°). Too small (e.g., `45°`) prevents draping over thighs when sitting; too large (e.g., `160°`) makes sudden spins flip more easily. Recommended for sitting: `95–125°`. |
| **Auto Settle on Init** | Toggle | `ON` | — | Runs `Settle` automatically right after enabling or rebuilding to clear initial penetration in seated poses. |
| **Auto Settle on Pose Snap** | Toggle | `ON` | — | Automatically runs `Settle` when a sudden pose change (pose load, VMD jump) is detected. |

### Wind

| Parameter | Range | Default | Timeline `[O]` | Description & Expected Behavior |
|---|---|---|---|---|
| **Wind X / Y / Z** | `-20.0 .. 20.0` | `0, 0, 0` | Yes (`Wind Force` Vector3, group) | World-space wind vector. Lower `Horizontal Tension` lets the hem billow wider in the wind; higher values keep the sway subtle. |

---

## 4. `Advanced` Tab (Selected Group Advanced Physics)

### Solver & Limits

![Advanced Tab - Solver & Limits](images/ui_main_advanced_solver.png)

| Parameter | Range | Default | Timeline `[O]` | Description & Expected Behavior |
|---|---|---|---|---|
| **Stabilization FPS** | `30 .. 144` | `60` | — | Target fixed simulation step rate. Leave at `60` for normal use. |
| **Max Loop Count** | `1 .. 6` | `2` | — | Maximum catch-up steps per frame when frame rate drops. Higher avoids slow-motion at low FPS at higher CPU cost. |
| **Max DeltaTime** | `0.016 .. 0.100` | `0.05` | — | Maximum frame delta clamp (sec) to prevent explosions during loading hitches. |
| **Animation BlendRatio** | `0.0 .. 1.0` | `0.0` | Yes (group) | Blend toward animated pose (`0` = full physics, `1` = pure animation). Keyframing to `0.3–0.6` in Timeline during extreme motion prevents breakups. |
| **Root Slide Limit** | `-1.0 .. 10.0` | `2.0` | — | Linear speed threshold for clamping excessive trailing during fast character translation (`-1` disables). |
| **Root Rotate Limit** | `-1.0 .. 720.0` | `360.0` | — | Angular speed threshold (°/s) for clamping excessive trailing during rapid spins (`-1` disables). |
| **Reset Delay (sec)** | `0.0 .. 2.0` | `0.0` | — | Delay (sec) before resuming physics after enable or reset. |
| **Gravity X / Z** | `-20.0 .. 20.0` | `0.0` | Yes (`Gravity` Vector3, group) | Horizontal gravity components for tilted scenes or stylized effects. |
| **Wind -> Anim Blend** | Toggle | `OFF` | — | Modulates `BlendRatio` based on wind magnitude. Normally `OFF`. |

### Curves (Root → Tip)

![Advanced Tab - Curves](images/ui_main_advanced_curves.png)

| Parameter | Range | Default | Description & Expected Behavior |
|---|---|---|---|
| **Gravity Scale** | `0.0 .. 5.0` | `1.0 → 1.0` | Gravity multiplier. Increasing Tip pulls only the hem downward more heavily. |
| **Wind Force Scale** | `0.0 .. 5.0` | `1.0 → 1.0` | Wind multiplier (also scaled internally by depth). Higher Tip flutters the hem edge more strongly. |
| **Friction Curve** | `0.0 .. 1.0` | `0.7 → 0.7` | Per-depth multiplier on global `Collider Friction`. |
| **Horizontal Slack** | `0.0 .. 0.20` | `0.0 → 0.015` | Extra width (m) that horizontal structural constraints allow before `Horizontal Tension` starts pulling back. It affects **horizontal structure only**, not shear or bending. Raise Tip to widen the hem without softening `Horizontal Tension`. |

### Constraints

![Advanced Tab - Constraints & Edge Collisions](images/ui_main_advanced_constraints.png)

| Parameter | Range / Options | Default | Description & Expected Behavior |
|---|---|---|---|
| **Compute Structural Vertical** | Toggle | `ON` | Vertical bone-length constraint. **Keep ON** to prevent the skirt from stretching vertically. |
| **Compute Structural Horizontal** | Toggle | `ON` | Horizontal distance constraint between adjacent chains; maintains ring cohesion. |
| **Compute Shear** | Toggle | `ON` | Diagonal shear constraint, tuned with `Shear Stiffness` in the `Basic` tab. In v0.2.0 it is a compliant XPBD constraint and is ON in the defaults and all built-in presets. |
| **Ring Anti-Twist (Stop Spin)** | `0.0 .. 1.0` | `0.35` | Dedicated correction that reduces hula-hoop twisting around the waist axis without blocking gravity or flaring (closed loops only; typical `0.25–0.55`). |
| **Compute Bending Vertical / Horizontal** | Toggle | `ON` / `ON` | Skip-one bending constraints; prevent sharp creases and cylinder collapse. |
| **Bending Vertical / Bending Horizontal** | `0.0 .. 1.0` | `0.40` / `0.35` | Stiffness of the vertical and horizontal bending constraints. Higher keeps smoother, firmer curves; lower folds more easily. |
| **Vertical Stiffness** | `0.0 .. 1.0` | `1.00` | Stiffness of the vertical bone-length constraint. `1.00` is rigid; lower values let the skirt stretch vertically. |

### Edge Collisions & Angle Lock

| Parameter | Range | Default | Description & Expected Behavior |
|---|---|---|---|
| **Collide Struct Vertical / Horizontal / Shear** | 3 toggles | `ON` / `ON` / `OFF` | Tests body collisions along constraint edges (segments) in addition to point spheres. Each edge type is switched independently and works even when that type's stiffness is `0`, as long as its `Compute` toggle is ON. |
| **Collision Return Start / Speed** | `0.0 .. 1.0` / `0.0 .. 5.0` | `0.5` / `0.5` | Threshold and speed for restoring collider radius when returning from high `BlendRatio` to physics. |
| **Use Limit Angles / Limit Angle / Limit From Root / Limit Power** | Toggle / `0..180` / Toggle / `0..1` | `ON` / `115` / `ON` / `1.0→1.0` | `Limit From Root` ON measures angle limits against the parent rest pose; OFF measures against the previous simulated segment. `Limit Power` controls return strength. |

### Settle / Unbury

![Advanced Tab - Edge Collisions, Settle & Fake Wave](images/ui_main_advanced_settle.png)

| Parameter | Range | Default | Description & Expected Behavior |
|---|---|---|---|
| **Settle Steps** | `4 .. 60` | `24` | Number of pre-simulation steps during `Settle`. Higher settles more thoroughly. |
| **Settle Flare Angle (deg)** | `0 .. 45` | `30` | Initial outward flare angle (°) at the start of `Settle` to lift the hem clear of the thighs. Raise to ~`35°` if seated clipping remains. |
| **Settle Damping** | `0.50 .. 0.98` | `0.82` | Velocity damping during `Settle`. Lower comes to rest faster without bouncing. |
| **Pose Snap Root Dist / Root Angle / Thigh Angle** | `0.05..2.0` / `15..180` / `15..180` | `0.25` / `50` / `55` | Thresholds (waist move m, waist rotation °, thigh rotation °) that trigger `Auto Settle on Pose Snap`. Raise these if it triggers falsely during fast dances. |

### Fake Wave

| Parameter | Range | Default | Timeline `[O]` | Description & Expected Behavior |
|---|---|---|---|---|
| **Is Fake Wave** | Toggle | `OFF` | — | Adds a subtle procedural ripple to the hem even in still poses. |
| **Fake Wave Speed / Power** | `0..30` / `0..0.5` | `10.0` / `0.02` | Yes (group) | Wave frequency and amplitude. `Power 0.01–0.03` gives a gentle breeze look. |

---

## 5. `Colliders` Window (Per-Group Part Mask + Character Global Shapes)

![Colliders Window](images/ui_colliders.png)

### Group Colliders (Selected Group, with T-Pose Color Wireframe Preview on the Right)

| Parameter | Range / Options | Default | Immediate | Description & Expected Behavior |
|---|---|---|---|---|
| **Collider Parts (this group)** | 23-part 3-column toggle buttons | `LowerBodyPreset` | Yes | Chooses which shared body collider parts affect this group (`Head`, `Neck`, `Chest`, `BustL/R`, `ShoulderL/R`, `UpperArmL/R`, `ForearmL/R`, `HandL/R`, `UpperWaist`, `Waist`, `Pelvis`, `ButtL/R`, `ThighL/R`, `CalfL/R`, `Floor`). Master-muted parts show `(M)` in red. |
| **Lower Body / Upper Head / Arms + Hands / Full Body / Clear** | Buttons | — | Yes | Quick mask presets. `Lower Body` omits `UpperWaist` (to avoid interference while bending forward) and includes `Floor`. |
| **Hand / Forearm Outer Push (L2)** | Toggle Button | `ON` | Yes | When ON and `Surface Deform (L2)` is active, `ForearmL/R` and `HandL/R` are disabled in Layer 1 and routed exclusively to Layer 2 one-sided indentation (`UpperArm` is excluded). If the group has no operational Layer 2 mesh, they return to Layer 1 automatically (see [How It Works §5.2](HOW_IT_WORKS.md#52-mixed-operational-and-skipped-layer-2-meshes-within-one-group-known-limit-002)). |

### Colliders [Character Global] (`Global` + 14-Part Accordions)

| Parameter | Range / Options | Default | Immediate | Description & Expected Behavior |
|---|---|---|---|---|
| **Refit Colliders** (top toolbar) | Button | — | Yes | Re-measures and refits `BodyMesh` colliders from the current body and head meshes after body edits (keeps fixed proxy indices). |
| **Global: Radius Scale / Offset / Length Scale / Friction** | `0.5..2.0` / `-0.05..0.05` / `0.2..1.8` / `0..1` | `1.00` / `0.000` / `1.00` / `0.12` | Yes | Base scale, additive offset, axis-length scale, and surface friction for all non-floor colliders. Lower Offset to `-0.005` to `-0.015` if the skirt floats above the legs. |
| **Floor Collider (`Mute`)** | Toggle Button (inside `Global`) | `OFF` | Yes | Character-wide master mute for the floor collider (100 m radius sphere). |
| **14-Part Accordions** (`Head`, `Neck`, `Chest`, `Bust`, `Shoulder`, `UpperArm`, `Forearm`, `Hand`, `UpperWaist`, `Waist`, `Pelvis`, `Butt`, `Thigh`, `Calf`) | `Radius Scale` (`0.4..2.0`, `Butt`: `0.5..3.0`) / `Length Scale` (`0..1.8`, except `Bust` & `Butt`) / `Radius Offset` (`-0.05..0.05`) / `Offset X,Y,Z` (`-0.15..0.15`) + per-part `[C][P][R]` | `1.0` / `1.0` / `0.0` / `0,0,0` | Yes | Fine-tunes collider size and local offset per body part (left side automatically mirrors X offset on paired parts). |
| **Per-Part Master Mute** (`Mute` / `Mute L` & `Mute R`) | Red toggle buttons on accordion headers | All `OFF` | Yes | Completely disables the part across all groups on the character (8 paired parts can be muted independently left/right). Overrides group `Collider Parts` and hides the part from `Debug Lines`. |
| **Surface Force** | `Off` / `Push` / `Pull` | `Off` | Yes | Directional push/pull bias during `Surface Collision`. Normally `Off`. |

---

## 6. `Grab` Window (Skirt Grab)

![Skirt Grab Window](images/ui_grab.png)

Provides **4 accordion slots (`Slot 0`–`3`)** (default: `Slot 0` = Self Left Hand, `Slot 1` = Self Right Hand, `Slot 2/3` = `None`). In Studio, all slots support Self hands, Other Chara hands, and Studio Items / Folders / FK bones; in Maker, only Self hands are selectable (external types display as muted).

| Parameter | Range | Default | Timeline `[O]` | Description & Expected Behavior |
|---|---|---|---|---|
| **Pick** (slot header right) | Button | — | — | Finds the skirt point nearest to the current target position (including `Local Offset`) and saves `Target Group`, `Chain Index`, `Depth Ratio`, and `Anchors`. Also clears outfit-change re-arm guards. |
| **Target Group** | Dropdown (`Auto` / `AllowGrab` groups) | `Auto` | — | `Auto` locks onto the single nearest `AllowGrab` group at grab start and keeps it in runtime memory without writing back to XML. Pick a specific group to fix the target group. |
| **Bound instances** | Read-only | — | — | Number of active instances currently bound to this slot. All instances in an `AllowGrab` group are grabbed together. |
| **Enabled** | Toggle | `OFF` | Yes | Turns the grab slot ON/OFF (enables Layer 1 Pin and Layer 2 vertex pinch). |
| **Target Type** | Dropdown (`None` / `Self Left` / `Self Right` / `Other Chara Left` / `Other Chara Right` / `Studio Item`) | Slot 0: Self L, Slot 1: Self R, others: `None` | — | Selects what grabs the skirt. Switching between `Other Chara Left` and `Other Chara Right` keeps the selected partner; other type switches reset external Key/SubPath and release locks. |
| **Partner / Object** | Dropdown + Buttons (`[Pick Object]` `[×]`) | — | — | For `Other Chara*`, lists other characters (`#dicKey: Name (F/M)`) in an inline dropdown alongside `[Pick Object]` and `[×]`. For `Studio Item`, displays `#id: Name` / `<Unassigned>` / `<Missing #id>` with `[Pick Object]` and `[×]` to clear. |
| **Pick Object Mode** | Button / `Esc` to cancel | — | — | While active, displays a status banner with `[Picking... Esc]` / `[Cancel Pick]`. Click another character, item, folder, or FK bone in the 3D viewport or Workspace to capture it (ignores self; auto-extracts FK relative path; auto-switches target type if a different kind is clicked). |
| **FK SubPath / `[Root]`** | Relative path + Button | — | — | Displays the relative path from the item root when an FK bone is selected; click `[Root]` to return to the item root transform. Shows `<Missing bone: ...>` if unresolved. |
| **Weight** | `0.0 .. 1.0` | `1.00` | Yes | Grab pull strength. `0` releases completely (falls naturally under gravity); ramping `0.2 → 0.5 → 1.0` smoothly pulls the hem to the target. |
| **Chain Index** | `-1 .. 63` | `-1` | Yes | Radial chain index to grab. `-1` auto-locks onto the nearest bone when `Weight > 0` starts. Using an explicit index (`0..63`, set via `Pick`) ensures reproducible grabs when scrubbing Timeline or recording with `VideoExport`. Differing chain counts within the same group are mapped automatically by angle. |
| **Depth Ratio** | `0.00 .. 1.00` | `0.85` | Yes | Vertical grab position along the chain (`0.00` = movable root, `1.00` = hem tip). |
| **Pinch Sharpness** | `0.0 .. 1.0` | `0.70` | — | Strength of the Layer 2 fingertip peak when `Surface Deform` is active. Higher forms a sharper pinched point; lower falls back to the rounder Layer 1 bone lift. |
| **Offset X / Y / Z** | `-0.30 .. 0.30` | `0, 0, 0` | Yes (`Grab 1..4 Offset` Vector3) | Rotation-aligned target position offset (m) for fine alignment between fingers/items and cloth. |
| **Grab Max Reach Scale** | `1.00 .. 1.30` | `1.05` | — | Upper limit of how far a grab may stretch the chain, as a multiple of its rest length from the fixed root. Targets beyond this are pulled back to a reachable position. |
| **Grab Spread Hops** | `0 .. 3` | `2` | — | How many neighboring chains on each side follow the grabbed one. `0` lifts only the grabbed chain; higher lifts a wider area. |
| **Grab Release Hardness Scale** | `0.01 .. 1.00` | `0.15` | — | Multiplier applied to `Hardness` on grabbed chains while grabbing. Lower lets stiff skirts lift higher. |
| **Grab Exclude Push Radius** | `0.00 .. 0.30` | `0.06` | — | Radius (m) around the grab point where Layer 2 Pass 1 hand push-in is excluded, preventing finger-cloth fighting/flicker. |
| **Grab Max Vertex Offset** | `0.005 .. 0.200` | `0.06` | — | Maximum Layer 2 vertex displacement (m) for grab anchors (can exceed `Surface Deform Max Offset` to track fingertips cleanly). |

---

## 7. `Settings` Tab (Interface, Presets, Physics Groups & Character Global Settings)

![Settings Tab - Presets, Physics Groups & Surface Deform](images/ui_main_settings_groups.png)

### Interface

| Control | Type / Options | Default | Description & Expected Behavior |
|---|---|---|---|
| **Language** | Dropdown (`Auto` / `English (en)` / `日本語 (ja)` / custom JSON codes) | `Auto` | Switches the UI display language immediately across all 4 windows, dropdowns, and Timeline `[O]` track names (`Auto` follows the OS language via `Application.systemLanguage`). Also configurable in the BepInEx F1 menu (`[UI] Language`; F1 menu labels update on next restart). |
| **Reload Lang** | Button | — | Reloads external custom language JSON files from `BepInEx\config\SPCRSkirt\lang\` (or `lang\` next to the DLL) immediately without restarting. |
| **Block AutoTranslator** | Toggle | `ON` | Suppresses `XUnity.AutoTranslator` inside SPCR Skirt's IMGUI windows to prevent unwanted machine translations, layout breaks, and burst errors. Also configurable in the BepInEx F1 menu (`[UI] Block AutoTranslator`). |

### Create Preset

| Control | Type | Description & Expected Behavior |
|---|---|---|
| **Preset Name + Save Preset** | TextField + Button | Saves the currently selected group's active physics settings as a new XML preset. Only the `Basic` / `Advanced` physics values are stored; character-wide settings (`Grab`, `Surface Deform`, detection, and colliders) are written as defaults and are never applied by `Load`. Saving over an unreadable file (such as a v13 preset with the same name) is refused, so use a different name. |
| **Delete Preset (Dropdown + `Delete` → `YES`/`NO`)** | Dropdown + Button | Deletes a custom preset with inline confirmation. The 4 built-in presets (`MMDD_PleatedSkirt`, `MMDD_FlareSkirt`, `TightSkirt`, `SoftCloth`) are protected. |
| **Restore Built-in** | Button | Creates missing built-in preset files and resets existing v14 ones to their defaults. Built-in files still in v13 format are **skipped** and listed in the status bar; see [Updating presets from v0.1.x](#updating-presets-from-v01x). |

### Physics Groups

| Parameter | Range / Options | Default | Rebuild | Description & Expected Behavior |
|---|---|---|---|---|
| **Group List / Display Name** | Text | — | — | Editable display label. `GroupId` is shown in `[...]` (ASCII letters, digits, and `_` only). |
| **Preset** | Read-only | `(Default)` | — | Shows the preset applied to this group (`(Modified)` / `Custom` if edited). Load presets from the left pane's `Edit` tab. |
| **Allow Grab** | Toggle | `OFF` | Yes | Allows Skirt Grab slots to grab instances in this group. Groups with `Allow Grab` OFF cannot be grabbed. |
| **Surface Deform (L2)** | Toggle | `OFF` | Yes | Enables Layer 2 vertex deformation for this group (combined via **AND** with character-global `Enable Surface Deform (Layer 2)`). |
| **Movable Limit Radius** | `OFF` / `ON` (`0.01..0.50 m`) | `OFF` | No (immediate) | Constrains each physics point within this radius of its animated pose (zero-GameObject implementation). |
| **Weight Cleanup** | `OFF` / `ON` (`0.05..1.00`, ON default `0.85`) | `OFF` | No (0.15s debounce / on release) | Non-destructively attenuates mixed body-bone weights (e.g. `cf_s_waist02`) on movable skirt vertices via a cloned mesh (`HideFlags.DontSave`) so cloth surfaces align with SPCR bone constraints. Depth 0 root is strictly protected; Depth 1/2/3+ follow a power curve (`s^2.5 / s^1.5 / s`). Applies on mouse release or after 0.15s debounce with 0 ms ongoing frame overhead. Unreadable or corrupted meshes are skipped individually. |
| **Execution Order** | `Default` / `AfterDefault` | `Default` | Yes | Execution stage; use `AfterDefault` if another plugin interferes during the default pass. |
| **Delete** | Button | — | Yes | Deletes the group (the default `skirt` group is protected). Assigned slots revert to OFF and matching Grab `TargetGroupId` clears to empty. |
| **Add Group** | Text + Button | — | Yes | Creates a new physics group (ID is sanitized to ASCII letters/digits/`_` with numeric suffix on collision). |

### Surface Deform (Layer 2) [Character Global]

| Parameter | Range | Default | Timeline `[O]` | Description & Expected Behavior |
|---|---|---|---|---|
| **Enable Surface Deform (Layer 2)** | Toggle | `OFF` | Yes | Character-global gate for Layer 2 vertex deformation (evaluated with each group's `Surface Deform (L2)` via AND). |
| **Surface Deform Margin** | `0.000 .. 0.015` | `0.003` | Yes | Push-out clearance (m) from body collider surfaces. Higher leaves slight air gap; lower hugs the skin tightly. |
| **Surface Deform Max Offset** | `0.005 .. 0.080` | `0.035` | Yes | Maximum displacement (m) per vertex. Higher handles deeper clipping or deeper hand dents, though too high can stretch triangles. |
| **Surface Deform Smooth Passes** | `1 .. 6` | `3` | — | Number of cotangent smoothing passes around contact boundaries. Higher makes dents/pushouts smoother at extra CPU cost. |
| **Surface Deform Smooth Strength** | `0.0 .. 1.0` | `0.50` | — | Smoothing blend per pass. Lower stays sharp and local; higher blends softly across a wider area. |
| **Surface Deform Return Speed** | `2.0 .. 30.0` | `12.0` | — | Exponential decay rate (1/s) when returning to the undeformed mesh after contact ends. Lower gives slower cloth recovery. |
| **Surface Deform Update Tangents** | Toggle | `OFF` | — | Re-orthogonalizes mesh tangents via Gram-Schmidt after normal rotation. Turn ON if normal-mapped shaders (e.g., `KKShadersPlus`) show shading shifts. |

### Detection & Tracking / Capture

![Settings Tab - Detection & Tracking / Capture](images/ui_main_settings_detection.png)

| Parameter | Range / Options | Default | Rebuild | Description & Expected Behavior |
|---|---|---|---|---|
| **Include Top / Bot / Accessory** | Toggle | All `ON` | Yes | Includes each outfit slot category in skirt detection. |
| **Enable MOD Skirt Heuristic** | Toggle | `ON` | Yes | Automatically detects non-vanilla MOD skirts via structural/geometric heuristics. |
| **Auto Trim Unweighted Tail Bones** | Toggle | `ON` | Yes | Automatically trims unweighted tip bones beyond the mesh's deepest weighted bone (prevents mini-skirts from colliding with the floor via invisible tail bones). |
| **Auto Track Parent Bone Edits** | Toggle | `ON` | — | Automatically detects parent/body bone scale and position edits (ABMX / BoneSlider / Timeline) and updates rest lengths and shared colliders (`RefitInPlace`). |
| **MOD Min Radial Chains** | `2 .. 16` | `4` | Yes | Minimum radial chains required for automatic MOD skirt opt-in; fewer chains default to OFF in the `Assign` tab. |
| **Excluded Bone Keywords** | CSV + `Apply` | **Empty** | Yes | Optional manual keyword exclusion list. Defaults to empty since false positives are handled by structural heuristics. |
| **Exact Capture Step (VideoExport)** | Toggle | `ON` | — | Runs fixed-step deterministic simulation while `VideoExport` is recording (`Time.captureFramerate > 0`). |

---

## 8. Main Bottom Debug Bar & `Debug & Info` Window

![Debug & Info Window](images/ui_debug.png)

| Item | Description & Purpose |
|---|---|
| **Debug Lines / Selected Only** (Main bottom bar) | Draws cloth constraints and collider wireframes for the selected character (muted parts are hidden automatically).<br>**White**: Head / **Pink**: Neck / **Purple**: Chest / **Deep Pink**: Bust / **Light Green**: Shoulder / **Green**: UpperArm / **Teal**: Forearm / **Aqua**: Hand / **Cyan**: Waist & Pelvis / **Orange**: Butt / **Yellow**: Thigh / **Magenta**: Inverse collider / **Gray**: Calf & Other.<br>Enabling `Selected Only` filters the wireframe to the currently selected physics group. |
| **Performance (All Active SPCR)** (`Debug & Info` window) | Displays total SPCR solver time (`Last / Avg ms`), tick counts, active bone/collider totals, and `captureFramerate`. |
| **Force Main-Thread (No JobSystem)** | Debug toggle that runs `JobExecuteSimulation` on the main thread (normally leave `OFF`). |
| **Skip Initial Broadphase (P-2a)** / **Compact Active Colliders (P-2b)** | Layer 1 optimizations, both default `ON`. Turn OFF only to compare performance or isolate a problem. |
| **Surface Deform (Layer 2)** | Shows Layer 2 timing (`Last / Avg ms`), active vertex count, registered deformers, and `Rest / Active / Settled / Suspended` breakdown. |
| **Skip Unused Surface Build (P-3a)** / **Share Surface Collider Cache (P-3b)** | Layer 2 optimizations, both default `ON`. Turn OFF only to compare performance or isolate a problem. |
| **Dump Skirt & Collider Info to Log** | Writes full diagnostics (detected groups, radial sort results, telemetry, 23-part collider pool, Weight Cleanup stats, Layer 2 `maxOffset`, Grab slot state, pipeline state) to `BepInEx\config\SPCRSkirt\diagnostics.txt` and the BepInEx log. |
| **Active Groups on Target** | Cards showing per-instance point count, trimmed bones, constraint count, collider count, effective depth, and job telemetry. |

The following settings are also in the `Debug` category of the BepInEx F1 menu (ConfigurationManager):

| Setting | Default | Description |
|---|---|---|
| **Record L1 Diagnostics** | `OFF` | Records Layer 1 **and** Layer 2 timings and counters for the dump. This toggle is in the F1 menu only, not in the `Debug & Info` window. |
| **P-2a / P-2b / P-3a / P-3b** | `ON` | The same four optimization toggles as in the `Debug & Info` window. |

See [How It Works §2.5](HOW_IT_WORKS.md#25-performance-optimizations--diagnostics) for what each optimization does and how to read the dump.

---

## 9. Built-in Preset Comparison

The values were retuned for the XPBD solver in v0.2.0.

| Preset | `Hardness (R→T)` | `Resistance (R→T)` | `Horizontal Tension` | `Horizontal Compression` | `Shear Stiffness` | `Bending V / H` | `Horizontal Slack (R→T)` | `Ring Anti-Twist` | `Limit Angle` |
|---|---|---|---|---|---|---|---|---|---|
| **`MMDD_PleatedSkirt`** | `3.00 → 0.15` | `1.50 → 4.50` | `0.65` | `0.45` | `0.30` | `0.40 / 0.35` | `0 → 0.015` | `0.35` | `115°` |
| **`MMDD_FlareSkirt`** | `2.00 → 0.10` | `0.80 → 2.50` | `0.55` | `0.35` | `0.25` | `0.25 / 0.25` | `0 → 0.030` | `0.35` | `120°` |
| **`TightSkirt`** | `5.00 → 0.30` | `3.00 → 6.00` | `0.85` | `0.60` | `0.50` | `0.50 / 0.55` | `0 → 0.005` | `0.45` | `95°` |
| **`SoftCloth`** | `1.50 → 0.10` | `1.00 → 3.00` | `0.45` | `0.20` | `0.15` | `0.15 / 0.15` | `0 → 0.035` | `0.35` | `115°` |

All four use `SubSteps` `2`, `Vertical Stiffness` `1.00`, and `Compute Shear` ON. `Relaxation` is `3`, except `SoftCloth` (`2`).

- **`MMDD_PleatedSkirt`**: Balanced all-rounder that keeps the pleat silhouette in both dances and sitting poses.
- **`MMDD_FlareSkirt`**: Light and airy; flares widely on turns and in wind. For flared or long skirts.
- **`TightSkirt`**: Firm and restrained. For tight skirts or controlled uniform sway.
- **`SoftCloth`**: Soft, silky drape. For nightdresses and thin one-pieces.

### Updating Presets from v0.1.x

v0.2.0 reads only `SchemaVersion = 14` presets. v13 values are not converted because the solver parameters changed.

- **Built-in presets, unmodified**: Files identical to the v0.1.7 defaults are updated to v14 automatically at startup.
- **Built-in presets, any other v13 content**: Kept as they are and shown with `[v13]`. `Restore Built-in` skips them. To update, move the v13 XML out of `BepInEx\config\SPCRSkirt\Presets\` and then restart the game or click `Restore Built-in`.
- **Custom presets**: Kept as they are and shown with `[v13]`. Load a similar v14 built-in preset, adjust it, and save it under a new name.
- **Groups that reference a v13 preset**: Use the character's base physics until you load a v14 preset.

---

## 10. Quick Tuning Recipes by Goal

- **Make the skirt softer, fuller, and more responsive to wind**
  1. In **`Basic`**, lower `Horizontal Tension` to **`0.45–0.55`** (or load `MMDD_FlareSkirt` / `SoftCloth` as a starting point).
  2. Lower `Hardness Tip` to **`0.05–0.15`** and `Resistance Tip` to `2.0–3.5`.
  3. For a wider hem, raise the Tip of `Horizontal Slack` in **`Advanced`** to `0.030–0.035`.
- **Reduce floating over the thighs when sitting**
  1. In the **`Colliders`** window → `Global`, lower `Radius Offset` to **`-0.005` to `-0.015`**.
  2. In **`Basic`**, lower `Point Radius` to **`0.004–0.006`**, set `Global` → `Friction` to `0.02–0.08`, and click **`Settle`**.
- **Eliminate minor thigh/butt clipping or add hand indentation**
  1. In **`Settings`**, turn ON **`Enable Surface Deform (Layer 2)`** and the target group's **`Surface Deform (L2)`** (for hand/forearm dents, also ensure **`Hand / Forearm Outer Push (L2)`** is ON in the **`Colliders`** window).
  2. If slight clipping persists, raise `Surface Deform Margin` (`0.004–0.006`) or `Max Offset` (`0.045–0.060`).
- **Debug lines avoid the knees/thighs, but the cloth surface sinks inward and clips (MOD bone-weight leakage)**
  1. In **`Settings`** → `Physics Groups`, turn ON **`Weight Cleanup`** for the target group (defaults to `0.85`).
  2. Raise **`Cleanup Strength`** toward **`0.90–1.00`** if thigh clipping remains while verifying the waist seam stays smooth in a standing pose.
- **Stop waist-axis twisting (hula-hoop spinning)**
  1. In **`Advanced`**, raise `Ring Anti-Twist` to **`0.40–0.60`** (keep `Compute Shear` at its default, **ON**).
- **Grab and lift a skirt cleanly (for videos / Timeline)**
  1. In **`Settings`** → `Physics Groups`, turn ON **`Allow Grab`** for the target group.
  2. Move the character's hand (or selected partner hand / Studio item) close to the hem, open the **`Grab`** window, and click **`Pick`** on `Slot 0`.
  3. Confirm tracking with `Enabled` ON and `Weight = 1.0`, then click **`[O]`** on **`Weight`** to keyframe `0.0 → 1.0 → 0.0` in Timeline.
  4. For a crisp fingertip pinch, enable `Enable Surface Deform (Layer 2)` + the group's `Surface Deform (L2)` and set `Pinch Sharpness` to `0.6–0.8`.
