# 基本動作解説（How It Works）

本ドキュメントでは、`KK_SPCRSkirt` / `KKS_SPCRSkirt`（プラグイン識別子 `spcr.skirt`）がどの衣装・ボーンをスカートとして認識し、第1層（SPCR ボーン物理）・第2層（Surface Deform）・つまみ上げ（Grab）・アニメーション連携をどのような順序と仕組みで動かしているかを解説します。

---

## 1. 対象オブジェクト・ボーンの選ばれ方

`Enable SPCR Skirt` を ON にする（または衣装変更・`Rebuild` が走る）と、`SkirtDetector` が以下のステップで対象スカートを自動検出します。

### 1.1 スキャン範囲と髪ボーン除外
1. **トップス・ボトムス**: `ChaControl.objClothes[0]`（トップス：`Include Top Clothes` ON 時）および `objClothes[1]`（ボトムス：`Include Bot Clothes` ON 時）配下の `DynamicBone` を収集します。
2. **アクセサリ／拡張衣装**: `Include Accessory Skirts` が ON の場合、`ChaControl` 全体から `MoreAccessories` / `ClothesToAccessories` 等を含む外部 `DynamicBone` も収集します。`ChaControl.objAccessory` は 20 枠固定を仮定せず `.Length` で全枠を走査します。
3. **髪ボーンの自動除外**: 頭・髪ルート配下の `DynamicBone` はスキャン対象から自動的に除外されます。
4. **非アクティブ除外**: `!gameObject.activeInHierarchy`（非表示スロット／無効化階層）の `DynamicBone` は候補から完全に除外されます。

### 1.2 2 系統分離モデル（系統 A / 系統 B）
検出されたスロットは、ボーンの所有形態によって 2 系統に分けて扱われます。

| 系統 | 種別 | 判定 | UI モード表記 | ボーンクローン |
|---|---|---|---|---|
| **系統 A** | `SharedBodySkirt` | 体側共用 `cf_j_sk_*` / `cm_j_sk_*` を参照（`ClothesToAccessories` でアクセ枠へ移した通常スカートも含む） | `Shared` / **`Detach`** / `Exclude` | `Detach` 時、および系統 A 内に `Exclude` がある場合の `Shared` 隔離時に生成 |
| **系統 B** | `IndependentCloth` / `IndependentAccessory` | 衣装／アクセサリ枠配下の独立ボーン群 | `Shared` / **`Custom`** / `Exclude` | **不要**（`Custom` はスロット専用のプリセット／個別物理のみ） |

- 系統 A を最優先で確定し、アタッチ階層フィルタは系統 B にのみ適用します。
- `hasAnyExcludedSlot`（標準スカートの強制クローン隔離判定）は **系統 A のみ** を参照するため、既定 `Exclude` のアクセが 1 つあるだけで標準スカートが隔離経路へ落ちることはありません。
- 系統 A が参照する体側 `sk_*` ボーン上の `DynamicBone` はすべて `SourceDynamicBones` に収集して無効化し、バニラ DB との二重駆動を根絶します（男性 `cm_j_sk_*` / `ClothesToAccessories` 複数同時装着を含む）。

### 1.3 標準スカート（バニラ `cf_j_sk_*` / `cm_j_sk_*`）の検出
- `DynamicBone.m_Root`（または直下の子ボーン）に `cf_d_sk_` / `cf_j_sk_` / `cm_d_sk_` / `cm_j_sk_` を含むものを**標準スカート**として分類します（男性キャラの `cm_` 系にも完全対応）。
- 同時に `SkirtSlotScanner` が各衣装・アクセサリの `SkinnedMeshRenderer` を検査し、**深さ 1 段目以降のスカートボーンに実際のメッシュウェイトが乗っているスロット**だけを「有効なスカートスロット」として登録します。
  - これにより、`cf_j_sk_*` へ `DynamicBone` を持っていても実際にはスカート頂点を持たない下着パーツ等は自動除外されます。
- 複数の衣装パーツ（例：トップスとボトムス）が同じ体ボーン `cf_j_sk_*` を共有している場合、後述のスロットモードに従って統合または分離されます。

### 1.4 系統 B（MOD スカート・独立アクセ）の構造判定と初期状態
`SkirtDetector.BuildCatalog` が全候補を 1 パスで走査し、`SkirtSlotCatalog`（系統 A / 系統 B を別コレクションで保持）を生成します。誤検出防止はすべて**構造判定**で行い、ボーン名ブラックリストには依存しません。

