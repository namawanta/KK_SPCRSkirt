# 基本動作解説（How It Works）

**Language:** [English](HOW_IT_WORKS.md) | 日本語

本ドキュメントでは、`KK_SPCRSkirt` / `KKS_SPCRSkirt`（プラグイン識別子 `spcr.skirt`）がどの衣装・ボーンをスカートとして認識し、物理グループ管理・第1層（SPCR ボーン物理）・コライダー・第2層（Surface Deform）・つまみ上げ（Grab）・アニメーション連携をどのような順序と仕組みで動かしているかを解説します。

---

## 1. 対象オブジェクト・ボーンの選ばれ方

ウィンドウ左上の有効トグルを ON にする（または衣装変更・`Rebuild` が走る）と、`SkirtDetector` が以下のステップで対象スロットを自動検出します。

### 1.1 スキャン範囲と髪ボーン除外
1. **トップス・ボトムス**: `ChaControl.objClothes[0]`（トップス：`Include Top Clothes` ON 時）および `objClothes[1]`（ボトムス：`Include Bot Clothes` ON 時）配下の `DynamicBone` を収集します。
2. **アクセサリ／拡張衣装**: `Include Accessory Skirts` が ON の場合、`ChaControl` 全体から `MoreAccessories` / `ClothesToAccessories` 等を含む外部 `DynamicBone` も収集します。`ChaControl.objAccessory` は 20 枠固定を仮定せず `.Length` で全枠を走査します（`MoreAccessories` の非同期スロット生成には最大 2 秒の readiness リトライで追従）。
3. **髪ボーンの自動除外**: 頭・髪ルート配下の `DynamicBone` はスキャン対象から自動的に除外されます。
4. **非アクティブ除外**: `!gameObject.activeInHierarchy`（非表示スロット／無効化階層）の `DynamicBone` は候補から完全に除外されます。

### 1.2 2 系統分離モデル（系統 A / 系統 B）
検出されたスロットは、ボーンの所有形態によって 2 系統に分けて扱われます。

| 系統 | 種別 | 判定 | ボーンクローン |
|---|---|---|---|
| **系統 A** | `SharedBodySkirt` | 体側共用 `cf_j_sk_*` / `cm_j_sk_*` を参照（`ClothesToAccessories` でアクセ枠へ移した通常スカートも含む） | 系統 A の全スロットが同一グループに属し未所属（OFF）が無い場合は**不要**（体側 `sk_*` を直接 1 つの共有インスタンスとして駆動）。グループ混在または未所属ありの場合はグループごとにクローン分離 |
| **系統 B** | `IndependentCloth` / `IndependentAccessory` | 衣装／アクセサリ枠配下の独立ボーン群 | **不要**（各スロット独自のボーン階層をそのまま駆動） |

- 系統 A を最優先で確定し、アタッチ階層・腰近傍フィルタは系統 B にのみ適用します。
- 系統 A のクローン分離判定（`SkirtGroupLogic.ResolveSharedBodyPlan`）は **系統 A のみ** を参照するため、未所属（OFF）のアクセサリがあっても標準スカートがクローン分離経路へ落ちることはありません。
- 系統 A を体側 `sk_*` 直接駆動する場合、参照先 `sk_*` ボーン上の `DynamicBone` はすべて `SourceDynamicBones` に収集して無効化し、バニラ DB との二重駆動を防ぎます（男性 `cm_j_sk_*` / `ClothesToAccessories` 複数同時装着を含む）。

### 1.3 標準スカート（バニラ `cf_j_sk_*` / `cm_j_sk_*`）の検出
- `DynamicBone.m_Root`（または直下の子ボーン）に `cf_d_sk_` / `cf_j_sk_` / `cm_d_sk_` / `cm_j_sk_` を含むものを**標準スカート**として分類します（男性キャラの `cm_` 系にも対応）。
- 同時に `SkirtSlotScanner` が各衣装・アクセサリの `SkinnedMeshRenderer` を検査し、**深さ 1 段目以降のスカートボーンに実際のメッシュウェイトが乗っているスロット**だけを「有効なスカートスロット」として登録します。
  - これにより、`cf_j_sk_*` へ `DynamicBone` を持っていても実際にはスカート頂点を持たない下着パーツ等は自動除外されます。
