# How It Works

**Language:** English | [日本語](HOW_IT_WORKS.ja.md)

This document explains how `KK_SPCRSkirt` / `KKS_SPCRSkirt` (plugin GUID `spcr.skirt`) detects clothing and accessory bones, manages physics groups, runs the two-layer physics pipeline (Layer 1 SPCR bone physics + Layer 2 Surface Deform), handles full-body colliders, executes Skirt Grab, integrates with Timeline and VNGE Clip, and persists settings.

---

## 1. Outfit & Bone Detection

When the main toggle in the top-left of the window is turned ON (or when an outfit changes / `Rebuild` is triggered), `SkirtDetector` runs the following detection pipeline.

### 1.1 Scan Scope & Hair Exclusion
1. **Tops & Bottoms**: Collects `DynamicBone` components under `ChaControl.objClothes[0]` (when `Include Top Clothes` is ON) and `objClothes[1]` (when `Include Bot Clothes` is ON).
2. **Accessories & Extended Outfits**: When `Include Accessory Skirts` is ON, scans the entire `ChaControl` hierarchy, including `MoreAccessories` and `ClothesToAccessories`. `ChaControl.objAccessory` is scanned by `.Length` rather than assuming a fixed 20 slots (with up to 2 seconds of readiness retries for `MoreAccessories` asynchronous slot loading).
3. **Automatic Hair Exclusion**: Any `DynamicBone` under the head/hair root hierarchy is automatically excluded.
4. **Inactive Object Exclusion**: `DynamicBone` components with `!gameObject.activeInHierarchy` (hidden slots or disabled subtrees) are completely excluded.

### 1.2 Two-Tier Slot Model (System A / System B)
Detected slots are classified into two systems based on bone ownership:

| System | Kind | Detection | Bone Cloning |
|---|---|---|---|
| **System A** | `SharedBodySkirt` | References shared body skirt bones `cf_j_sk_*` / `cm_j_sk_*` (including vanilla skirts moved to accessories via `ClothesToAccessories`) | **Not needed** when all System A slots belong to the same group with none unassigned (OFF)—drives body `sk_*` directly as one shared instance. When split across groups or any slot is OFF, each group is clone-separated via `DetachedSlotHandle.CreateCombined` |
| **System B** | `IndependentCloth` / `IndependentAccessory` | Independent bone hierarchy owned by a clothing or accessory slot | **Not needed** (drives each slot's own bones directly) |

- System A is resolved first; attachment-region and waist-proximity heuristics apply only to System B.
- Clone-separation decisions (`SkirtGroupLogic.ResolveSharedBodyPlan`) inspect **System A only**, so unassigned accessories never force vanilla skirts into bone cloning.
- When driving body `sk_*` directly, all `DynamicBone` components targeting those body skirt bones are collected into `SourceDynamicBones` and disabled to prevent double simulation (including male `cm_j_sk_*` and multiple `ClothesToAccessories` items).

### 1.3 Standard Vanilla Skirts (`cf_j_sk_*` / `cm_j_sk_*`)
- Any `DynamicBone` whose `m_Root` (or immediate child) contains `cf_d_sk_`, `cf_j_sk_`, `cm_d_sk_`, or `cm_j_sk_` is classified as a **standard skirt** (supporting both female `cf_` and male `cm_` rigs).
- `SkirtSlotScanner` inspects each slot's `SkinnedMeshRenderer` and only registers slots that have **actual skin weights on skirt bones at depth >= 1**, automatically skipping underwear or parts that carry skirt `DynamicBone` components without weighted skirt vertices.
- Multiple clothing pieces sharing body `cf_j_sk_*` bones (e.g., top + bottom) are merged or clone-separated per physics group according to their group assignments.

### 1.4 System B (MOD Skirts & Independent Accessories): Structural Heuristics & Default Assignment
`SkirtDetector.BuildCatalog` scans all candidates in a single pass into `SkirtSlotCatalog` (keeping System A and System B in separate collections). False-positive rejection relies purely on **structural and geometric checks** rather than bone-name blacklists (`Excluded Bone Keywords` defaults to empty for manual user overrides).

1. **Attachment Region Classification (`RefObjKey` Transform Set)**: Uses actual body `Transform` references from `ChaControl.GetReferenceInfo` and `ChaAccessoryDefine.CheckPartsOfHead` instead of string prefixes to classify `Head` / `UpperBody` / `WaistLowerBody` (resilient to `ClothesToAccessories` `CTA_` renaming).
2. **Scale-Normalized 3D Waist Proximity**: Avoids `InverseTransformPoint` distortion under ABMX `lossyScale` by evaluating in world space normalized by trunk length $L = \|\mathbf{p}_{\text{head}} - \mathbf{p}_{\text{waist01}}\|$. Works reliably under bending poses, inverted poses, ABMX scaling, and character-wide scaling. Uses an asymmetric waist window (`-0.90L` downward to `+0.60L` upward, horizontal radius `0.70L`, 3D distance `0.95L`); candidates closer to the head default to OFF.
3. **Topology Classification & Auto-Loop**: Pure-2D `SkirtChainSorter` computes the flatness ratio from the 2×2 covariance eigenvalues to distinguish `OpenSheet` (flat/open panels) from `Ring` (cylindrical skirts). Even for `Ring`, the loop is left open if the largest angular gap exceeds `1.6 × 360° / chainCount` (e.g., 260° arcs or 60° slits). `RingAntiTwist` is automatically suppressed on open topologies.
4. **Respecting `m_Exclusions` and `m_notRolls`**: Applies each `DynamicBone`'s `m_Exclusions` before counting chains, spread, and topology. `m_notRolls` follows vanilla-compatible reparenting (skipping unweighted intermediate bones while reparenting descendants to the nearest parent point, without cutting off weighted bones, consecutive tail `m_notRolls`, or explicit `Max Depth` ranges).
5. **Single-Chain Accessories**: Single-chain independent accessories (`ChainCount == 1`) are registered in the catalog as OFF by default (`DiagnosticReason = "SingleChain"`). When explicitly assigned to a group from the **`Assign`** tab's `Single-Chain Accessories` section, horizontal constraints, `RingAntiTwist`, surface collision faces, and loop closure are automatically disabled.
6. **Unique `SlotKey`**: `Mod:Cloth:<slotIndex>:<relativePath>` or `Mod:Acc:<slotIndex>:<relativePath>`, displayed with the leaf bone name, chain count (e.g., `Top / dress (12ch)`), and the actual clothing/accessory item name below it.

**Default Assignment (`DefaultGroupId`) Table** — Explicit user entries in `SlotAssignments` always take priority.

| # | Condition | Default Assignment | `DiagnosticReason` |
|---|---|---|---|
| 1 | Single chain (`ChainCount == 1`) | **OFF (Unassigned)** | `SingleChain` |
| 2 | `Enable MOD Skirt Heuristic` is OFF | **OFF (Unassigned)** | `ModHeuristicDisabled` |
| 3 | Originally `db.enabled == false` (excluding SPCR-managed pause) | **OFF (Unassigned)** | `DisabledDB(noShake/DBDE)` |
| 4 | `AttachRegion` is `Head` or `UpperBody` | **OFF (Unassigned)** | `Attach(Head)` / `Attach(UpperBody)` |
| 5 | Chain count `< MOD Min Radial Chains` | **OFF (Unassigned)** | `BelowMinChains(n<min)` |
| 6 | System B-1 (clothing) with radial spread | **Default group (`skirt`)** | `ClothModDefault` |
| 7 | System B-2 (accessory) fails 3D waist-proximity check | **OFF (Unassigned)** | `FarFromWaist(...)` |
| 8 | No radial spread (`!HasSpread`) | **OFF (Unassigned)** | `NoRadialSpread` |
| 9 | System B-2 near waist with radial spread | **Default group (`skirt`)** | `WaistAccessorySkirt` |

### 1.5 Axis-Independent Circumferential Sorting & Auto-Loop
- Derives the projection plane automatically from the mean root-to-child chain axis, so modded outfits whose parent bone is not Y-up (e.g., Z-up or tilted `dress` roots) are still sorted accurately around `0°..360°`.
- Automatically closes the circumferential loop (`AutoIsLoop = true`) only when chain count `>= 4`, flatness ratio `>= 0.25`, and maximum angular gap `< 1.6 × 360° / count` and `< 110°` (overridable via `Loop Mode`: `Loop` / `Open`).

### 1.6 Initial Pose Restoration & Unweighted Tail Trimming
- **Initial Pose Restoration**: Immediately after disabling vanilla `DynamicBone`, `DynamicBone.InitTransforms()` restores the clean bind/equipped local pose before measuring rest lengths—preventing distorted rest lengths when rebuilding mid-motion (unmanaged `m_notRolls` bones are also protected via a per-character initial pose cache and restored on `Teardown()`; `sharedMesh.bindposes` is used only as a guarded fallback when no DB has `m_Particles`).
- **Auto Trim Unweighted Tail Bones**: Inspects readable skin weights (threshold `>= 0.05`) to find the deepest weighted bone depth and trims excess unweighted tip bones beyond the `+1` rotation end-point (such as invisible lower bones on mini-skirts). For `SharedBodySkirt` and full `Ring` loops, all chains align to the group's deepest weighted depth to avoid uneven horizontal constraints or surface faces.

### 1.7 Physics Group Management (Schema v13)

All slots are managed through **user-defined physics groups**. The left pane has two tabs—**`Edit`** and **`Assign (N)`**—with search filtering, item name display, and a 3D XYZ gizmo on the selected slot.

| State | Behavior |
|---|---|
| **Assigned to a Group (`Edit` tab)** | All slots in the same group share one physics, Grab, and collider configuration. Multi-layered skirts placed in the same group move with unified settings and can be grabbed together. |
| **Unassigned / OFF (`Assign` tab)** | Slots with an empty group ID are excluded from SPCR and keep their vanilla `DynamicBone`. Stored in two collapsible sections (`Other Accessory / Cloth Groups` and `Single-Chain Accessories`) whose rows are skipped while collapsed to stay fast even with 80+ accessories. |

- **Default group `skirt`**: Always exists and cannot be deleted. System A slots and waist-level MOD skirts are assigned here by default.
- **Per-group settings**:
  - `Settings` tab (`Physics Groups`): Display Name, `Allow Grab`, `Surface Deform (L2)`, `Movable Limit Radius`, `Weight Cleanup`, `Execution Order`
  - `Edit` tab (`Preset` bar) & `Basic` / `Advanced` tabs: Preset name and physics parameters
  - `Colliders` window (`Group Colliders`): **23-part collider mask** and **`Hand / Forearm Outer Push (L2)`**
- **Automatic Clone Separation**: System A drives body `sk_*` directly only when all System A slots share one group and none are OFF; otherwise each active group is automatically clone-separated (`DetachedSlotHandle.CreateCombined`) so unassigned slots remain untouched.
- **Lazy `CustomPhysics` Creation**: Assigning a preset to a group keeps `CustomPhysics = null` until a slider or toggle is actually edited, keeping saved XML compact.

---

## 2. Two-Layer Hybrid Physics Pipeline & Execution Order

Every frame runs in a fixed deterministic order with **zero-frame lag** and **zero steady-state GC allocation**:

```text
[Timeline InterpolateBefore]      ... Applies keyframed values directly with zero GC
[VNGE GCT SetValue]               ... Applies Clip2 values through exposed properties
[Order -100]  SpcrSkirtEarlyRunner.Update()            ... Resets initial bone poses
[Order 20000] SpcrSkirtPipelineRunner.LateUpdate()       ... Single orchestrator (serial)
                ├─ 1. SpcrSkirtCharaController           ... Parent-bone tracking, collider sync, Grab target resolution
                ├─ 2. SPCRJointDynamicsJobManager        ... [Layer 1] SPCR bone physics & Transform write-back
                └─ 3. SkirtSurfaceDeformManager          ... [Layer 2] Vertex correction & inverse skinning
[Order 21000] StudioSoftBody.SBPlugin.LateUpdate()       ... External plugin (monitored for mesh conflicts)
```

> Groups with `Execution Order` set to `AfterDefault` run after the default pipeline pass above.

### 2.1 Layer 1: SPCR Bone Physics (`SPCR/*`)
- **Role**: Handles primary cloth motion, gravity, wind, circumferential ring tension, coarse body/leg/floor collisions, flip-prevention angle limits, and `Auto Settle` on sudden pose jumps.
- **Constraint Network**: Combines vertical structural (prevents stretching), horizontal structural (hem width), bending, `Ring Anti-Twist` (prevents hula-hoop spinning while `Shear` is OFF), and `Surface Collision` (polygon faces between adjacent chains to push legs out).
- **`Movable Limit Radius`**: When set per group (`0.01–0.50 m`), constrains each physics point within that radius of its animated pose (`PointRW.Position_CurrentTransform`). Disabled (`OFF`) by default; uses a zero-GameObject implementation with no dummy targets.
- **Multithreading & Safety**: On KKS, `JobExecuteSimulation` runs in parallel via Unity's JobSystem worker threads; on KK, it executes safely via the non-Job compatible array path. All 4 bone `Transform` read/write passes run on the main thread in strict parent-to-child array order on both games to prevent bone explosion across multi-group setups.

### 2.2 Shared Full-Body Collider Pool (`ColliderBridge` / `CharacterColliderPool`)
- **23-Part Shared Pool**: Generates up to **23 collider proxies** per character in fixed index order (`Head`, `Neck`, `Chest`, `BustL/R`, `ShoulderL/R`, `UpperArmL/R`, `ForearmL/R`, `HandL/R`, `UpperWaist`, `Waist`, `Pelvis`, `ButtL/R`, `ThighL/R`, `CalfL/R`, `Floor`).
  - Shapes are auto-fitted directly to the character's actual body mesh (`o_body_a` / `o_body_cf`, etc.) and head landmarks, adapting reliably to body edits (ABMX) regardless of whether `KK_Colliders` / `KKS_Colliders` is installed.
  - Use **`Refit Colliders`** in the `Colliders` window to refit manually (`Auto Track Parent Bone Edits` also refits automatically on body/scale edits).
- **Per-Group Masks & Character Master Mute**:
  - Active parts are evaluated per group as `ColliderMask & ~colliders.DisabledParts` and distributed to the job's `_ColliderGroupEnabled` channel without mutating shared proxy `.enabled` flags.
  - The `Colliders` window provides 23-part 3-column toggles (with 5 part presets and a T-Pose wireframe preview), **14-part individual tuning** (`Radius Scale`, `Length Scale`, `Radius Offset`, `Offset X/Y/Z` with automatic left-side X mirroring), and character-global Master Mute buttons (`Mute` / `Mute L` & `Mute R`).
- **`OuterPusher` (Hand & Forearm One-Sided Push-In)**: Applies only to **`ForearmL` / `ForearmR` / `HandL` / `HandR`** (`UpperArm` is excluded).
  - When **`Hand / Forearm Outer Push (L2)`** is ON and Layer 2 `Surface Deform` is active for the group, hand and forearm colliders are disabled in Layer 1 SPCR and routed exclusively to Layer 2 one-sided indentation—preventing arms from inflating the entire skirt dome.
  - When Layer 2 is disabled, they behave as normal Layer 1 SPCR colliders.
- **Floor Collider**: Maintained as a single 100 m radius sphere (`Floor` part; excluded from Layer 2).
- **External `DynamicBoneCollider` Interaction**: Layer 1 SPCR uses the unified `BodyMesh` shared pool exclusively. Other characters' limbs and Studio items' `DynamicBoneCollider` components are handled by Layer 2 `Surface Deform` (vanilla `DynamicBoneCollider` components are never destroyed, preserving compatibility with other plugins).

### 2.3 Layer 2: Surface Deform (`Deform/*`)
Active when both **`Enable Surface Deform (Layer 2)`** (character global gate in `Settings`) and the target group's **`Surface Deform (L2)`** are ON. Applies vertex-level correction on top of the finalized Layer 1 bone pose:

1. **Two-Pass Exact `sdRoundCone` Projection**:
   - **Pass 1 (Hands & Forearms `IsOuterPusher`)**: Applies inward one-sided push-in ($-\mathbf{n}_{\text{out}}$) only when approaching from outside the cloth, creating localized dents without bulging from inside.
   - **Pass 2 (Torso, Legs, Other Characters, Studio Items)**: Pushes vertices whose exact tapered-capsule signed distance is below `Surface Deform Margin` outward along the cone normal, eliminating fine clipping between bone chains.
2. **Boundary Protection & Smoothing**:
   - Uses a continuous soft mask (`0.05..0.35` skirt bone weight), fixed Dirichlet-0 boundary neighbors, and cotangent-weighted smoothing for seamless waist transitions.
3. **Inverse Skinning & Normal Preservation**:
   - Transforms world-space displacements back into bind space via 4-bone LBS inverse skinning (with Tikhonov regularization fallback for ill-conditioned/non-uniform scales) and writes to a lazily cloned mesh.
   - Separates position welding (`PosWeld`) and normal welding (`NormalWeld`) so zero-thickness double-sided cloth never cancels its normals, rotating authored anime normals by face-normal deltas via Rodrigues' rotation.
4. **Lining Pairing, External Colliders & Coexistence**:
   - Automatically pairs disconnected inner lining layers (`0.1–2.5 mm` apart with opposing normals) to follow outer cloth displacements while preserving their original gap.
   - Responds to other characters' limbs and Studio items' `DynamicBoneCollider` components.
   - Monitors external mesh clones (`"[soft body"` / `"[C2 external"`) and safely suspends Layer 2 if `StudioSoftBody` claims the same mesh.
   - Uses `Settle Skip` / `Rest Mode` to skip GPU uploads at rest, and parallelizes high-poly outfits (`>= 1024` active welded groups) across persistent worker threads.

### 2.4 Weight Cleanup (`Weight Cleanup`, Optional Per-Group Opt-In)
Some modded outfits retain unintended automatic-weight leakage from body bones (e.g., `cf_s_waist02`) down into movable thigh/hem skirt vertices. Even when Layer 1 SPCR bones move cleanly outside the knees, linear blend skinning pulls the mesh surface back toward the body and causes clipping.

- **Non-Destructive GPU Skinning Cleanup**: When enabled for a group under `Settings` → `Physics Groups`, `SkirtMeshWeightCleaner` creates a runtime `Mesh` clone (`HideFlags.DontSave`) via a per-SMR `SkirtMeshCloneLease`, attenuates only mixed body-bone weights (`ChaControl.objBodyBone` descendants that are not driven by any active SPCR group), renormalizes the 4-slot `boneWeights` to `1.0`, and leaves standard GPU skinning in place (**0 ms per-frame overhead** after application).
- **Waist Seam Protection & Depth Curve**: Depth 0 fixed root bones, sibling SPCR groups' bones, and non-body bones are strictly preserved. Attenuation follows `SmoothStep(0.05, 0.35, wMov_g)` scaled by a depth-dependent power curve (`Depth 0: 0`, `Depth 1: s^2.5`, `Depth 2: s^1.5`, `Depth >= 3: s`), keeping waist proportions intact at mid-strength while unlocking full removal at `1.00`.
- **Seam Safety & Coexistence**: Vertices at identical bind positions (`1e-5 m` quantization) share the same attenuation factor while preserving each vertex's bone composition (safe for UV seams and zero-thickness linings). Meshes owned by `StudioSoftBody` or without movable skirt weights are skipped automatically, and original meshes are restored on OFF / outfit change / teardown.

---

## 3. Skirt Grab

Each character has **4 grab slots (`Slot 0`–`3`)** (default: `Slot 0` = Self Left Hand, `Slot 1` = Self Right Hand, `Slot 2/3` = `None`). In Studio, all slots can target Self Left/Right Hand, Other Chara Left/Right Hand, or Studio Items / Folders / FK bones (in Maker, only Self hands are selectable).

- **Per-Group Opt-In (`Allow Grab`)**: Only groups with `Allow Grab` enabled under `Settings` → `Physics Groups` can be grabbed (even the default `skirt` group starts with `Allow Grab` OFF).
- **`Target Group` & Multi-Layer Grab**:
  - Choose `Auto` or a specific `Allow Grab` group per slot in the `Grab` window. `Auto` (default) locks onto the single nearest `Allow Grab` group on grab start and keeps it in runtime memory so multiple groups are not grabbed simultaneously.
  - All instances in the target group are grabbed together, allowing multi-layered skirts with different bone hierarchies in the same group to lift in unison (topology angle mapping automatically aligns differing chain counts).
- **External Targets & Object Picker (Studio Only)**:
  - Choosing `Other Chara Left Hand`, `Other Chara Right Hand`, or `Studio Item` lets you pick a partner character via dropdown or click any target in the 3D viewport / Workspace using **`[Pick Object]`** (`Esc` or `Cancel Pick` cancels; self-character is rejected; clicking a different object kind auto-switches the target type).
  - Other-character hands automatically resolve female (`cf_j_*`), male (`cm_j_*`), and fallback (`a_n_*`) hand bones; hiding the partner character (`!visibleAll`) temporarily releases the grab and resumes automatically when shown again.
  - Studio items, folders, and FK bones keep tracking even when hidden (invisible handle workflow), and FK bones store their relative path (`TargetSubPath`) from the item root.
  - Studio `dicKey` references are automatically remapped on scene Load / Import / Copy and cleared immediately on object deletion. Orphan external keys in standalone card/outfit/XML imports are automatically sanitized to `-1`.
- **Hand Target Position**: Automatically computes the midpoint between the thumb tip (`cf_j_thumb03_L/R` / `cm_j_thumb03_L/R`) and index tip (`cf_j_index03_L/R` / `cm_j_index03_L/R`), falling back to the hand bone. `Local Offset` is transformed by rotation only (scale-independent).
- **Layer 1 Bone Pin Constraint**:
  - Scales down `Hardness` along the grabbed chain by `Grab Release Hardness Scale` and relaxes `Limit Angle` up to `175°` so even stiff presets can lift cleanly.
  - Mathematically normalizes `Weight` across substeps and relaxations, and clamps reach to `1.02×` total chain length from the fixed root to prevent bone dislocation.
- **Layer 2 Vertex Pinch & Push Exclusion**:
  - Deterministically locates the welded vertex group in bind space and re-pins anchor displacement after each smoothing pass to form a sharp pinched fingertip peak.
  - Automatically excludes Pass 1 hand-collider push-in within `Grab Exclude Push Radius` around the grab point so fingers do not fight the cloth they are holding.
- **Deterministic Anchors (`Pick`) & Outfit-Change Safety**:
  - Clicking **`Pick`** locks and saves `(TargetGroupId, ChainIndex, DepthRatio, Anchors)` from the current target position so Timeline scrubbing and `VideoExport` re-renders reproduce the exact same grab point.
  - Outfit or accessory changes set a runtime `RearmRequired` guard without altering saved coordinate data to prevent accidental grabs; click `Pick` (or cycle `Weight = 0` / `Enabled = OFF`) to re-arm (Studio scene-load re-application is protected by a 30-frame settle window).

---

## 4. Animation Integration (Timeline / VNGE Clip) & Persistence

### 4.1 Timeline Integration (`[O]` On-Demand Send)
1. When Timeline is installed, supported rows show an **`[O]`** button on the right.
2. Clicking **`[O]`** highlights the button and exposes only that single parameter under `SPCRSkirt` in Timeline's addable list (click again to deselect).
3. Add the track and keyframe it in Timeline. Added tracks remain independent even after selecting other `[O]` items or saving/reloading the scene.
4. Interpolation callbacks use typed (`bool` / `int` / `float` / `Vector3`) zero-GC setters directly:
   - **`phys.*` parameters are per-group**: clicking `[O]` embeds the group currently selected in the left pane's `Edit` tab, so separate groups can animate independent `Wind Force` or `BlendRatio` tracks without overwriting each other.
   - Reading values prefers live runtime values from active instances and never triggers lazy `CustomPhysics` allocation during playback.
   - `grab.*` parameters are keyed by slot index (`0–3`).

### 4.2 VNGE Clip (VNAnime2 / Clip2) Integration via GCT
Works with VNGE's built-in **Generic Component Tracker (GCT)** without modifying VNGE:

1. Select the target character in Studio, open VNGE **SSS (Scene Save State)** → Trackable → `Add selected` (if not listed) → enable **`Advanced functions`** → open **Generic Component Tracker**.
2. Enter `SpcrSkirtCharaController` in `Search:` and check **`Component` only (leave `Data name` OFF)**.
3. Expand `SpcrSkirtCharaController`, check the properties you want to track (`Grab0*`–`Grab3*` [`Enabled`, `Weight`, `Chain`, `Depth`, `Offset`], `TimelineWindForce`, `TimelineGravity`, `TimelineBlendRatio`, `TimelineSurfaceDeform*`, etc.), and click **`Update`** (`+GCT` appears in the list).
4. Add the character in **VNAnime2 (Clip2)** and keyframe `gct_data` (redundant same-value writes are skipped automatically).

### 4.3 Save Priority, XML Schema & Studio FK Integration
- **Save Priority**: **Studio scene auto-save > Character card / outfit auto-save** (scene data takes priority on load, and duplicating a character preserves its configuration).
- **XML Schema & Export/Import**: Current configuration schema is **`SchemaVersion = 13`** (legacy XML with `SchemaVersion <= 12` is not loaded). Use **`Export`** / **`Import`** in the header to save/load a character's full XML via native Windows file dialogs (remembers last folder).
- **Studio Skirt FK Integration**: Enabling Skirt FK (`BoneGroup.Skirt`) in Studio automatically pauses SPCR physics, Layer 2 deformation, and Grab locks so manual FK posing works unobstructed; turning Skirt FK OFF resumes physics automatically.