1. **アタッチ領域分類（`RefObjKey` Transform 集合）**: 文字列プレフィックス照合ではなく、`ChaControl.GetReferenceInfo` で取得した実 `Transform` 集合と `ChaAccessoryDefine.CheckPartsOfHead` を用いて `Head` / `UpperBody` / `WaistLowerBody` を判定します（`ClothesToAccessories` の `CTA_` リネームにも耐性）。
2. **スケール正規化 3D 腰近傍判定**: `InverseTransformPoint`（ABMX `lossyScale` の歪み）を使わず、ワールド空間＋体幹基準長 $L = \|\mathbf{p}_{\text{head}} - \mathbf{p}_{\text{waist01}}\|$ で正規化します。前屈姿勢・逆立ち・ABMX 拡縮・キャラ全体拡縮でも判定が破綻しません。ウィンドウは非対称（下方 `-0.90L` 〜 上方 `+0.60L`、水平半径 `0.70L`、3D 距離 `0.95L`）で、頭部に近い候補は既定 `Exclude` です。
3. **トポロジ判別と自動ループ**: 純 2D の `SkirtChainSorter` が 2×2 共分散の固有値から扁平比を算出し、`OpenSheet`（直線・浅い弧・開いたシート）と `Ring`（円周・筒状）を判別します。`Ring` でも最大角度ギャップが `1.6 × 360° / 本数` を超える（260° 弧・60° スリット等）場合は閉じません。非ループ時は `RingAntiTwist` も無効化されます。
4. **`m_Exclusions` / `m_notRolls` の尊重**: 検出時に各 `DynamicBone` の `m_Exclusions` を適用してからチェーン数・広がり・トポロジを算出します。`m_notRolls` は「中間にある無ウェイトボーンのみポイントを作らず子孫を直近の親ポイントへ再ペアレントする」vanilla 互換挙動です（実ウェイト付きボーン・末端連続 `m_notRolls`・手動 `Max Depth` 指定範囲ではスキップせず、ロングスカートの裾打ち切りを防ぎます）。
5. **一意 `SlotKey`**: `Mod:Cloth:<slotIndex>:<relativePath>` / `Mod:Acc:<slotIndex>:<relativePath>`。表示名は末尾ノード名＋チェーン数（例：`Top / dress (12ch)`、`Acc #36 / n_j_ribon_00 (4ch)`）。

**初期状態（`DefaultMode`）判定テーブル** — ユーザーが `SlotOverrides` に明示設定していれば常にユーザー優先。

| # | 条件 | `DefaultMode` | `DiagnosticReason` |
|---|---|---|---|
| 1 | `Enable Mod Skirt Heuristic` が OFF | `Exclude` | `ModHeuristicDisabled` |
| 2 | 元から `db.enabled == false`（自管理休止を除く） | `Exclude` | `DisabledDB(noShake/DBDE)` |
| 3 | `AttachRegion` が `Head` / `UpperBody` | **`Exclude`** | `Attach(Head)` / `Attach(UpperBody)` |
| 4 | チェーン数 `< MOD Min Radial Chains` | `Exclude` | `BelowMinChains(n<min)` |
| 5 | 系統 B-1（衣装）かつ広がりあり | **`Shared`** | `ClothModDefault` |
| 6 | 系統 B-2（アクセ）で腰近傍 3D 幾何判定に失敗 | **`Exclude`** | `FarFromWaist(...)` |
| 7 | 系統 B-2 かつ広がりあり | **`Shared`** | `WaistAccessorySkirt` |

### 1.5 軸非依存の周回ソートと自動ループ判定
- 各チェーンの根元→子ボーン方向の平均軸から投影平面を自動算出するため、親ボーンが Y-up でない MOD 衣装（Z-up や傾いた `dress` ボーン等）でも正しく円周順（`0°..360°`）に並べ替えます。
- チェーン本数が 4 本以上かつ扁平比が `0.25` 以上で、最大角度ギャップが `1.6 × 360° / 本数` 未満かつ `110°` 未満の場合のみ、自動的に全周ループ（`AutoIsLoop = true`）と判定し、先頭と末尾のチェーンを横拘束で閉じます（`Loop Mode` で `Loop` / `Open` を手動強制することも可能）。