- 複数の衣装パーツ（例：トップスとボトムス）が同じ体ボーン `cf_j_sk_*` を共有している場合、後述の物理グループ割り当てに従って統合またはグループ単位でクローン分離されます。

### 1.4 系統 B（MOD スカート・独立アクセ）の構造判定と初期割り当て
`SkirtDetector.BuildCatalog` が全候補を 1 パスで走査し、`SkirtSlotCatalog`（系統 A / 系統 B を別コレクションで保持）を生成します。誤検出防止はすべて**構造判定**で行い、ボーン名ブラックリストには依存しません（手動除外用の `Excluded Bone Keywords` は既定で空）。

1. **アタッチ領域分類（`RefObjKey` Transform 集合）**: 文字列プレフィックス照合ではなく、`ChaControl.GetReferenceInfo` で取得した実 `Transform` 集合と `ChaAccessoryDefine.CheckPartsOfHead` を用いて `Head` / `UpperBody` / `WaistLowerBody` を判定します（`ClothesToAccessories` の `CTA_` リネームにも耐性）。
2. **スケール正規化 3D 腰近傍判定**: `InverseTransformPoint`（ABMX `lossyScale` の歪み）を使わず、ワールド空間＋体幹基準長 $L = \|\mathbf{p}_{\text{head}} - \mathbf{p}_{\text{waist01}}\|$ で正規化します。前屈姿勢・逆立ち・ABMX 拡縮・キャラ全体拡縮でも判定が破綻しません。ウィンドウは非対称（下方 `-0.90L` 〜 上方 `+0.60L`、水平半径 `0.70L`、3D 距離 `0.95L`）で、頭部に近い候補は既定 OFF です。
3. **トポロジ判別と自動ループ**: 純 2D の `SkirtChainSorter` が 2×2 共分散の固有値から扁平比を算出し、`OpenSheet`（直線・浅い弧・開いたシート）と `Ring`（円周・筒状）を判別します。`Ring` でも最大角度ギャップが `1.6 × 360° / 本数` を超える（260° 弧・60° スリット等）場合は閉じません。非ループ時は `RingAntiTwist` も自動抑止されます。
4. **`m_Exclusions` / `m_notRolls` の尊重**: 検出時に各 `DynamicBone` の `m_Exclusions` を適用してからチェーン数・広がり・トポロジを算出します。`m_notRolls` は「中間にある無ウェイトボーンのみポイントを作らず子孫を直近の親ポイントへ再ペアレントする」バニラ互換挙動です（実ウェイト付きボーン・末端連続 `m_notRolls`・手動 `Max Depth` 指定範囲ではスキップせず、ロングスカートの裾打ち切りを防ぎます）。
5. **1 本鎖アクセサリ**: チェーン 1 本だけの独立アクセサリもカタログへ登録されますが、既定は OFF（`DiagnosticReason = "SingleChain"`）です。左ペイン `Assign` タブの `Single-Chain Accessories` から手動でグループへ割り当てた場合のみ動作し、横拘束・`RingAntiTwist`・面衝突・ループが自動で OFF になります。
6. **一意 `SlotKey`**: `Mod:Cloth:<slotIndex>:<relativePath>` / `Mod:Acc:<slotIndex>:<relativePath>`。表示名は末尾ノード名＋チェーン数（例：`Top / dress (12ch)`、`Acc #36 / n_j_ribon_00 (4ch)`）で、直下に実際の衣装／アクセサリ名も表示されます。

**初期割り当て（`DefaultGroupId`）判定テーブル** — ユーザーが `SlotAssignments` に明示設定していれば常にユーザー優先。

