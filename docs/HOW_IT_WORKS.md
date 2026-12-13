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
4. **`m_Exclusions` / `m_notRolls` の尊重**: 検出時に各 `DynamicBone` の `m_Exclusions` を適用してからチェーン数・広がり・トポロジを算出します。`m_notRolls` は「そのボーン自体にはポイントを作らず、子孫を直近の親ポイントへ再ペアレントする」vanilla 互換挙動です（サブツリー丸捨てではありません）。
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
- **初期姿勢復元**: 揺れ途中やアニメーション中に `Rebuild` しても静止長（Rest Length）が歪まないよう、バニラ `DynamicBone` を無効化した直後に `DynamicBone.InitTransforms()` で装着時の正確な初期ローカル姿勢へ戻します（`m_Particles` を保持する DB が 1 つも無い場合のみ `sharedMesh.bindposes` を安全ガード付きでフォールバック使用）。
- **未ウェイト末端トリム（`Auto Trim Unweighted Tail Bones`）**: 衣装メッシュのスキンウェイト（閾値 `>= 0.05`）が乗っていない余剰先端ボーン（ミニスカ下の透明ボーン等）を自動検出し、SPCR の拘束網からカットします。

### 1.7 複数スカートのスロットモード（`Shared` / `Detach`（系統 B は `Custom`）/ `Exclude`）
左ペインの **`Skirt Slots`** カードでは、検出された各衣装・アクセサリスロットに対して以下の動作を選べます。

| モード | 動作と使い分け |
|---|---|
| **`Shared`** | 同じ `cf_j_sk_*` ボーン群を共有するスロット同士を 1 つの SPCR インスタンスとしてまとめて計算します。通常の単一スカートや一体型ドレスに最適。 |
| **`Detach`**（系統 A）/ **`Custom`**（系統 B） | 系統 A では対象スロット専用のクローンボーン階層を自動生成し、`SkinnedMeshRenderer.bones` を差し替えることで**完全に独立した物理インスタンス**として動かします。系統 B ではクローンせず、このスロット専用のプリセット／個別物理のみを適用します。 |
| **`Exclude`** | そのスロットを SPCR 対象から外し、バニラの `DynamicBone` を維持します。系統 A 内に `Exclude` がある場合は、`Shared` 側を自動的に隔離クローンボーンへ退避させて `Exclude` 側へ一切影響が出ないようにします。 |

- **`Custom` の遅延物理生成**: `Custom` に切り替えただけでは `CustomPhysics` は生成されず（`PresetName` 参照のみ）、ユーザーが実際にスライダー／トグル／プリセットを変更した瞬間だけスナップショットが生成・保存されます。大量オプトイン時の XML 肥大を防ぎます。
- **上部アクセ（`Head` / `UpperBody`）の手動オプトイン時**: 頭・首・上胸コライダーが存在しない `BodyMesh` モードではなく `OriginalColliders` を優先使用し、Settle の太もも持ち上げ（unbury）パスも無効化して、前屈時に髪先端が太ももコライダーで跳ね上がる現象を防ぎます。
- **2 層表示**: 既定 `Exclude` の系統 B グループは折りたたみセクション **`Other Accessory / Cloth Groups (N)`** に格納されます。折りたたんでいる間は各行を一切描画しないため、87 枠超のキャラでも UI フレームレートが落ちません。展開時は補助バッジ（`[Head]` / `[Upper]` / `[OpenSheet]` / `[Disabled]`）と共に表示され、1 クリックで `Shared` / `Custom` へオプトインできます。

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

### 2.1 第1層：SPCR ボーン物理（`SPCR/*`）
- **役割**: 大きな揺れ、重力、風、円周ループの張り、太もも・尻・床との粗い衝突、めくれ防止角度制限、およびポーズ急変時の自動整列（`Auto Settle`）を担当します。
- **拘束網**: 縦構造（伸びちぎれ防止）・横構造（裾幅）・曲げ拘束・`Ring Anti-Twist`（`Shear OFF` 時のフラフープねじれ防止）・`Surface Collision`（チェーン間ポリゴン面による脚押し出し）を組み合わせています。
- **マルチスレッドと安全性の両立**: KKS ビルドでは重い物理シミュレーション本体（`JobExecuteSimulation`）を Unity JobSystem のワーカースレッドで並列実行し、KK ビルドでは互換配列＋非 Job 直列パスで安全に実行します。ボーン `Transform` の読み書き 4 箇所は両環境ともメインスレッドで親→子配列順に実行することで、複数コントローラ（`Detach` 併用時等）の競合・ボーン爆発を完全に防いでいます。

### 2.2 コライダー供給（`ColliderBridge`）と手・前腕の二層分離
- **`BodyMesh` モード（推奨・既定）**: バニラ `DynamicBoneCollider` を参照せず、キャラの実体メッシュ（`o_body_a` / `o_body_cf` 等）の頂点分布から太もも・ふくらはぎ・尻・骨盤・腰（およびオプションで上腰・前腕・手）のカプセル／テーパードカプセルを自動フィットします。体型改変（ABMX 等）や `KK_Colliders` / `KKS_Colliders` の有無に左右されにくいのが特徴です。
- **`Original` モード**: キャラの `objBodyBone` 配下にある既存の `DynamicBoneCollider` をそのままプロキシ化して使用します。
- **手・前腕コライダー（`Include Hand/Arm Colliders`）の自動分離**:
  - `Enable Surface Deform` が **ON** のとき、手・前腕コライダーは **第1層 SPCR では自動的に無効化** され、**第2層（片面凹み）専用** として配信されます（第1層が腕でドレス全体をドーム状に膨らませる現象を防ぐため）。
  - `Enable Surface Deform` が **OFF** のときは従来通り第1層 SPCR のボーン衝突として働きます。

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

