# Referenced Technologies, Plugins & Literature (References)

**Language:** English | [日本語](REFERENCES.ja.md)

This document lists the open-source projects, mathematical algorithms, and KK / KKS modding ecosystem references consulted during the design, implementation, and compatibility verification of `KK_SPCRSkirt` / `KKS_SPCRSkirt`.

---

## 1. Bone Physics Engine (Layer 1: SPCR)

| Project / Resource | Link | Role / Reference Area |
|---|---|---|
| **SPCRJointDynamics** (SPARK CREATIVE Inc., MIT License) | https://github.com/SPARK-inc/SPCRJointDynamics | Original core engine for Layer 1 constraint-based cloth/bone physics (Structural / Shear / Bending constraints, surface collision, angle limits, JobSystem design). Ported and extended in this plugin for KK (Unity 5.6 / `.NET 3.5`) and KKS (Unity 2019.4 / `.NET 4.6`) with `RingAntiTwist`, `AutoSettle`, `GrabPinR`, and main-thread ordered Transform I/O |
| **SPCR Joint Dynamics Technical Article** (SPARK CREATIVE Tech Blog) | https://tech.spark-creative.co.jp/entry/2022/06/21/185229 | Design background on constraint types, substeps, and parameter behavior |
| **Automatic-DynamicBone** (OneYoungMean) | https://github.com/OneYoungMean/Automatic-DynamicBone | Reference for SPCR-derived automatic bone detection, keyword filtering, automatic collider placement, and runtime tuning |

---

## 2. Vertex Deformation & Geometry Algorithms (Layer 2: Surface Deform)

| Project / Algorithm | Link | Role / Reference Area |
|---|---|---|
| **StudioSoftBody** (yuricorga) | https://github.com/yuricorga/StudioSoftBody | Reference for runtime `SkinnedMeshRenderer` inverse skinning, lazy mesh cloning and VRAM cleanup, seam welding, differential sparse normal rotation, `W12` 3×4 raw-`float` scalar forward skinning, `SettleSkip`, persistent worker-thread parallelization, one-sided push-in, and dynamic conflict coexistence (`"[soft body"` / `"[C2 external"` detection) *(no runtime dependency)* |
| **Inigo Quilez — 3D Distance Functions (`sdRoundCone`)** (MIT License) | https://iquilezles.org/articles/distfunctions/ | Exact signed distance and analytical normal formula for tapered capsules (thighs, calves, forearms, etc.) used in `Deform/SkirtSurfaceSolver.cs` |
| **unity-mesh-smoothing** (mattatz, MIT License) | https://github.com/mattatz/unity-mesh-smoothing | Unity implementation reference for contact-boundary mesh displacement smoothing (Laplacian / HC smoothing) |
| **geometry3Sharp** (gradientspace, Boost License) | https://github.com/gradientspace/geometry3Sharp | Reference for cotangent weights ($\frac{1}{2}(\cot\alpha + \cot\beta)$) and CSR topological adjacency graph construction on obtuse/non-uniform triangle meshes |
| **Deform** (keenanwoodall, MIT License) | https://github.com/keenanwoodall/Deform | Reference for `MarkDynamic()`, cloned mesh lifecycle management, and `localBounds` handling in Unity CPU mesh deformation |
| **Tikhonov Regularization (Ridge Regression)** | https://en.wikipedia.org/wiki/Ridge_regression | Stabilization fallback ($(M^T M + \lambda^2 I)^{-1} M^T \mathbf{w}$) when the 3×3 inverse-skinning matrix becomes ill-conditioned under extreme non-uniform scaling or near-singular shear (e.g., ABMX) |
| **Rodrigues' Rotation Formula** | https://en.wikipedia.org/wiki/Rodrigues%27_rotation_formula | Scalar vector rotation (`RotateFromTo`) to rotate custom anime normals by the face-normal delta without destroying authored shading |
| **Gram-Schmidt Process** | https://en.wikipedia.org/wiki/Gram%E2%80%93Schmidt_process | Re-orthogonalization of tangent vectors to unit length after normal rotation while preserving the bitangent sign `w` (`SurfaceDeformUpdateTangents`) |

---

## 3. Koikatu / Koikatsu Sunshine Modding Frameworks & Ecosystem

| Plugin / Project | Link | Role / Reference Area |
|---|---|---|
| **BepInEx 5** (LGPL-2.1) | https://github.com/BepInEx/BepInEx | Plugin runtime framework, configuration (`ConfigEntry`), and logging |
| **HarmonyX** (MIT License) | https://github.com/BepInEx/HarmonyX | Harmony patches for `ChaControl` outfit/accessory hooks, Studio `OCIChar` FK toggle hooks, and shortcut guard hooks |
| **IllusionModdingAPI (`KKAPI` / `KKSAPI`)** | https://github.com/IllusionMods/IllusionModdingAPI | `CharaCustomFunctionController`, `SceneCustomFunctionController`, and `KKAPI.Utilities.TimelineCompatibility` |
| **BepisPlugins (`ExtensibleSaveFormat`)** | https://github.com/IllusionMods/BepisPlugins | XML extended data persistence for character cards, outfits, and Studio scenes |
| **HSPlugins (`Timeline` / `VideoExport`)** | https://github.com/IllusionMods/HSPlugins | Verification of `Timeline.dll` `InterpolableModel` / `AddInterpolableModelDynamic` hashing and scene-load restoration, and `VideoExport` `Time.captureFramerate` fixed-step capture behavior |
| **KK_Plugins (`MaterialEditor`)** | https://github.com/IllusionMods/KK_Plugins | Design reference for the **`[O]` button on-demand Timeline send pattern** (typed `AddInterpolableModelDynamic<TValue, TParameter>` + `RefreshInterpolablesList()`) |
| **ComponentUtil (`RSkoi_ComponentUtil`)** | https://github.com/RSkoi/ComponentUtil | UX reference for per-row `[O]` Timeline buttons and target-selection workflows |
| **ABMX (`KK_ABMX`)** | https://github.com/ManlyMarco/ABMX | Reference for non-uniform body/bone scale edits, parent-bone tracking (`AutoTrackParentBoneEdits`), and inverse-skinning robustness |
| **KKShadersPlus** | https://github.com/xukmi/KKShadersPlus | Verification of normal/tangent dependencies in KK / KKS custom shaders |
| **PregnancyPlus** | https://github.com/thojmr/PregnancyPlus | Reference for KK / KKS clothing `SkinnedMeshRenderer` vertex deformation, BlendShapes, and shader compatibility |
| **IllusionFixes** | https://github.com/IllusionMods/IllusionFixes | Verification of `Null Checks` behavior and lifecycle compatibility during outfit changes |
| **DynamicBoneDistributionEditor** | https://github.com/Njaecha/DynamicBoneDistributionEditor | Reference for KK / KKS `DynamicBone` parameter distribution and curve design |
| **DynamicBoneColliderAssignmentFix** | https://github.com/KCFunica/DynamicBoneColliderAssignmentFix | Reference for `DynamicBone` / collider reference safety during character reloads and bone regeneration |