| # | 条件 | 初期割り当て | `DiagnosticReason` |
|---|---|---|---|
| 1 | 1 本鎖（`ChainCount == 1`） | **OFF（未所属）** | `SingleChain` |
| 2 | `Enable MOD Skirt Heuristic` が OFF | **OFF（未所属）** | `ModHeuristicDisabled` |
| 3 | 元から `db.enabled == false`（自管理休止を除く） | **OFF（未所属）** | `DisabledDB(noShake/DBDE)` |
| 4 | `AttachRegion` が `Head` / `UpperBody` | **OFF（未所属）** | `Attach(Head)` / `Attach(UpperBody)` |
| 5 | チェーン数 `< MOD Min Radial Chains` | **OFF（未所属）** | `BelowMinChains(n<min)` |
| 6 | 系統 B-1（衣装）かつ広がりあり | **既定グループ（`skirt`）** | `ClothModDefault` |
| 7 | 系統 B-2（アクセ）で腰近傍 3D 幾何判定に失敗 | **OFF（未所属）** | `FarFromWaist(...)` |
| 8 | 放射状の広がりなし（`!HasSpread`） | **OFF（未所属）** | `NoRadialSpread` |
| 9 | 系統 B-2 かつ腰近傍・広がりあり | **既定グループ（`skirt`）** | `WaistAccessorySkirt` |

### 1.5 軸非依存の周回ソートと自動ループ判定
- 各チェーンの根元→子ボーン方向の平均軸から投影平面を自動算出するため、親ボーンが Y-up でない MOD 衣装（Z-up や傾いた `dress` ボーン等）でも正しく円周順（`0°..360°`）に並べ替えます。
- チェーン本数が 4 本以上かつ扁平比が `0.25` 以上で、最大角度ギャップが `1.6 × 360° / 本数` 未満かつ `110°` 未満の場合のみ、自動的に全周ループ（`AutoIsLoop = true`）と判定し、先頭と末尾のチェーンを横拘束で閉じます（`Loop Mode` で `Loop` / `Open` を手動強制することも可能）。

### 1.6 初期姿勢の復元と未ウェイト末端ボーンの自動トリム
- **初期姿勢復元**: 揺れ途中やアニメーション中に `Rebuild` しても静止長（Rest Length）が歪まないよう、バニラ `DynamicBone` を無効化した直後に `DynamicBone.InitTransforms()` で装着時の正確な初期ローカル姿勢へ戻します（`m_Particles` 外の元 `m_notRolls` ボーンもキャラ単位の初期ポーズキャッシュ＋`Teardown()` 時の可動ボーン復元で保護し、`m_Particles` を保持する DB が 1 つも無い場合のみ `sharedMesh.bindposes` を安全ガード付きでフォールバック使用）。
- **未ウェイト末端トリム（`Auto Trim Unweighted Tail Bones`）**: 衣装メッシュの読み取り可能なスキンウェイト（閾値 `>= 0.05`）から最深ウェイト深度を調べ、回転に必要な `+1` 終端ポイントより先の余剰先端ボーン（ミニスカ下の透明ボーン等）を SPCR の拘束網から自動カットします。`SharedBodySkirt` や全周ループ（`Ring`）ではグループ内の最深ウェイトへ全チェーンを揃えて横拘束・面衝突の段差を防ぎます。

### 1.7 物理グループ管理（スキーマ v13）

本プラグインでは全スロットを**ユーザー管理の物理グループ**で管理します。左ペインは **`Edit`** / **`Assign (N)`** の 2 タブ構成（検索フィルタ・衣装／アクセサリ名表示・選択スロット位置の XYZ 軸ギズモ付）になっています。

| 状態 | 動作と使い分け |
|---|---|
| **グループ所属（`Edit` タブ）** | 同じグループに属する全スロットが **1 つの物理・Grab・コライダー設定単位** として扱われます。二重スカートも 1 グループにまとめれば同じプリセット・コライダーで動き、Grab でも同時に掴めます。 |
| **未所属 / OFF（`Assign` タブ）** | グループ ID が空のスロットは SPCR の対象外となり、バニラの `DynamicBone` がそのまま維持されます。`Other Accessory / Cloth Groups` と `Single-Chain Accessories` の 2 段折りたたみで格納され、折りたたみ中は描画を省略するため多アクセサリ環境でも軽量です。 |

