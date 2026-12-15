# 参考とした技術・プラグイン・文献一覧（References）

**Language:** [English](REFERENCES.md) | 日本語

`KK_SPCRSkirt` / `KKS_SPCRSkirt` の設計・実装・互換性検証において参考としたオープンソース技術、数理アルゴリズム、および KK / KKS エコシステム関連プロジェクトの一覧です。

---

## 1. ボーン物理エンジン（第1層 SPCR）

| 技術 / プロジェクト | リンク | 本プラグインでの参考箇所・役割 |
|---|---|---|
| **SPCRJointDynamics** (SPARK CREATIVE Inc., MIT License) | https://github.com/SPARK-inc/SPCRJointDynamics | 第1層スカート物理のコアエンジン原典（制約ベース布ボーン物理：Structural / Shear / Bending 拘束、面衝突、角度制限、JobSystem 設計）。本プラグインでは KK (Unity 5.6 / `.NET 3.5`) および KKS (Unity 2019.4 / `.NET 4.6`) 向けにポーティングし、`RingAntiTwist`・`AutoSettle`・`GrabPinR`・メインスレッド順序制御 Transform I/O 等を拡張 |
| **SPCR Joint Dynamics 技術解説記事** (SPARK CREATIVE Tech Blog) | https://tech.spark-creative.co.jp/entry/2022/06/21/185229 | 拘束種別・サブステップ・パラメータ挙動の設計背景参照 |
| **Automatic-DynamicBone** (OneYoungMean) | https://github.com/OneYoungMean/Automatic-DynamicBone | SPCR 派生実装におけるボーン自動検出、キーワードフィルタ、コライダー自動配置および実行時調整の設計リファレンス |

---

## 2. 頂点変形・幾何アルゴリズム（第2層 Surface Deform）

| 技術 / プロジェクト | リンク | 本プラグインでの参考箇所・役割 |
|---|---|---|
| **StudioSoftBody** (yuricorga) | https://github.com/yuricorga/StudioSoftBody | Unity ランタイムでの `SkinnedMeshRenderer` 逆スキニング、遅延クローン・VRAM 解放、シーム溶接、差分スパース法線回転、`W12` 3×4 生 `float` スカラー順スキニング、`SettleSkip`、常駐ワーカースレッド並列化、片面押し込み、および動的競合共存（`"[soft body"` / `"[C2 external"` 検知）のリファレンス（※実行時依存なし） |
| **Inigo Quilez — 3D Distance Functions (`sdRoundCone`)** (MIT License) | https://iquilezles.org/articles/distfunctions/ | テーパードカプセル（太もも・ふくらはぎ・前腕など両端半径が異なるカプセル）に対する厳密符号付き距離と厳密法線算出式（`Deform/SkirtSurfaceSolver.cs`） |
| **unity-mesh-smoothing** (mattatz, MIT License) | https://github.com/mattatz/unity-mesh-smoothing | 接触境界のメッシュ変位スムージング（Laplacian / HC 系平滑化）の Unity 実装リファレンス |
| **geometry3Sharp** (gradientspace, Boost License) | https://github.com/gradientspace/geometry3Sharp | 鈍角・非均一三角形メッシュにおけるコタンジェント重み（$\frac{1}{2}(\cot\alpha + \cot\beta)$）およびトポロジ隣接グラフ（CSR）構築のリファレンス |
| **Deform** (keenanwoodall, MIT License) | https://github.com/keenanwoodall/Deform | Unity CPU メッシュ変形における `MarkDynamic()`、クローンメッシュのライフサイクル管理、および `localBounds` 管理のリファレンス |
| **Tikhonov Regularization（リッジ回帰 / 正則化最小二乗）** | https://en.wikipedia.org/wiki/Ridge_regression | ABMX 等の極端な非均一スケール・近特異シアー環境下で 3×3 逆スキニング行列が悪条件化した際の安定化フォールバック（$(M^T M + \lambda^2 I)^{-1} M^T \mathbf{w}$） |
| **Rodrigues' Rotation Formula** | https://en.wikipedia.org/wiki/Rodrigues%27_rotation_formula | カスタム法線（アニメ調陰影）を破壊せず面法線変化分だけ個別頂点法線を回転させるスカラー回転式（`RotateFromTo`） |
| **Gram-Schmidt Process** | https://en.wikipedia.org/wiki/Gram%E2%80%93Schmidt_process | 法線回転後に Tangent ベクトルを単位長・直交化しつつ `w`（従法線符号）を保持する再直交化処理（`SurfaceDeformUpdateTangents`） |