### 1.6 初期姿勢の復元と未ウェイト末端ボーンの自動トリム
- **初期姿勢復元**: 揺れ途中やアニメーション中に `Rebuild` しても静止長（Rest Length）が歪まないよう、バニラ `DynamicBone` を無効化した直後に `DynamicBone.InitTransforms()` で装着時の正確な初期ローカル姿勢へ戻します（`m_Particles` 外の元 `m_notRolls` ボーンもキャラ単位の初期ポーズキャッシュ＋`Teardown()` 時の可動ボーン復元で保護し、`m_Particles` を保持する DB が 1 つも無い場合のみ `sharedMesh.bindposes` を安全ガード付きでフォールバック使用）。
- **未ウェイト末端トリム（`Auto Trim Unweighted Tail Bones`）**: 衣装メッシュの読み取り可能なスキンウェイト（閾値 `>= 0.05`）から最深ウェイト深度を調べ、回転に必要な `+1` 終端ポイントより先の余剰先端ボーン（ミニスカ下の透明ボーン等）を SPCR の拘束網から自動カットします。`SharedBodySkirt` や全周ループ（`Ring`）ではグループ内の最深ウェイトへ全チェーンを揃えて横拘束・面衝突の段差を防ぎます。

### 1.7 複数スカートの物理グループ管理（スキーマ v13）

スキーマ v13 で旧 3 択モード（`Shared` / `Detach` / `Exclude`）は廃止され、**ユーザー管理の物理グループ**へ一本化されました。
左ペインの **`Skirt Slots`** カードで各スロットをグループへ割り当てます。

| 状態 | 動作と使い分け |
|---|---|
| **グループ所属** | 同じグループに属する全スロットが **1 つの物理・Grab・コライダー単位** として扱われます。スロット自身のスキンはグループ内で共有されるため、二重スカートも 1 グループにまとめれば同時に掴めます。 |
| **未所属（OFF）** | グループ ID が空のスロットは SPCR の対象外となり、バニラの `DynamicBone` がそのまま維持されます。既定で OFF の系統 B スロットは折りたたみ欄へ格納されます。 |

- **既定グループ `skirt`**: 最初から存在し削除できません。系統 A（体側 `cf_j_sk_*` 共有）のスロットはここへ自動所属します。
- **グループ単位の設定**: 表示名 / プリセット名 / `Allow Grab` / `Surface Deform (L2)` / `Hand-Arm Outer Push` /
  `Movable Limit Radius` / `Execution Order` / **23 部位 Collider マスク** をグループごとに保持します。
- **クローン分離の自動判定**: 系統 A の全スロットが同一グループに属し、かつ未所属（OFF）が 1 つも無い場合のみ
  体側 `sk_*` を直接 1 つの共有インスタンスとして駆動します。それ以外（グループ混在・未所属あり）は
  グループごとにクローン分離（`DetachedSlotHandle.CreateCombined`）して相互保護します。
- **`CustomPhysics` の遅延生成**: グループに `PresetName` を設定しただけでは `CustomPhysics` は生成されず、
  ユーザーが実際にスライダー／トグル／プリセットを変更した瞬間だけスナップショットが生成・保存されます。
  大量オプトイン時の XML 肥大を防ぎます。
- **1 本鎖アクセサリ**: `ChainCount == 1` のスロットもカタログへ登録されますが、既定 OFF
  （`DefaultExclude = true` / `DiagnosticReason = "SingleChain"`）です。`Single-Chain Accessories (M)`
  サブ折りたたみから明示的にグループへ登録した場合のみ動作します。1 本鎖では横拘束・`RingAntiTwist`・
  `SurfaceFace`・`_IsLoopRootPoints` がすべて強制 OFF になります。
- **2 層表示**: 既定 OFF の系統 B グループは折りたたみセクション
  **`Other Accessory / Cloth Groups (N)`** と **`Single-Chain Accessories (M)`** に分けて格納されます。
  折りたたんでいる間は各行を一切描画しないため、87 枠超のキャラでも UI フレームレートが落ちません。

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
- **役割**: 大きな揺れ、重力、風、円周ループの張り、太もも・尻・床との粗い衝突、めくれ防止角度制限、およびポーズ急変時の自動整列（`Auto Settle`）を担当します。
- **拘束網**: 縦構造（伸びちぎれ防止）・横構造（裾幅）・曲げ拘束・`Ring Anti-Twist`（`Shear OFF` 時のフラフープねじれ防止）・`Surface Collision`（チェーン間ポリゴン面による脚押し出し）を組み合わせています。
- **`Movable Limit Radius`**: グループ単位で `0.01〜0.50 m` を指定すると、各物理点が元アニメ姿勢
  （`PointRW.Position_CurrentTransform`）からその半径以内に拘束されます。`OFF`（既定）では無効です。
  旧実装のような `@MovableLimitTarget` ダミー GameObject は生成しません（ゼロ GO 方式）。