- **既定グループ `skirt`**: 最初から存在し削除できません。系統 A（体側 `cf_j_sk_*` 共有）や腰近傍 MOD スカートはここへ自動所属します。
- **グループ単位の設定**:
  - `Settings` タブ（`Physics Groups`）: 表示名 / `Allow Grab` / `Surface Deform (L2)` / `Movable Limit Radius` / `Weight Cleanup` / `Execution Order`
  - `Edit` タブ（`Preset` バー）および `Basic` / `Advanced` タブ: プリセット名および物理パラメーター
  - `Colliders` ウィンドウ（`Group Colliders`）: **23 部位 Collider マスク** / **`Hand / Forearm Outer Push (L2)`**
- **クローン分離の自動判定**: 系統 A の全スロットが同一グループに属し、かつ未所属（OFF）が 1 つも無い場合のみ体側 `sk_*` を直接 1 つの共有インスタンスとして駆動します。それ以外（グループ混在・未所属あり）はグループごとにクローン分離（`DetachedSlotHandle.CreateCombined`）して相互保護します。
- **`CustomPhysics` の遅延生成**: グループに `PresetName` を設定しただけでは `CustomPhysics` は生成されず、ユーザーが実際にスライダー／トグルを変更した瞬間だけスナップショットが生成・保存されます。大量オプトイン時の XML 肥大を防ぎます。

---

## 2. 二層ハイブリッド物理アーキテクチャと実行順

本プラグインは毎フレーム以下の固定順序で実行され、**0 フレーム遅延**かつ**通常フレームゼロ GC**で動作します。

```text
[Timeline InterpolateBefore]      … キーフレーム補間値をゼロGCで直接反映
[VNGE GCT SetValue]               … Clip2 の補間値を公開プロパティ経由で反映
[Order -100]  SpcrSkirtEarlyRunner.Update()            … ボーン初期姿勢リセット
[Order 20000] SpcrSkirtPipelineRunner.LateUpdate()       … 単一オーケストレータ（直列実行）
                ├─ 1. SpcrSkirtCharaController           … 親ボーン追従・コライダー同期・Grab 目標解決
                ├─ 2. SPCRJointDynamicsJobManager        … 【第1層】SPCR ボーン物理計算＆ボーン Transform 反映
                └─ 3. SkirtSurfaceDeformManager          … 【第2層】確定ボーン姿勢からの頂点補正＆逆スキニング
[Order 21000] StudioSoftBody.SBPlugin.LateUpdate()       … 外部プラグイン（動的競合監視対象）
```

> `Execution Order` を `AfterDefault` にしたグループは、上記の既定順序の後に実行されます。

### 2.1 第1層：SPCR ボーン物理（`SPCR/*`）
- **役割**: 大きな揺れ、重力、風、円周ループの張り、体・脚・床との粗い衝突、めくれ防止角度制限、およびポーズ急変時の自動整列（`Auto Settle`）を担当します。
- **拘束網**: 縦構造（伸びちぎれ防止）・横構造（裾幅）・曲げ拘束・`Ring Anti-Twist`（`Shear OFF` 時のフラフープねじれ防止）・`Surface Collision`（チェーン間ポリゴン面による押し出し）を組み合わせています。
- **`Movable Limit Radius`**: グループ単位で `0.01〜0.50 m` を指定すると、各物理点が元アニメ姿勢（`PointRW.Position_CurrentTransform`）からその半径以内に拘束されます。`OFF`（既定）では無効です（ダミー GameObject を生成しないゼロ GO 方式）。
- **マルチスレッドと安全性の両立**: KKS ビルドでは重い物理シミュレーション本体（`JobExecuteSimulation`）を Unity JobSystem のワーカースレッドで並列実行し、KK ビルドでは互換配列＋非 Job 直列パスで安全に実行します。ボーン `Transform` の読み書き 4 箇所は両環境ともメインスレッドで親→子配列順に実行することで、複数コントローラ（グループ併用時等）の競合・ボーン爆発を防いでいます。