---

## 3. コイカツ！ / コイカツ！サンシャイン Modding 基盤・連携リファレンス

| プラグイン / プロジェクト | リンク | 本プラグインでの参考箇所・役割 |
|---|---|---|
| **BepInEx 5** (LGPL-2.1) | https://github.com/BepInEx/BepInEx | プラグイン実行基盤・設定管理（`ConfigEntry`）・ログ出力 |
| **HarmonyX** (MIT License) | https://github.com/BepInEx/HarmonyX | `ChaControl` 衣装変更フックおよび Studio `OCIChar` FK 切替フック・ショートカット制御フックの実装 |
| **IllusionModdingAPI (`KKAPI` / `KKSAPI`)** | https://github.com/IllusionMods/IllusionModdingAPI | `CharaCustomFunctionController`、`SceneCustomFunctionController`、および `KKAPI.Utilities.TimelineCompatibility` による Timeline 連携基盤 |
| **BepisPlugins (`ExtensibleSaveFormat`)** | https://github.com/IllusionMods/BepisPlugins | キャラカード・コーデ・シーンデータへの XML 拡張保存 |
| **HSPlugins (`Timeline` / `VideoExport`)** | https://github.com/IllusionMods/HSPlugins | `Timeline.dll` の `InterpolableModel` / `AddInterpolableModelDynamic` ハッシュ仕様・シーンロード復元動作、および `VideoExport` の `Time.captureFramerate` 固定ステップ仕様の確認 |
| **KK_Plugins (`MaterialEditor`)** | https://github.com/IllusionMods/KK_Plugins | **`[O]` ボタンによるオンデマンド Timeline 送出パターン**（値型別 `AddInterpolableModelDynamic<TValue, TParameter>`＋`RefreshInterpolablesList()`）の設計リファレンス |
| **ComponentUtil (`RSkoi_ComponentUtil`)** | https://github.com/RSkoi/ComponentUtil | UI 各項目横の `[O]` ボタン UX および選択ターゲット切替ワークフローの設計リファレンス |
| **ABMX (`KK_ABMX`)** | https://github.com/ManlyMarco/ABMX | 体型・ボーンの非均一スケール変更と親ボーン追従（`AutoTrackParentBoneEdits`）・逆スキニング耐性検証のリファレンス |
| **KKShadersPlus** | https://github.com/xukmi/KKShadersPlus | KK / KKS 向けカスタムシェーダーにおける法線・Tangent 依存性の確認 |
| **PregnancyPlus** | https://github.com/thojmr/PregnancyPlus | KK / KKS 衣装 `SkinnedMeshRenderer` の頂点変形・BlendShape・シェーダー互換知見の参照 |
| **IllusionFixes** | https://github.com/IllusionMods/IllusionFixes | 衣装差し替え時の `Null Checks` 挙動およびライフサイクル互換性の確認 |
| **DynamicBoneDistributionEditor** | https://github.com/Njaecha/DynamicBoneDistributionEditor | KK / KKS の `DynamicBone` パラメータ分布・カーブ設計の参考 |
| **DynamicBoneColliderAssignmentFix** | https://github.com/KCFunica/DynamicBoneColliderAssignmentFix | キャラ置換・ボーン再生成時における `DynamicBone` / コライダー参照安全性設計の参考 |
