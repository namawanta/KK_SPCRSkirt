# Third-Party Notices

This project (`KK_SPCRSkirt`) incorporates or references the following third-party software and algorithms:

## 1. Included / Adapted Source Code

### SPCRJointDynamics
- **Copyright**: Copyright (c) 2018 SPARK-inc / SPARKCREATIVE
- **License**: MIT License
- **Source**: https://github.com/SPARK-inc/SPCRJointDynamics
- **Usage**: Adapted in `src/SPCRSkirt.Shared/SPCR/` as the Layer 1 cloth/bone physics solver, extended for KK (Unity 5.6 / `.NET 3.5`) and KKS (Unity 2019.4 / `.NET 4.6`).

## 2. Referenced Algorithms & Design Inspirations (No Runtime Dependency)

- **sdRoundCone** (Inigo Quilez, MIT License): https://iquilezles.org/articles/distfunctions/ — Signed distance and exact normal calculation for tapered capsules in `src/SPCRSkirt.Core/Deform/SkirtSurfaceSolver.cs`.
- **StudioSoftBody** (yuricorga): https://github.com/yuricorga/StudioSoftBody — Architectural reference for inverse skinning, seam welding, sparse normal rotation, and external mesh ownership coexistence.
- **unity-mesh-smoothing** (mattatz, MIT License): https://github.com/mattatz/unity-mesh-smoothing — Mesh displacement smoothing reference.
- **geometry3Sharp** (gradientspace, Boost Software License 1.0): https://github.com/gradientspace/geometry3Sharp — Cotangent weight and CSR adjacency reference.
- **Deform** (keenanwoodall, MIT License): https://github.com/keenanwoodall/Deform — Dynamic mesh lifecycle and bounds management reference.

## 3. Runtime Dependencies (Loaded Separately by BepInEx / Game Environment)

- **BepInEx 5** (LGPL-2.1): https://github.com/BepInEx/BepInEx
- **HarmonyX** (MIT License): https://github.com/BepInEx/HarmonyX
- **IllusionModdingAPI (`KKAPI` / `KKSAPI`)** (GPL-3.0): https://github.com/IllusionMods/IllusionModdingAPI
- **BepisPlugins (`ExtensibleSaveFormat`)** (GPL-3.0): https://github.com/IllusionMods/BepisPlugins