### 2.2 コライダー供給（`ColliderBridge` / `CharacterColliderPool`）と部位個別調整
- **全身共有コライダープール（23 部位）**: キャラ単位で最大 **23 部位**（`Head` / `Neck` / `Chest` / `BustL/R` / `ShoulderL/R` / `UpperArmL/R` / `ForearmL/R` / `HandL/R` / `UpperWaist` / `Waist` / `Pelvis` / `ButtL/R` / `ThighL/R` / `CalfL/R` / `Floor`）のコライダープロキシを**固定インデックス順**で生成します（`CharacterColliderPool`）。
  - 形状はキャラの実体メッシュ（`o_body_a` / `o_body_cf` 等）および頭ランドマークから自動フィットするため、体型改変（ABMX 等）や `KK_Colliders` / `KKS_Colliders` の有無に左右されにくいのが特徴です。
  - `Colliders` ウィンドウ上部の **`Refit Colliders`** で手動再フィットできます（`Auto Track Parent Bone Edits` 有効時は体型変化を自動検知して再フィットします）。
- **グループ別の有効・無効とキャラ全体マスターミュート**:
  - 各グループの `ColliderMask & ~colliders.DisabledParts` で判定し、共有プロキシの `enabled` を書き換えずにジョブ側の `_ColliderGroupEnabled` へ配布します。これにより、複数グループが同じコライダープールを共有しつつグループ別に異なる部位マスクを持てます。
  - `Colliders` ウィンドウでは 23 部位の 3 列トグル（5 種の部位プリセット＋T-Pose ワイヤープレビュー付）、**14 部位個別チューニング**（`Radius Scale` / `Length Scale` / `Radius Offset` / `Offset X,Y,Z`・左右対称自動ミラー）、および左右独立を含むキャラ全体マスターミュート（`Mute` / `Mute L`・`Mute R`）を調整できます。
- **`OuterPusher`（手・前腕の片面押し込み）**: 対象は **`ForearmL` / `ForearmR` / `HandL` / `HandR` のみ**（`UpperArm` は除外）。
  - グループで **`Hand / Forearm Outer Push (L2)`** が **ON** かつ第2層 `Surface Deform` が有効なとき、手・前腕コライダーは**第1層 SPCR では無効化**され、**第2層（片面凹み）専用**として機能します（第1層が腕でスカート全体をドーム状に膨らませる現象を防止）。
  - 第2層が無効なときは通常通り第1層 SPCR のボーン衝突として働きます。
- **床コライダー**: 半径 100 m の球を `Floor` 部位として 1 つ保持します（第2層の対象外）。
- **外部 `DynamicBoneCollider` との関係**: 第1層 SPCR は全身 `BodyMesh` 共有コライダープールに一本化されています。シーン内の他キャラの肢体や Studio アイテムの `DynamicBoneCollider` は第2層 `Surface Deform` 側で参照されます（バニラ `DynamicBoneCollider` 自体は破棄しないため他プラグインへ影響しません）。

### 2.3 第2層：Surface Deform（`Deform/*`）
`Settings` タブの **`Enable Surface Deform (Layer 2)`**（キャラ共通ゲート）と各グループの **`Surface Deform (L2)`** の両方が ON のとき、第1層で確定したボーン姿勢に対して頂点単位の補正を行います。

1. **2 段階の厳密 `sdRoundCone` 投影**:
   - **パス 1（手・前腕 `IsOuterPusher`）**: 外側から布へ侵入したときだけ内向き（$-\mathbf{n}_{\text{out}}$）へ片面押し込みを行い、局所的な凹みを作ります（内側からは押さず、巻き込み膨張を防止）。
   - **パス 2（体幹・脚・他キャラ・Studio アイテム）**: テーパードカプセルの厳密符号付き距離が `Surface Deform Margin` 未満の頂点を外向き円錐法線方向へ押し出し、ボーン間隙からの微小貫通を解消します。