- **マルチスレッドと安全性の両立**: KKS ビルドでは重い物理シミュレーション本体（`JobExecuteSimulation`）を Unity JobSystem のワーカースレッドで並列実行し、KK ビルドでは互換配列＋非 Job 直列パスで安全に実行します。ボーン `Transform` の読み書き 4 箇所は両環境ともメインスレッドで親→子配列順に実行することで、複数コントローラ（グループ併用時等）の競合・ボーン爆発を完全に防いでいます。

### 2.2 コライダー供給（`ColliderBridge` / `CharacterColliderPool`）とグループ別 `Enabled` 制御
- **共有コライダープール（既定・唯一の経路）**: キャラ単位で最大 **23 部位**（`Head` / `Neck` / `Chest` /
  `BustL/R` / `UpperWaist` / `Waist` / `Pelvis` / `ButtL/R` / `ShoulderL/R` / `UpperArmL/R` /
  `ForearmL/R` / `HandL/R` / `ThighL/R` / `CalfL/R` / `Floor`）のコライダープロキシを
  **固定インデックス順**で生成します（`CharacterColliderPool`）。
  - 生成された全プロキシは例外なく **全インスタンスの `Controller._ColliderTbl` へ同一順序で登録**されます。
    `SPCRJointDynamicsJob` は初期化時に固定長配列を捕捉するため、グループごとに配列長を変えることはできません。
  - 形状はキャラの実体メッシュ（`o_body_a` / `o_body_cf` 等）の頂点分布から自動フィットします。
    体型改変（ABMX 等）や `KK_Colliders` / `KKS_Colliders` の有無に左右されにくいのが特徴です。
  - `Colliders` タブの **`Refit Body & Head Colliders`** で手動再フィットできます
    （`Auto Track Parent Bone Edits` 有効時は体型変化を自動検知して再フィットします）。
- **グループ別の有効・無効**: 各グループの `ColliderMask & ~colliders.DisabledParts` で判定し、
  **共有プロキシの `enabled` は書き換えません**。判定結果は `Controller.UpdateColliderRuntimeParams()` 経由で
  ジョブ側の `_ColliderGroupEnabled` チャネルへ配布されるため、複数グループが同じプロキシを共有していても
  グループごとに独立した有効・無効を保てます。
- **`BodyColliderPartMask`（部位ビット集合）**: 部位判定の唯一の真実です。名前文字列による判定は禁止。
- **`OuterPusher`（手・前腕の片面押し込み）**: `BodyColliderPartMask.OuterPusherParts`
  ＝ **`ForearmL` / `ForearmR` / `HandL` / `HandR` のみ**。`UpperArm` は明示的に除外されます。
  - グループで `Hand-Arm Outer Push` が **ON** かつ `Surface Deform (L2)` が有効なとき、
    手・前腕コライダーは **第1層 SPCR では無効化**され、**第2層（片面凹み）専用** として配信されます
    （第1層が腕でドレス全体をドーム状に膨らませる現象を防ぐため）。
  - `Surface Deform (L2)` が無効なときは従来通り第1層 SPCR のボーン衝突として働きます。
- **既知の割り切り（重要）**: 旧 `OriginalColliders` 経路（キャラの `objBodyBone` 配下にある既存
  `DynamicBoneCollider` をプロキシ化するモード）は **完全に廃止**しました。MOD 衣装やアクセサリが付ける
  `DynamicBoneCollider` は第1層では使用されません。これらは第2層 `SkirtSurfaceDeformManager` が
  シーンコライダーとして参照する経路のみ残ります。バニラ `DynamicBoneCollider` 自体は破棄しないため、
  他プラグインへの影響はありません。
- **床**: 半径 100 m の球を `Floor` 部位として 1 つだけ保持します（第2層の対象外）。

### 2.3 第2層：Surface Deform（`Deform/*`）
`Enable Surface Deform (Layer 2)` を ON にすると、第1層で確定したボーン姿勢に対して頂点単位の補正を行います。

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