キャラクターごとに **4 スロット（Slot 0..3）** を持ちます（Phase 1 では Slot 0 = 自キャラ左手、Slot 1 = 自キャラ右手。Slot 2/3 は Phase 2 他キャラ手・Studio アイテム用予約枠）。

- **手ターゲット座標**: 親指先（`cf_j_thumb03_L/R`）と人差し指先（`cf_j_index03_L/R`）の中点を自動取得します（未検出時は `cf_j_hand_L/R`）。`Local Offset` は手の回転のみ（スケール非依存）で変換して加算されます。
- **第1層ボーン Pin 拘束**:
  - 掴んだボーンとその親チェーンの `Hardness` を `Grab Release Hardness Scale` 倍へ弱め、`Limit Angle` を最大 `175°` へ緩和することで、硬いプリセットでも大きく持ち上げられます。
  - サブステップ・リラクゼーション回数に応じて `Weight` を数学的に正規化しているため、`Weight 0.0 → 1.0` が滑らかに効きます。
  - 手がスカート全長より遠くへ離れても、固定ルートからのチェーン全長（× `1.02`）以内へクランプしてボーン脱臼を防ぎます。
- **第2層頂点つまみ尖り＋干渉除外**:
  - 対象ボーンに対応する溶接グループをバインド空間基準で決定論的に特定し、平滑化の各パス後にアンカー変位を再固定することで、指先がキュッと尖り周囲 2〜3 リングがテント状に吊り上がります。
  - つまみ点から半径 `Grab Exclude Push Radius` 以内はパス 1（手コライダー押し込み）を自動除外し、掴んでいる指と布の押し返し喧嘩を防ぎます。
- **決定論的アンカー（`Pick`）と衣装変更時の安全抑止**:
  - **`Pick` ボタン**を押すと、現在位置から最寄りの裾ポイントを `(ChainIndex, DepthRatio, TargetSlotKey)` として保存します。`ChainIndex >= 0` の解決では `TargetSlotKey` が一致するインスタンスを最優先するため、系統 B インスタンスを追加してもシーン再読込で別グループへ誤バインドしません。`Pick` 時のインスタンス選択は**系統 A（体側共用スカート）優先タイブレーク**です。
  - **衣装変更時**: コーデ変更・単品パーツ変更・アクセ変更・リロードのいずれが起きても、コーデ保存値を壊さずにランタイム抑止フラグ（`RearmRequired`）を立てて自動誤掴みを防ぎます。新衣装で `Pick` を押すか、`Weight = 0` / `Enabled = OFF` を経由すると再アームされます（Studio シーンロード直後の自動再適用は 30 フレームのセトリング保護により誤抑止されません）。

---

## 4. アニメーション連携（Timeline / VNGE Clip）と保存仕様

### 4.1 Timeline 連携（`[O]` ボタンオンデマンド方式）
1. Timeline 導入環境でのみ、対応項目の右端に **`[O]` ボタン** が表示されます。
2. キーフレーム化したい項目の **`[O]`** を押すと、ボタンが水色にハイライトされ、Timeline の左ペイン（`SPCRSkirt`）に**その 1 項目だけ**が追加候補として現れます。
3. Timeline 側でトラックを追加・キーフレーム登録します。一度追加したトラックは、別の項目の `[O]` を押した後やシーン保存・再読込後も独立して動作します。
4. 補間コールバックは型別（`bool` / `int` / `float` / `Vector3`）のゼロ GC 専用セッターで直接反映されます（`phys.*` 系は `Shared` スロットのみへ適用され、個別物理スロット（`Detach` / `Custom`）は上書きされません）。

### 4.2 VNGE Clip（VNAnime2 / Clip2）連携（GCT 経由）
VNGE 標準の **Generic Component Tracker (GCT)** を使うことで、VNGE 本体を無改造のまま Clip2 でキーフレーム補間できます。

1. Studio で対象キャラを 1 人選択し、VNGE の **SSS（Scene Save State）** → Trackable 画面で `Add selected`（未登録時）→ 下部の **`Advanced functions`** を ON → **Generic Component Tracker** を開きます。
2. `Search:` に `SpcrSkirtCharaController` と入力し、横のチェックを **`Component` のみ ON（`Data name` は必ず OFF）** にします。
3. `SpcrSkirtCharaController` を展開して追跡したいプロパティ（`Grab0*`, `Grab1*`, `TimelineWindForce`, `TimelineGravity`, `TimelineBlendRatio`, `TimelineSurfaceDeform*` 等）にチェックを入れ、**`Update`** を押します（一覧に `+GCT` が付与されます）。
4. **VNAnime2（Clip2）** でキャラを追加し、`gct_data` プロパティにキーフレームを登録して再生・補間します（同値書き込みは内部で自動スキップされます）。

### 4.3 保存の優先順位と Studio FK 連携
- **保存優先順位**: **Studio シーン自動保存 ＞ キャラカード／コーデ自動保存**（シーン読込時はシーン側が最優先で復元され、キャラ複製時も設定が引き継がれます）。
- **Studio スカート FK 連携**: Studio の FK でスカート（`BoneGroup.Skirt`）を有効化すると、SPCR 物理・第2層変形・Grab ロックを自動的に一時停止して元のボーンへ戻し、FK を OFF にすると物理を再開します。