2. **境界保護と平滑化**:
   - スカートボーンウェイト `0.05..0.35` の連続ソフトマスク＋固定隣接ノード（Dirichlet-0 境界）とコタンジェント重み平滑化により、腰部境界に段差が出ない滑らかな変形を行います。
3. **逆スキニングと法線保護**:
   - 補正後のワールド変位を 4 ボーン LBS 逆スキニング（悪条件時は Tikhonov 正則化フォールバック）でバインド空間へ戻し、遅延生成したクローンメッシュへ書き戻します。
   - 位置溶接（`PosWeld`）と法線溶接（`NormalWeld`）を分離しているため、表裏ゼロ厚み布でも法線が相殺されず、元メッシュのアニメ調カスタム法線を保ったまま面法線変化分だけ回転（Rodrigues 回転）します。
4. **裏地ペア追従・他キャラ／アイテム連携・競合共存**:
   - 距離 `0.1〜2.5mm` かつ逆法線の非接続メッシュ層（裏地）を自動ペアリングし、外層変位へ元ギャップ保持で追従させます。
   - シーン内の他キャラの腕・手・太ももおよび Studio アイテムの `DynamicBoneCollider` にも反応します。
   - `StudioSoftBody` 等が同一メッシュをクローンしている場合（`"[soft body"` / `"[C2 external"`）を検知すると第2層のみ自動で安全休止します。
   - 静止時は `Settle Skip` / `Rest Mode` により GPU アップロードを省略し、高ポリゴン衣装（アクティブグループ `>= 1024`）は常駐ワーカースレッドで並列計算します。

### 2.4 ウェイトクリーンアップ（`Weight Cleanup`・グループ別オプトイン）
MOD 衣装によっては、自動ウェイト付けの漏れにより太もも〜裾の可動スカート頂点へ素体ボーン（`cf_s_waist02` 等）のウェイトが広く混在していることがあります。この場合、第1層 SPCR のボーン拘束ラインは膝の外側を正しく避けていても、スキニングの加重平均によって布表面だけが内側へ引き戻され貫通が発生します。

- **非破壊クローンによる GPU スキニング維持**: `Settings` タブの `Physics Groups` でグループ単位に ON にすると、SMR 単位のリース（`SkirtMeshCloneLease`）経由で一時クローンメッシュ（`HideFlags.DontSave`）を生成し、素体ボーン（`ChaControl.objBodyBone` 配下かつ他グループ未所属）の混在ウェイトのみを減衰して 4 スロット合計 `1.0` に再正規化します。適用後は Unity 標準の GPU スキニングでそのまま動作するため、**毎フレームの追加負荷は 0 ms** です。
- **ウエスト保護と深度別カーブ**: Depth 0（固定ルート）・他グループの揺れボーン・非素体ボーンは厳密に保護します。可動部には `SmoothStep(0.05, 0.35, wMov_g)` と深度別累乗カーブ（`Depth 0: 0` / `Depth 1: s^2.5` / `Depth 2: s^1.5` / `Depth >= 3: s`）を掛け、低〜中強度では腰の体型追従を保ちつつ、`0.85〜1.00` で太もも〜膝上の引き戻しを完全に解消できます。
- **シーム裂け防止と安全共存**: 同一バインド座標の溶接グループ（`1e-5 m` 量子化）へ共通の減衰係数を適用しつつ各頂点のボーン構成を維持するため、UV シーム裂けや表裏ゼロ厚み裏地の反転を防ぎます。`StudioSoftBody` 管理メッシュや可動スカートウェイトの無い SMR は自動スキップし、OFF／着替え／終了時に元メッシュへ復元します。

---

## 3. スカートつまみ上げ（Skirt Grab）の仕組み

