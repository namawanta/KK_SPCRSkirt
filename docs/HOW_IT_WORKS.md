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

### 1.7 Physics Group Management (Schema v14)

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
[Timeline InterpolateBefore]      ... Records keyframed values with zero GC (applied at the start of step 1)
[VNGE GCT SetValue]               ... Applies Clip2 values through exposed properties
[Order -100]  SpcrSkirtEarlyRunner.Update()            ... Resets initial bone poses
[Order 20000] SpcrSkirtPipelineRunner.LateUpdate()       ... Single orchestrator (serial)
                ├─ 1. SpcrSkirtCharaController           ... Parent-bone tracking, collider sync, Grab target resolution
                ├─ 2. SPCRJointDynamicsJobManager        ... [Layer 1] SPCR bone physics & Transform write-back
                └─ 3. SkirtSurfaceDeformManager          ... [Layer 2] Vertex correction & inverse skinning
[Order 21000] StudioSoftBody.SBPlugin.LateUpdate()       ... External plugin (monitored for mesh conflicts)
```

> Groups with `Execution Order` set to `AfterDefault` run after the default pipeline pass above.

### 2.1 Layer 1: XPBD-Based SPCR Bone Physics (`SPCR/*`)
- **Role**: Handles primary cloth motion, gravity, wind, circumferential ring tension, coarse body/leg/floor collisions, flip-prevention angle limits, and `Auto Settle` on sudden pose jumps.
- **XPBD Constraint Network**: v0.2.0 replaces the previous solver with **XPBD (Extended Position Based Dynamics)**, which makes stiffness much less dependent on the timestep and iteration count.
  - **Independent stiffness per constraint type**: `Vertical Stiffness`, `Horizontal Tension` / `Horizontal Compression` (stretching and collapsing are tuned separately), `Shear Stiffness`, and `Bending Vertical` / `Bending Horizontal`. Constraints are stored in one contiguous block per type.
  - **Accumulated multipliers**: Each constraint accumulates its correction multiplier within a substep and applies only the difference on each iteration, so extra iterations do not keep adding stiffness.
  - **`Horizontal Slack`** (`HorizontalSlackCurve`): Lets the hem widen by a set distance before tension starts. It applies to horizontal structural constraints only, not shear or bending.
  - **Edge collisions**: Vertical, horizontal, and shear edges each have their own collision toggle, independent of that type's stiffness.
  - `Ring Anti-Twist` and `Surface Collision` work alongside these constraints.
- **Presets**: All 4 built-in presets were retuned for these parameters (see [Built-in Preset Comparison](PARAMETERS_REFERENCE.md#9-built-in-preset-comparison)).
- **Jitter Suppression**: Displacements caused by contact, angle limits, and movable limits are removed from the reconstructed velocity in three independent steps, which suppresses jitter in sitting, crouching, and handstand poses.
- **Frame Time Budget & Pose-Snap Baseline**:
  - When accumulated frame time exceeds `MaxLoopCount × SubSteps` fixed steps (e.g., 20–35 FPS multi-character scenes), the solver keeps the substep count capped instead of dropping time and widens the substep up to `min(1.5 × fixedStep, 0.025 s)`. Any leftover beyond that cap preserves the sub-step remainder and counts only whole-step overflow as `StepCap` loss. `Exact Capture` (`Time.captureFramerate > 0`) uses its own exact frame-step branch and tracks mode-switch discards separately.
  - On high-FPS zero-step frames (positive time, not enough yet for one fixed substep), `Warp` and `Auto Settle` checks still run against a dedicated pose-snap baseline that advances only on initialization, reset, settle, or real integration—catching multi-frame sudden jumps without confusing gradual motion or `Refit Colliders` updates. Tapered monitored capsules compare oriented angles (no 180° fold) and center moves (when `Pose Snap Root Distance > 0`).
  - Explicit pause (`_IsPaused`) holds pending time, fades, delays, warps, and Timeline `Stop`; clock-only stops (`Time.timeScale == 0`) pause normal integration while still honoring an explicit Timeline `Stop`. Delayed and immediate `ResetPhysics` share one completion path that clears residual time and warps, increments `SettleGeneration`, and suppresses duplicate integration/apply on that same frame.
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
  - When Layer 2 is disabled, or the group has no operational Layer 2 mesh, they behave as normal Layer 1 SPCR colliders (see [§5.2](#52-mixed-operational-and-skipped-layer-2-meshes-within-one-group-known-limit-002)).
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
4. **Lining Pairing, SMR Pre-Validation, Cross-Character Supply & Optimizations (`P-3a` / `P-3b`)**:
   - Automatically pairs disconnected inner lining layers (`0.1–2.5 mm` apart with opposing normals) to follow outer cloth displacements while preserving their original gap.
   - Pre-validates mesh readability, vertex/normal/bindpose finiteness, bone references, triangle indices, and 4-slot skin weights before initialization, safely skipping only the affected `SkinnedMeshRenderer` (SMR). Typical reasons are an unreadable mesh, `negative-weight`, `non-finite-weight`, `invalid-positive-bone-index`, `null-positive-bone`, and `zero-or-tiny-weight-sum`. Other meshes and Layer 1 keep running, and the skipped mesh names and reasons are written to the log and diagnostics. Mixed-weight boundaries use conservative all-influence world AABBs to avoid culling misses.
   - Other characters' arms, hands, thighs, and calves are supplied via an independent supplier registry—delivering shared-pool limbs even when the other character has Layer 2 OFF or Skirt FK active, and automatically falling back to vanilla `DynamicBoneCollider` when the other character's SPCR is OFF (Studio item `DynamicBoneCollider` components are also supported).
  - **Layer 1 Clock Sync**: Owned Layer 2 deformers consume the exact integrated seconds published by their Layer 1 controller (without re-clamping to `0.001–0.05 s` or overriding with `1/captureFramerate`). On `0 s` frames, exponential residual decay pauses while contact projection, Grab pinch updates, smoothing, and display updates continue. If a valid Layer 1 sample is missing for the current frame/generation, Layer 2 holds at `0 s` and increments `L1ClockMissing`.
   - Uses `Settle Skip` / `Rest Mode` for zero GPU uploads at rest. Surface collider builds are also skipped or shared where possible (`P-3a` / `P-3b`, see [§2.5](#25-performance-optimizations--diagnostics)). High-poly outfits (`>= 1024` active welded groups) parallelize across persistent worker threads.

### 2.4 Weight Cleanup (`Weight Cleanup`, Optional Per-Group Opt-In)
Some modded outfits retain unintended automatic-weight leakage from body bones (e.g., `cf_s_waist02`) down into movable thigh/hem skirt vertices. Even when Layer 1 SPCR bones move cleanly outside the knees, linear blend skinning pulls the mesh surface back toward the body and causes clipping.

- **Non-Destructive GPU Skinning Cleanup**: When enabled for a group under `Settings` → `Physics Groups`, `SkirtMeshWeightCleaner` creates a runtime `Mesh` clone (`HideFlags.DontSave`) via a per-SMR `SkirtMeshCloneLease`, attenuates only mixed body-bone weights (`ChaControl.objBodyBone` descendants that are not driven by any active SPCR group), renormalizes the 4-slot `boneWeights` to `1.0`, and leaves standard GPU skinning in place (**0 ms per-frame overhead** after application).
- **Default Strength**: `Weight Cleanup` is OFF by default. Turning it ON sets the strength to `0.85` (adjustable from `0.05` to `1.00`).
- **Waist Seam Protection & Depth Curve**: Depth 0 fixed root bones, sibling SPCR groups' bones, and non-body bones are strictly preserved. Attenuation follows `SmoothStep(0.05, 0.35, wMov_g)` scaled by a depth-dependent power curve (`Depth 0: 0`, `Depth 1: s^2.5`, `Depth 2: s^1.5`, `Depth >= 3: s`), keeping waist proportions intact at mid-strength while unlocking full removal at `1.00`.
- **Seam Safety & Coexistence**: Vertices at identical bind positions (`1e-5 m` quantization) share the same attenuation factor while preserving each vertex's bone composition (safe for UV seams and zero-thickness linings). Meshes owned by `StudioSoftBody` or without movable skirt weights are skipped automatically, and original meshes are restored on OFF / outfit change / teardown.
- **Pre-Validation**: Before creating a clone, each SMR is checked for readability, matching `bones` / `bindposes`, finite vertices and normals, and valid weights and bone indices. The cleaned weights are checked again before they are applied. An SMR that fails is left on its original mesh and skipped; the rest of the group continues.

### 2.5 Performance Optimizations & Diagnostics

All four optimizations are ON by default and do not change the simulation settings. Each can be switched separately in the `Debug & Info` window or in the `Debug` category of the BepInEx F1 menu (ConfigurationManager).

| Toggle | Layer | What it does |
|---|---|---|
| **`Skip Initial Broadphase (P-2a)`** | 1 | Skips a redundant initial collider bounds check that is recalculated later in the same step. |
| **`Compact Active Colliders (P-2b)`** | 1 | Packs active colliders into compact lists first, so inactive ones are not visited in the collision loops. |
| **`Skip Unused Surface Build (P-3a)`** | 2 | Skips building and copying surface colliders for groups with no operational Layer 2 mesh. Layer 1 colliders and limbs supplied to other characters are unaffected. |
| **`Share Surface Collider Cache (P-3b)`** | 2 | Groups on the same character with identical effective collider settings share one build per frame. Each character has 4 shared slots; any further combination uses a private buffer, so results stay the same. |

**Recording diagnostics**

1. Turn ON **`Record L1 Diagnostics`** in the BepInEx F1 menu (`Debug` category, default OFF). Despite its name, this one toggle records both Layer 1 and Layer 2.
2. Click **`Rebuild`** if you want `SkippedSmrs` to count meshes skipped during setup.
3. Play the scene for the 30-second warm-up, then for as long as you want to measure.
4. Click **`Dump Skirt & Collider Info to Log`** in the `Debug & Info` window.

Changing any of the four optimization toggles while recording discards the samples and restarts the warm-up.

**Reading the Layer 2 section of the dump**

| Item | Meaning |
|---|---|
| `opt=` / `opt_l2=` | Optimization state as two digits: `P-2a` `P-2b` and `P-3a` `P-3b` (`11` = both ON). |
| `window=` | `WARMUP`: still warming up, do not use the values yet. `FULL`: every frame since the warm-up is included. `OVERFLOW`: more than 8,192 frames were recorded and older samples were overwritten, so the percentiles cover only the latest 8,192 (about 136 seconds at 60 fps). |
| `P50` / `P95` / `P99` | Time per frame in ms that 50% / 95% / 99% of frames stay within. `P50` shows the typical load; `P95` and `P99` show spikes. |
| `CharaColliderSync` | Collider sync time for all characters, including distribution to Layer 1 (`L1DistributeMs`), surface builds (`SurfaceBuildMs`), and copies (`SurfaceCopyMs`). |
| `Manager` | Layer 2 deformation manager time, including Studio collider scans, other characters' limbs, and the deformers (`DeformerStepMs`). |
| `L2Total` | `CharaColliderSync` + `Manager` for the same frame. The breakdown lines are already included, so do not add them again. |
| `WorkUploads` / `OriginalUploads` | Mesh uploads of deformed shapes / uploads restoring the original shape. |
| `SettleSkips` / `RestSkips` | Uploads skipped because the shape had settled / nothing was in contact. |
| `ActiveGroupsSum` / `CandidateGroupsSum` / `CulledClustersSum` | Running totals of processed weld groups, contact candidates, and clusters excluded by the bounds check. |
| `SkippedSmrs` | Meshes skipped during setup while recording was ON. Names and reasons are listed on the `[skipped]` lines even without recording. |
| `SurfaceBuildCount` / `SurfaceCopyCount` | Number of surface collider builds / copies. |
| `SharedCacheHits` / `SharedCacheOverflows` | Times `P-3b` reused a shared build / fell back to a private buffer because all 4 slots were in use. |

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
- **Layer 1 Bone Pin Constraint (XPBD Horizontal Spread & Feasible Target)**:
  - Scales down `Hardness` along the grabbed chain by `Grab Release Hardness Scale` and relaxes `Limit Angle` up to `175°` so even stiff presets can lift cleanly.
  - Spreads the grab influence to neighboring chains along a horizontal adjacency graph (CSR), up to `Grab Spread Hops` chains on each side (default `2`), and up and down each chain, so the surrounding cloth lifts together.
  - Normalizes `Weight` across substeps and relaxations, and corrects the pin target to a position the chain can actually reach: at most `Grab Max Reach Scale` (default `1.05×`) of its rest length from the fixed root, and no closer than the bone lengths allow. This prevents bone dislocation and velocity buildup.
  - When a grab is released suddenly, any remaining overstretch is shortened gradually, and that correction is kept out of the velocity so the cloth does not snap.
  - The corrected target is passed to Layer 2 in the same frame, so the bone lift and the vertex pinch aim at the same point.
- **Layer 2 Vertex Pinch & Push Exclusion**:
  - Deterministically locates the welded vertex group in bind space and re-pins anchor displacement after each smoothing pass to form a sharp pinched fingertip peak.
  - Automatically excludes Pass 1 hand-collider push-in within `Grab Exclude Push Radius` around the grab point so fingers do not fight the cloth they are holding.
- **Deterministic Anchors (`Pick`), Cloth-Length Hints & Outfit-Change Safety**:
  - Clicking **`Pick`** locks and saves `(TargetGroupId, ChainIndex, PickOriginSlotKey, DepthRatio, Anchors)` in waist-local coordinates so Timeline scrubbing, `VideoExport` re-renders, differing chain counts, and mirrored outfits reproduce the same grab direction.
  - At `Pick` time (once per pick, zero `LateUpdate` cost, and never auto-clamping), the `Grab` window evaluates active structural edge lengths against other active slots in the same group and displays 0-based hints (e.g., `Grab 0`) when the points coincide or cloth length falls short by more than `5 mm`, together with a deterministic alternative chain candidate when one works across all target instances. Changing `Grab Max Reach Scale`, slot settings, or rebuilding clears the cached hint.
  - Pick failures are separated into three distinct messages: branching chain not reversible via the representative chain map, invalid point/out of build range, and actual chain index `>= 64`.
  - Outfit or accessory changes set a runtime `RearmRequired` guard without altering saved coordinate data to prevent accidental grabs; click `Pick` (or cycle `Weight = 0` / `Enabled = OFF`) to re-arm (Studio scene-load re-application is protected by a 30-frame settle window).

---

## 4. Animation Integration (Timeline / VNGE Clip) & Persistence

### 4.1 Timeline Integration (`[O]` On-Demand Send)
1. When Timeline is installed, supported rows show an **`[O]`** button on the right.
2. Clicking **`[O]`** highlights the button and exposes only that single parameter under `SPCRSkirt` in Timeline's addable list (click again to deselect).
3. Add the track and keyframe it in Timeline. Added tracks remain independent even after selecting other `[O]` items or saving/reloading the scene.
4. Interpolation callbacks only record typed values (`bool` / `int` / `float` / `Vector3`) with zero GC; the same frame's update applies them together, so several keys at the same time never undo each other:
   - **`bool` and `grab.chain` hold the left key's value** and switch at the next key's time. A change such as `7 -> 0` never grabs the chains in between.
   - The last received value is kept while paused and after a rebuild. **During playback, Timeline values take priority over UI and GCT edits.** Editing an item in the UI or through GCT while stopped switches to the edited value and releases the value held by Timeline.
   - Playback values of the seven physics items and of `Surface Deform Margin` / `Max Offset` exist only at runtime and are not saved to the settings.
   - **`phys.*` parameters are per-group**: clicking `[O]` embeds the group currently selected in the left pane's `Edit` tab, so separate groups can animate independent `Wind Force` or `BlendRatio` tracks without overwriting each other.
   - `Surface Deform` items apply to the whole character.
   - Reading values prefers the value held by Timeline, then live runtime values from active instances, and never triggers lazy `CustomPhysics` allocation during playback.
   - `grab.*` parameters are keyed by slot index (`0–3`).
5. **Playback Observation, `Stop`, Loop Wraps & Scrubbing**:
   - The pipeline runner always observes Timeline's playback clock (`playbackTime`, `isPlaying`, `duration`) once per frame—even when diagnostics are OFF—paired with observation-only Harmony hooks on `Stop`, `Play`, `Pause`, `NextFrame`, `PreviousFrame`, `SeekPlaybackTime`, `ApplyPlaybackTime`, and `OnGridTopMouse`. If hooks cannot be installed, it falls back to clock polling (ambiguous transitions are not forced into `Stop`).
   - Operations are assigned monotonic sequence numbers per scene generation and consumed individually by each controller after Stage B and Grab target updates (operations arriving after the runner, such as VideoExport end-of-frame `Stop`, are picked up on the next runner pass). While inside `SeekPlaybackTime` / `ApplyPlaybackTime`, `GetPlaybackState()` exposes the outer playback state so Timeline's temporary flag flip does not alter UI/GCT ownership rules.
   - When `Auto Settle on Pose Snap` is ON:
     - Explicit **`Stop`** (even `0 -> 0` or while `Time.timeScale == 0`) triggers one `Settle` (`L1Reason.Seek`) and resets the `FakeWave` phase and `CollisionScale` to the post-fade/wind baseline for reproducible recording starts. Normal pose snaps leave `FakeWave` phase and `CollisionScale` untouched.
     - **`Pause`** at the same position does not trigger `Settle`, clear residual time, or reset Layer 2 (physics keeps running if Unity's clock is running).
     - **Natural loop wraps** (`loopWrap`) preserve momentum and remainder and only bypass the `0.35 s` cooldown into `DetectPoseSnap` (seamless loops continue smoothly; discontinuous loops settle immediately).
     - **Single-frame step** (`NextFrame` / `PreviousFrame`) bypasses cooldown into `DetectPoseSnap` without resetting sub-step remainder mid-sequence; **continuous grid scrubbing** settles on the initial large jump, suppresses intermediate settles while the pointer is held, and settles once on release.
     - The next valid frame after a Timeline settle allows one cooldown-bypassed `postActionRecheck` in case animator pose updates arrive a frame later (logged separately from `duplicate`).
   - When `Auto Settle on Pose Snap` is OFF, Timeline operations never force `Settle`, synthetic `Warp`, or `SettleGeneration` increments (only dropping stale sub-step remainder on `Stop` or single seek starts).

### 4.2 VNGE Clip (VNAnime2 / Clip2) Integration via GCT
Works with VNGE's built-in **Generic Component Tracker (GCT)** without modifying VNGE:

1. Select the target character in Studio, open VNGE **SSS (Scene Save State)** → Trackable → `Add selected` (if not listed) → enable **`Advanced functions`** → open **Generic Component Tracker**.
2. Enter `SpcrSkirtCharaController` in `Search:` and check **`Component` only (leave `Data name` OFF)**.
3. Expand `SpcrSkirtCharaController`, check the properties you want to track (`Grab0*`–`Grab3*` [`Enabled`, `Weight`, `Chain`, `Depth`, `Offset`], `TimelineWindForce`, `TimelineGravity`, `TimelineBlendRatio`, `TimelineSurfaceDeform*`, etc.), and click **`Update`** (`+GCT` appears in the list).
4. Add the character in **VNAnime2 (Clip2)** and keyframe `gct_data` (redundant same-value writes are skipped automatically).

While Timeline works per group, the GCT `Timeline*` properties immediately rewrite the **character-wide settings** and distribute both physics and `Surface Deform` values at runtime to every group (without overwriting each group's saved `CustomPhysics`). Reading the 7 GCT physics properties returns the live runtime value (preferring the default `skirt` instance, then the first readable non-FK instance, then `skirt`'s saved `CustomPhysics`, then root `Config`; named presets are not lazily loaded during reads to keep getters zero-GC). Use Timeline's `[O]` button when separate groups need independent physics tracks. Loading a preset replaces a group's whole physics settings and cannot be done through GCT properties.

### 4.3 Save Priority, XML Schema & Studio FK Integration
- **Save Priority**: **Studio scene auto-save > Character card / outfit auto-save** (scene data takes priority on load, and duplicating a character preserves its configuration).
- **Schema v14**: Only settings with exactly **`SchemaVersion = 14`** are read. Data from v13 or earlier (`UnsupportedLegacy v13` in the log) and from unknown future versions is not converted or applied. Use **`Export`** / **`Import`** in the header to save and load XML; importing an unsupported file leaves the current settings unchanged.
- **Protection of unsupported data**:
  - **Cards, outfits, and scenes**: The original data is written back unchanged when you save. It is replaced only after you explicitly turn SPCR Skirt on, change a setting, import XML, or load a preset for that character. Saving a scene does not replace old data stored in the characters' own cards or outfits.
  - **Presets**: Unsupported preset files are never overwritten by `Save Preset` or `Restore Built-in`. The only exception is a built-in preset whose content still matches the v0.1.7 default, which is updated to v14 at startup. See [Updating Presets from v0.1.x](PARAMETERS_REFERENCE.md#updating-presets-from-v01x).
  - **Scene import conflicts**: When imported settings cannot be matched safely to a character (for example, because of an ID collision), they are not applied. They are stored separately inside the scene as an archive and kept on later saves. The log reports the number of protected and archived entries.
- **Studio Skirt FK Integration**: Enabling Skirt FK (`BoneGroup.Skirt`) in Studio automatically pauses SPCR physics, Layer 2 deformation, and Grab locks so manual FK posing works unobstructed; turning Skirt FK OFF resumes physics idempotently with residual timestep reset to prevent sudden snaps.

---

## 5. Known Limitations & Safe-Fallback Behavior

### 5.1 Single-Mesh Dresses with `StudioSoftBody` Garment Follow (`KNOWN-LIMIT-001`)
- On standard outfits where top and skirt are separate `SkinnedMeshRenderer` parts, `StudioSoftBody`'s garment follow (`C2GarmentFollow`) targets only the chest area and excludes `_sk_` skirt bones, so there is no conflict.
- On **single-mesh dresses where chest and skirt hem share one `SkinnedMeshRenderer`**, both `SPCRSkirt` (Layer 2 Surface Deform / Weight Cleanup) and `StudioSoftBody` attempt to replace the same `sharedMesh`. To stay safe, `SPCRSkirt` uses **first-owner exclusion**:
  - If an external plugin (`"[soft body"` / `"[C2 external"`) already owns the mesh, `SPCRSkirt` skips Layer 2 and Weight Cleanup for that SMR while keeping Layer 1 bone physics running.
  - If an external plugin claims the mesh afterward, `SPCRSkirt` stops deforming that SMR and does not touch the original mesh or the external mesh. Its own clone goes into a deferred cleanup queue and is freed only after the `SkinnedMeshRenderer` is destroyed, because the external plugin may still restore to it.
  - Clones in use and clones waiting for cleanup share a limit of `64` in total. At the limit, no new clones are created (`retired-queue-full`), and the affected groups fall back as described in §5.2. The `Mesh publications: slots=n/64` line in the diagnostics dump shows the current usage.
- **Recommended usage**: On single-mesh dresses, `StudioSoftBody` garment follow and `SPCRSkirt` Layer 2 / Weight Cleanup cannot both deform the same mesh simultaneously—enable whichever one you prefer for that outfit.

### 5.2 Mixed Operational and Skipped Layer 2 Meshes Within One Group (`KNOWN-LIMIT-002`)
- When **`Hand / Forearm Outer Push (L2)`** is ON and the group has an operational Layer 2 mesh, Layer 1 hand/forearm colliders are automatically disabled for the group so hands do not double-push the skirt in both Layer 1 and Layer 2.
- If **0 operational Layer 2 meshes** remain in a group (e.g., all meshes are unreadable, have corrupted weights, hit external ownership conflicts, or fail slot reservation), the group **automatically falls back to Layer 1 hand/forearm colliders** so hand collision never disappears. Problems found before the collider sync, such as a missing bone or no free slot, take effect on the same frame. Changes that occur after Layer 1 has run, such as an external takeover or an invalid bone matrix, take effect on the **next frame**.
- If a group contains a **mix** of at least one operational Layer 2 mesh and one skipped/unreadable decorative mesh, `SPCRSkirt` **prioritizes Layer 2** (keeping Layer 1 hand exclusion active to prevent double-pushing the main skirt) and logs the skipped mesh names and reasons in both the BepInEx log and diagnostics dump. A candidate group whose only SMRs are owned by a higher-priority group has 0 operational Layer 2 meshes of its own and falls back to Layer 1 hands per instance.
- **Recommended usage**: If you want hands to push an unreadable decorative mesh separately, assign that slot to its own physics group or turn **`Hand / Forearm Outer Push (L2)`** OFF for that group.