---

## 3. スカートつまみ上げ（Skirt Grab）の仕組み

キャラクターごとに **4 スロット（Slot 0..3）** を持ちます。Slot 0 = 自キャラ左手、Slot 1 = 自キャラ右手、Slot 2/3 = 他キャラ手・Studio アイテム/FK ボーンにも対応（Phase 2、Studio 専用。Maker では Self 左右手のみ選択可）。

- **外部ターゲットとピッカー（Phase 2）**: 各スロットの Target Type を Other Chara Left/Right Hand または Studio Item/Folder/FK にすると、インラインの Partner ドロップダウン、または `[Pick Object]` 待機中の 3D/Workspace クリックで相手を指定できます。他キャラ手は男女ボーン（`cf_j_*` / `cm_j_*` / 簡易 `a_n_*`）を自動解決し、自分自身の手は外部経路では掴みません。相手キャラを非表示にすると掴みが一時解放され再表示で自動復帰、Studio アイテム/FK は目アイコン OFF でも追従し、FK ボーンを掴んだ場合はルート Transform からの相対パス（`TargetSubPath`）を保持します。対象オブジェクトの削除やシーン Load/Import/複製では Studio の `dicKey` を安全にリマップ／クリアし、カード・コーデ・XML 単体読込時の孤立した外部 ID は `-1` へサニタイズされます。Pick 成立直後に SPCR ウィンドウの編集対象が相手キャラへ乗り換わることもロックとスティッキーで防ぎます。

- **グループ単位の Grab 可否（`AllowGrab`）**: 掴めるのは `AllowGrab == true` のグループに属するインスタンスだけです。
  既定グループ `skirt` は既定で `AllowGrab = false` のため、Grab を使うにはグループ設定で明示的に有効化します。
- **`Target Group` セレクタ**: `Grab` タブの各スロットで `Auto` / 各 `AllowGrab` グループを選べます。
  - `Auto`（既定）は掴んだ瞬間に**最寄りの `AllowGrab` グループを 1 つだけ**解決し、
    `_grabResolvedGroupId[slot]` へランタイム volatile として保持します（設定 XML へは書き戻しません）。
    これにより複数の `AllowGrab` グループが同時に掴まれてしまうことを防ぎます。
  - 現在バインド中のインスタンス数はスロット見出しの下に表示されます。
- **グループ内の同時 Grab**: 1 回の Grab で、対象グループに属する **全インスタンス** が同時に掴まれます
  （別ボーン構造を持つ二重スカートも 1 グループにまとめれば同時に持ち上がります）。
  解決したポイントはインスタンスごとに `SetGrabAutoLock()` で個別に保持されます。
- **手ターゲット座標**: 親指先（`cf_j_thumb03_L/R`）と人差し指先（`cf_j_index03_L/R`）の中点を自動取得します（未検出時は `cf_j_hand_L/R`）。`Local Offset` は手の回転のみ（スケール非依存）で変換して加算されます。
- **第1層ボーン Pin 拘束**:
  - 掴んだボーンとその親チェーンの `Hardness` を `Grab Release Hardness Scale` 倍へ弱め、`Limit Angle` を最大 `175°` へ緩和することで、硬いプリセットでも大きく持ち上げられます。
  - サブステップ・リラクゼーション回数に応じて `Weight` を数学的に正規化しているため、`Weight 0.0 → 1.0` が滑らかに効きます。
  - 手がスカート全長より遠くへ離れても、固定ルートからのチェーン全長（× `1.02`）以内へクランプしてボーン脱臼を防ぎます。
- **第2層頂点つまみ尖り＋干渉除外**:
  - 対象ボーンに対応する溶接グループをバインド空間基準で決定論的に特定し、平滑化の各パス後にアンカー変位を再固定することで、指先がキュッと尖り周囲 2〜3 リングがテント状に吊り上がります。
  - つまみ点から半径 `Grab Exclude Push Radius` 以内はパス 1（手コライダー押し込み）を自動除外し、掴んでいる指と布の押し返し喧嘩を防ぎます。