キャラクターごとに **4 スロット（Slot 0..3）** を持ちます（既定：Slot 0 = 自キャラ左手、Slot 1 = 自キャラ右手、Slot 2/3 = `None`）。Studio では全スロットで自キャラ左右手・他キャラ左右手・Studio アイテム／フォルダ／FK ボーンを選択できます（Maker では自キャラ左右手のみ選択可）。

- **グループ単位の Grab 可否（`Allow Grab`）**: 掴めるのは `Settings` タブの `Physics Groups` で `Allow Grab` を ON にしたグループだけです（既定グループ `skirt` も既定は OFF のため、使用時は明示的に ON にします）。
- **`Target Group` とグループ内同時掴み**:
  - `Grab` ウィンドウの各スロットで `Auto` または任意の `Allow Grab` グループを選べます。`Auto`（既定）は掴んだ瞬間に最寄りの `Allow Grab` グループを 1 つだけ解決してランタイム保持します（複数グループの誤同時掴みを防止）。
  - 1 回の Grab で対象グループに属する**全インスタンス**が同時に掴まれるため、別ボーン構造の二重スカートも 1 グループにまとめれば同時に持ち上がります。チェーン数が異なるインスタンス間は初期角度に基づくトポロジ写像で自動対応します。
- **外部ターゲットとピッカー（Studio 専用）**:
  - `Target` で `Other Chara Left Hand` / `Other Chara Right Hand` / `Studio Item` を選ぶと、他キャラのドロップダウン選択または **`[Pick Object]`** 待機モードでの 3D ギズモ／Workspace クリックで相手を指定できます（`Esc` または `Cancel Pick` でキャンセル、自キャラ自身は除外、別種オブジェクトをクリックした場合は対応タイプへ自動切替）。
  - 他キャラ手は男女ボーン（`cf_j_*` / `cm_j_*` / 簡易 `a_n_*`）を自動解決し、相手キャラ非表示（`!visibleAll`）時は一時解放して再表示で自動復帰します。
  - Studio アイテム／フォルダ／FK ボーンは非表示（目アイコン OFF）でもハンドルとして追従を継続し、FK ボーン指定時はルート Transform からの相対パス（`TargetSubPath`）を保持します。
  - シーン Load / Import / 複製時は Studio の `dicKey` を安全にリマップし、対象削除時は即座に参照をクリアします（カード／コーデ／XML 単体読込時は孤立した外部 ID を自動で `-1` へサニタイズ）。
- **手ターゲット座標**: 親指先（`cf_j_thumb03_L/R` / `cm_j_thumb03_L/R`）と人差し指先（`cf_j_index03_L/R` / `cm_j_index03_L/R`）の中点を自動取得します（未検出時は手首ボーン）。`Local Offset` は回転のみ（スケール非依存）で変換して加算されます。
- **第1層ボーン Pin 拘束**:
  - 掴んだボーンとその親チェーンの `Hardness` を `Grab Release Hardness Scale` 倍へ弱め、`Limit Angle` を最大 `175°` へ緩和することで、硬いプリセットでも大きく持ち上げられます。
  - サブステップ・リラクゼーション回数に応じて `Weight` を正規化し、手が遠くへ離れても固定ルートからのチェーン全長（× `1.02`）以内へクランプしてボーン脱臼を防ぎます。
- **第2層頂点つまみ尖り＋干渉除外**:
  - 対象ボーンに対応する溶接グループをバインド空間基準で特定し、平滑化の各パス後にアンカー変位を再固定することで指先がキュッと尖って持ち上がります。
  - つまみ点から半径 `Grab Exclude Push Radius` 以内はパス 1（手コライダー押し込み）を自動除外し、掴んでいる指と布の押し返し干渉を防ぎます。
- **決定論的アンカー（`Pick`）と衣装変更時の安全抑止**:
  - **`Pick` ボタン**を押すと、現在位置から最寄りの裾ポイントを `(TargetGroupId, ChainIndex, DepthRatio, Anchors)` として確定保存するため、Timeline シークや `VideoExport` 再録画でも同じ位置を再現できます。
  - 衣装・アクセ変更が起きた場合はコーデ保存値を壊さずにランタイム抑止フラグ（`RearmRequired`）を立てて自動誤掴みを防ぎます。新衣装で `Pick` を押すか、`Weight = 0` / `Enabled = OFF` を経由すると再アームされます（Studio シーンロード直後の自動再適用は 30 フレームのセトリング保護により誤抑止されません）。

---

## 4. アニメーション連携（Timeline / VNGE Clip）と保存仕様

### 4.1 Timeline 連携（`[O]` ボタンオンデマンド方式）
1. Timeline 導入環境でのみ、対応項目の右端に **`[O]` ボタン** が表示されます。
2. キーフレーム化したい項目の **`[O]`** を押すとボタンがハイライトされ、Timeline の左ペイン（`SPCRSkirt`）に**その 1 項目だけ**が追加候補として現れます（再クリックで解除）。
3. Timeline 側でトラックを追加・キーフレーム登録します。一度追加したトラックは、別の項目の `[O]` を押した後やシーン保存・再読込後も独立して動作します。
4. 補間コールバックは型別（`bool` / `int` / `float` / `Vector3`）のゼロ GC 専用セッターで直接反映されます。
   - **`phys.*` はグループ単位**で適用されます。`[O]` を押した時点で左ペイン `Edit` タブにて選択中のグループ ID がキーに埋め込まれるため、複数グループへ別々の `Wind Force` や `BlendRatio` を送っても互いに上書きしません。
   - 値の読み出しは該当グループの稼働インスタンスがあればランタイム実値を優先し、補間中に遅延 `CustomPhysics` を自動生成しません。
   - `grab.*` はスロット番号（`SlotIndex` 0〜3）で識別されます。

### 4.2 VNGE Clip（VNAnime2 / Clip2）連携（GCT 経由）
VNGE 標準の **Generic Component Tracker (GCT)** を使うことで、VNGE 本体を無改造のまま Clip2 でキーフレーム補間できます。

1. Studio で対象キャラを 1 人選択し、VNGE の **SSS（Scene Save State）** → Trackable 画面で `Add selected`（未登録時）→ 下部の **`Advanced functions`** を ON → **Generic Component Tracker** を開きます。
2. `Search:` に `SpcrSkirtCharaController` と入力し、横のチェックを **`Component` のみ ON（`Data name` は必ず OFF）** にします。
3. `SpcrSkirtCharaController` を展開して追跡したいプロパティ（`Grab0*`〜`Grab3*`〔各 `Enabled` / `Weight` / `Chain` / `Depth` / `Offset`〕、`TimelineWindForce`、`TimelineGravity`、`TimelineBlendRatio`、`TimelineSurfaceDeform*` 等）にチェックを入れ、**`Update`** を押します（一覧に `+GCT` が付与されます）。
4. **VNAnime2（Clip2）** でキャラを追加し、`gct_data` プロパティにキーフレームを登録して再生・補間します（同値書き込みは内部で自動スキップされます）。

### 4.3 保存の優先順位・XML・Studio FK 連携
- **保存優先順位**: **Studio シーン自動保存 ＞ キャラカード／コーデ自動保存**（シーン読込時はシーン側が最優先で復元され、キャラ複製時も設定が引き継がれます）。
- **XML スキーマと手動エクスポート**: 現行設定スキーマは **`SchemaVersion = 13`** です（旧 `SchemaVersion <= 12` の XML は読み込まれません）。ヘッダの **`Export`** / **`Import`** から Windows ネイティブファイルダイアログで 1 キャラ分の設定を XML 保存／読込できます（前回フォルダを記憶）。
- **Studio スカート FK 連携**: Studio の FK でスカート（`BoneGroup.Skirt`）を有効化すると、SPCR 物理・第2層変形・Grab ロックを自動的に一時停止して元のボーンへ戻し、FK を OFF にすると物理を再開します。