- **決定論的アンカー（`Pick`）と衣装変更時の安全抑止**:
  - **`Pick` ボタン**を押すと、現在位置から最寄りの裾ポイントを
    `(TargetGroupId, ChainIndex, DepthRatio, PickChainIndex, PickDepthRatio, Anchors)` として保存します。
    各インスタンスのアンカーはスロットキーで紐付くため、グループへインスタンスを追加しても
    シーン再読込で別グループへ誤バインドしません。
  - **グループ内トポロジ写像**: グループ内でチェーン数が異なるインスタンス（8 本リングと 12 本リング等）へは、
    `SkirtGrabMath.MapChainAcrossTopology()` が初期角度に基づいて対応チェーンを写像します。
    写像元は **現在の設定値 `ChainIndex`** を使うため、UI で基準値を変えても追従します。
  - **衣装変更時**: コーデ変更・単品パーツ変更・アクセ変更・リロードのいずれが起きても、コーデ保存値を壊さずにランタイム抑止フラグ（`RearmRequired`）を立てて自動誤掴みを防ぎます。新衣装で `Pick` を押すか、`Weight = 0` / `Enabled = OFF` を経由すると再アームされます（Studio シーンロード直後の自動再適用は 30 フレームのセトリング保護により誤抑止されません）。
  - **一括リセット**: `ResetGrabLocks()` が全スロット・全インスタンスの Auto ロック、
    `Controller.SetGrabPin()`、第 2 層デフォーマの Grab 入力を一括クリアします。

---

## 4. アニメーション連携（Timeline / VNGE Clip）と保存仕様

### 4.1 Timeline 連携（`[O]` ボタンオンデマンド方式）
1. Timeline 導入環境でのみ、対応項目の右端に **`[O]` ボタン** が表示されます。
2. キーフレーム化したい項目の **`[O]`** を押すと、ボタンが水色にハイライトされ、Timeline の左ペイン（`SPCRSkirt`）に**その 1 項目だけ**が追加候補として現れます。
   再度クリックするとハイライトが解除されます。
3. Timeline 側でトラックを追加・キーフレーム登録します。一度追加したトラックは、別の項目の `[O]` を押した後やシーン保存・再読込後も独立して動作します。
4. 補間コールバックは型別（`bool` / `int` / `float` / `Vector3`）のゼロ GC 専用セッターで直接反映されます。
   - **`phys.*` はグループ単位**で適用されます。`[O]` を押した時点で選択中だったスロットのグループ ID が
     キーに埋め込まれ（グループ未選択時は既定グループ `skirt`）、そのグループに属するインスタンスだけが更新されます。
     複数グループへ別々の `Wind Force` を送っても互いに上書きしません。
   - 値の読み出しは、該当グループの稼働インスタンスがあれば**ランタイム実値を優先**します
     （`CustomPhysics` は生成されません）。
   - `grab.*` は従来どおりスロット番号（`SlotIndex`）で識別されます。

### 4.2 VNGE Clip（VNAnime2 / Clip2）連携（GCT 経由）
VNGE 標準の **Generic Component Tracker (GCT)** を使うことで、VNGE 本体を無改造のまま Clip2 でキーフレーム補間できます。

1. Studio で対象キャラを 1 人選択し、VNGE の **SSS（Scene Save State）** → Trackable 画面で `Add selected`（未登録時）→ 下部の **`Advanced functions`** を ON → **Generic Component Tracker** を開きます。
2. `Search:` に `SpcrSkirtCharaController` と入力し、横のチェックを **`Component` のみ ON（`Data name` は必ず OFF）** にします。
3. `SpcrSkirtCharaController` を展開して追跡したいプロパティ（`Grab0*`〜`Grab3*`（Phase 2 で Slot 2/3 の `Grab2*`/`Grab3*` 計 10 プロパティを追加）、`TimelineWindForce`, `TimelineGravity`, `TimelineBlendRatio`, `TimelineSurfaceDeform*` 等）にチェックを入れ、**`Update`** を押します（一覧に `+GCT` が付与されます）。
4. **VNAnime2（Clip2）** でキャラを追加し、`gct_data` プロパティにキーフレームを登録して再生・補間します（同値書き込みは内部で自動スキップされます）。

### 4.3 保存の優先順位と Studio FK 連携
- **保存優先順位**: **Studio シーン自動保存 ＞ キャラカード／コーデ自動保存**（シーン読込時はシーン側が最優先で復元され、キャラ複製時も設定が引き継がれます）。
- **Studio スカート FK 連携**: Studio の FK でスカート（`BoneGroup.Skirt`）を有効化すると、SPCR 物理・第2層変形・Grab ロックを自動的に一時停止して元のボーンへ戻し、FK を OFF にすると物理を再開します。
