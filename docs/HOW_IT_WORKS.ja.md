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

### 1.7 物理グループ管理（スキーマ v14）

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
[Timeline InterpolateBefore]      … キーフレーム補間値をゼロGCで記録（反映は 1. の先頭）
[VNGE GCT SetValue]               … Clip2 の補間値を公開プロパティ経由で反映
[Order -100]  SpcrSkirtEarlyRunner.Update()            … ボーン初期姿勢リセット
[Order 20000] SpcrSkirtPipelineRunner.LateUpdate()       … 単一オーケストレータ（直列実行）
                ├─ 1. SpcrSkirtCharaController           … 親ボーン追従・コライダー同期・Grab 目標解決
                ├─ 2. SPCRJointDynamicsJobManager        … 【第1層】SPCR ボーン物理計算＆ボーン Transform 反映
                └─ 3. SkirtSurfaceDeformManager          … 【第2層】確定ボーン姿勢からの頂点補正＆逆スキニング
[Order 21000] StudioSoftBody.SBPlugin.LateUpdate()       … 外部プラグイン（動的競合監視対象）
```

> `Execution Order` を `AfterDefault` にしたグループは、上記の既定順序の後に実行されます。

### 2.1 第1層：XPBD ベース SPCR ボーン物理（`SPCR/*`）
- **役割**: 大きな揺れ、重力、風、円周ループの張り、体・脚・床との粗い衝突、めくれ防止角度制限、およびポーズ急変時の自動整列（`Auto Settle`）を担当します。
- **XPBD 拘束網**: v0.2.0 で従来のソルバーを **XPBD（Extended Position Based Dynamics）** へ刷新し、布の硬さが時間刻みや反復回数に左右されにくくなりました。
  - **種別ごとに独立した硬さ**: `Vertical Stiffness`、`Horizontal Tension` / `Horizontal Compression`（伸びと潰れを別々に調整）、`Shear Stiffness`、`Bending Vertical` / `Bending Horizontal` を個別に指定できます。拘束は種別ごとの連続ブロックに並べて保持します。
  - **累積乗数の差分適用**: 各拘束はサブステップ内で補正の乗数を累積し、反復ごとにその差分だけを適用します。反復を増やしても硬さが際限なく積み上がりません。
  - **`Horizontal Slack`（`HorizontalSlackCurve`）**: 張力が働き始めるまでに裾が広がれる遊びです。横構造のみに効き、シアーや曲げには影響しません。
  - **エッジ衝突**: 縦・横・シアーの 3 種を、硬さの設定とは独立して個別に ON/OFF できます。
  - `Ring Anti-Twist` と `Surface Collision` は、これらの拘束と併用されます。
- **プリセット**: 内蔵 4 プリセットは、新しいパラメータに合わせて調整し直しています（[内蔵プリセット 4 種の比較](PARAMETERS_REFERENCE.ja.md#9-内蔵プリセット-4-種の比較) を参照）。
- **ジッター抑制**: 接触・角度制限・可動域制限による補正変位を、独立した 3 段階で速度の再構成から取り除き、座り／しゃがみ／逆立ち姿勢でのプルプル振動を抑えます。
- **フレーム時間収支と姿勢急変の観測基準**:
  - 累積時間が `MaxLoopCount × SubSteps` の固定回数を超える低 FPS 時（3 人・20〜35 FPS 等）は、計算回数を増やして悪循環させるのではなく、回数を上限に保ったままサブステップ幅を `min(1.5 × fixedStep, 0.025 s)` まで広げて時間を消化します。それでも超過した分は固定幅の整数倍だけ `StepCap` 損失に計上し、1 回未満の端数は次回へ持ち越します。録画用の `Exact Capture`（`Time.captureFramerate > 0`）は専用分岐で扱い、切替時の端数破棄は `ModeSwitchDiscard` として分離します。
  - 高 FPS のゼロステップフレーム（正の入力はあるが固定 1 回分に満たない状態）でも、`Warp` と `Auto Settle` の判定を通します。観測基準は初期化・リセット・整定・実積分完了でのみ更新される独立基準を使うため、複数フレームにまたがる急変も取りこぼさず、`Refit Colliders` の形状変更は誤検知しません。テーパーカプセルは有向角（180° 折り返しなし）、中心移動は `Pose Snap Root Distance > 0` のときに検査します。
  - ユーザーによる明示停止（`_IsPaused`）中は残り時間・フェード・遅延・`Warp`・Timeline `Stop` をすべて保持し、`Time.timeScale == 0` 等の時計停止のみの場合は通常積分を止めつつ明示 `Stop` だけを実行します。遅延および即時の `ResetPhysics` は共通の完了経路で残り時間と `Warp` を失効させ、`SettleGeneration` を進めて同フレームの重複実行・反映を抑止します。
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
  - 第2層が無効なとき、またはグループ内に稼働可能な第2層メッシュが無いときは、通常通り第1層 SPCR のボーン衝突として働きます（5.2 を参照）。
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
4. **裏地ペア追従・破損 SMR 事前検証・他キャラ独立供給・軽量化（`P-3a` / `P-3b`）**:
   - 距離 `0.1〜2.5mm` かつ逆法線の非接続メッシュ層（裏地）を自動ペアリングし、外層変位へ元ギャップ保持で追従させます。
   - 初期化前に全頂点のウェイト・ボーン参照・`bindposes`・三角形添字の有限性と整合性を検証し、問題のある `SkinnedMeshRenderer`（SMR）だけを安全にスキップします。主な理由は、非可読メッシュ、`negative-weight`（負ウェイト）、`non-finite-weight`、`invalid-positive-bone-index`（不正ボーン添字）、`null-positive-bone`、`zero-or-tiny-weight-sum` です。他のメッシュと第1層は動作を続け、スキップしたメッシュ名と理由をログと診断へ出力します。混合ウェイト境界は全正重み骨の保守的 AABB 展開で候補漏れを防ぎます。
   - シーン内の他キャラの腕・手・太もも・ふくらはぎは独立した供給レジストリで管理され、相手キャラが L2 OFF やスカート FK 中でも共有コライダープール（SPCR OFF 時はバニラ `DynamicBoneCollider`）経由で重複なく反応します。Studio アイテムの `DynamicBoneCollider` にも対応します。
  - **第1層との時計同期**: 第1層 Controller に所有される第2層デフォーマは、第1層が実際に積分した秒数をそのまま受け取ります（`0.001〜0.05 s` での再クランプや `1/captureFramerate` による上書きはしません）。`0 s` フレームでは残留変位の指数減衰のみが停止し、接触投影・Grab つまみ更新・平滑化・表示更新は継続します。当フレーム・当世代の有効値が欠けている場合は `0 s` で保留し、`L1ClockMissing` を加算します。
   - 静止時は `Settle Skip` / `Rest Mode` により GPU アップロードを 0 回へ抑止し、表面コライダーの構築も可能な範囲で省略・共有します（`P-3a` / `P-3b`、[2.5](#25-軽量化と診断ダンプの見方) を参照）。高ポリゴン衣装（アクティブグループ `>= 1024`）は常駐ワーカースレッドで並列計算します。

### 2.4 ウェイトクリーンアップ（`Weight Cleanup`・グループ別オプトイン）
MOD 衣装によっては、自動ウェイト付けの漏れにより太もも〜裾の可動スカート頂点へ素体ボーン（`cf_s_waist02` 等）のウェイトが広く混在していることがあります。この場合、第1層 SPCR のボーン拘束ラインは膝の外側を正しく避けていても、スキニングの加重平均によって布表面だけが内側へ引き戻され貫通が発生します。

- **非破壊クローンによる GPU スキニング維持**: `Settings` タブの `Physics Groups` でグループ単位に ON にすると、SMR 単位のリース（`SkirtMeshCloneLease`）経由で一時クローンメッシュ（`HideFlags.DontSave`）を生成し、素体ボーン（`ChaControl.objBodyBone` 配下かつ他グループ未所属）の混在ウェイトのみを減衰して 4 スロット合計 `1.0` に再正規化します。適用後は Unity 標準の GPU スキニングでそのまま動作するため、**毎フレームの追加負荷は 0 ms** です。
- **既定強度**: `Weight Cleanup` は既定 OFF で、ON にしたときの強度は `0.85` です（`0.05〜1.00` で調整可能）。
- **ウエスト保護と深度別カーブ**: Depth 0（固定ルート）・他グループの揺れボーン・非素体ボーンは厳密に保護します。可動部には `SmoothStep(0.05, 0.35, wMov_g)` と深度別累乗カーブ（`Depth 0: 0` / `Depth 1: s^2.5` / `Depth 2: s^1.5` / `Depth >= 3: s`）を掛け、低〜中強度では腰の体型追従を保ちつつ、`0.85〜1.00` で太もも〜膝上の引き戻しを完全に解消できます。
- **シーム裂け防止と安全共存**: 同一バインド座標の溶接グループ（`1e-5 m` 量子化）へ共通の減衰係数を適用しつつ各頂点のボーン構成を維持するため、UV シーム裂けや表裏ゼロ厚み裏地の反転を防ぎます。`StudioSoftBody` 管理メッシュや可動スカートウェイトの無い SMR は自動スキップし、OFF／着替え／終了時に元メッシュへ復元します。
- **事前検証**: クローンを作る前に、SMR ごとに読み取り可否、`bones` / `bindposes` の整合、頂点・法線の有限性、ウェイトとボーン添字の正当性を確認します。補正後のウェイトも適用直前に再検査します。不合格の SMR は元メッシュのままスキップし、グループ内の残りは処理を続けます。

### 2.5 軽量化と診断ダンプの見方

4 つの軽量化はいずれも既定 ON で、物理設定の値は変わりません。`Debug & Info` ウィンドウ、または BepInEx の F1 メニュー（ConfigurationManager）の `Debug` カテゴリから個別に切り替えられます。

| トグル | 対象 | 内容 |
|---|---|---|
| **`Skip Initial Broadphase (P-2a)`** | 第1層 | 同じステップ内で後から計算し直される、重複した初回のコライダー範囲判定を省略します。 |
| **`Compact Active Colliders (P-2b)`** | 第1層 | 有効なコライダーだけを先に詰めて並べ、衝突ループで無効なものを走査しないようにします。 |
| **`Skip Unused Surface Build (P-3a)`** | 第2層 | 稼働可能な第2層メッシュが無いグループで、表面コライダーの構築と複写を省略します。第1層のコライダーや他キャラへ供給する四肢には影響しません。 |
| **`Share Surface Collider Cache (P-3b)`** | 第2層 | 同じキャラ内で実効コライダー設定が一致するグループが、1 フレームにつき 1 回の構築結果を共有します。共有枠はキャラごとに 4 つで、溢れた組み合わせは私有バッファで処理するため結果は変わりません。 |

**記録手順**

1. BepInEx の F1 メニューの `Debug` カテゴリで **`Record L1 Diagnostics`**（既定 OFF）を ON にします。名前は L1 ですが、この 1 つのトグルで第1層と第2層の両方を記録します。
2. 構築時にスキップされたメッシュを `SkippedSmrs` に数えたい場合は、**`Rebuild`** を押します。
3. 30 秒の予熱が終わるまで再生し、続けて計測したい時間だけ再生します。
4. `Debug & Info` ウィンドウの **`Dump Skirt & Collider Info to Log`** を押します。

記録中に 4 つの軽量化トグルのいずれかを切り替えると、それまでの標本を破棄して予熱からやり直します。

**第2層ダンプの読み方**

| 項目 | 意味 |
|---|---|
| `opt=` / `opt_l2=` | 軽量化の状態を 2 桁で表します。順に `P-2a` `P-2b`、`P-3a` `P-3b` です（`11` = 両方 ON）。 |
| `window=` | `WARMUP`: 予熱中のため、まだ値を使わないでください。`FULL`: 予熱後の全フレームを含みます。`OVERFLOW`: 8,192 フレームを超えて古い標本が上書きされ、分位点は直近 8,192 フレーム分（60 fps で約 136 秒）だけを表します。 |
| `P50` / `P95` / `P99` | 50% / 95% / 99% のフレームが収まる 1 フレームあたりの処理時間 (ms)。`P50` は普段の負荷、`P95`・`P99` は瞬間的な重さの目安です。 |
| `CharaColliderSync` | 全キャラのコライダー同期時間。第1層への配布（`L1DistributeMs`）・表面構築（`SurfaceBuildMs`）・複写（`SurfaceCopyMs`）を含みます。 |
| `Manager` | 第2層の変形管理の処理時間。Studio コライダーの走査、他キャラの四肢、変形本体（`DeformerStepMs`）などを含みます。 |
| `L2Total` | 同じフレームの `CharaColliderSync` + `Manager`。内訳行は含まれているため、重ねて足さないでください。 |
| `WorkUploads` / `OriginalUploads` | 変形後の形状を転送した回数 / 元の形状へ戻すために転送した回数。 |
| `SettleSkips` / `RestSkips` | 形状が落ち着いたため / 接触が無いために転送を省略した回数。 |
| `ActiveGroupsSum` / `CandidateGroupsSum` / `CulledClustersSum` | 処理した溶接グループ、接触候補、範囲判定で除外したクラスタの累計。 |
| `SkippedSmrs` | 記録 ON 中の構築でスキップしたメッシュ数。名前と理由は、記録 OFF でも `[skipped]` 行に出力されます。 |
| `SurfaceBuildCount` / `SurfaceCopyCount` | 表面コライダーを構築した回数 / 複写した回数。 |
| `SharedCacheHits` / `SharedCacheOverflows` | `P-3b` で構築結果を再利用した回数 / 4 枠が埋まり私有バッファを使った回数。 |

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
- **第1層ボーン Pin 拘束（XPBD 水平伝播＋可行目標）**:
  - 掴んだボーンとその親チェーンの `Hardness` を `Grab Release Hardness Scale` 倍へ弱め、`Limit Angle` を最大 `175°` へ緩和することで、硬いプリセットでも大きく持ち上げられます。
  - 横方向の隣接グラフ（CSR）に沿って、左右 `Grab Spread Hops` 本（既定 `2`）までの隣接チェーンと各チェーンの上下方向へ掴みの影響を伝え、周囲の布もまとめて持ち上げます。
  - サブステップ・リラクゼーション回数に応じて `Weight` を正規化し、ピンの目標をチェーンが実際に届く位置へ補正します。上限は固定ルートからの静止長 × `Grab Max Reach Scale`（既定 `1.05`）、下限は骨長から決まる最短距離です。これによりボーン脱臼や速度の蓄積を防ぎます。
  - つまみを急に離したときは、残った伸びを段階的に縮め、その補正を速度へ混ぜないことで布が跳ねるのを抑えます。
  - 補正後の目標は同じフレームで第2層へ渡されるため、ボーンの持ち上げと頂点のつまみが同じ位置を狙います。
- **第2層頂点つまみ尖り＋干渉除外**:
  - 対象ボーンに対応する溶接グループをバインド空間基準で特定し、平滑化の各パス後にアンカー変位を再固定することで指先がキュッと尖って持ち上がります。
  - つまみ点から半径 `Grab Exclude Push Radius` 以内はパス 1（手コライダー押し込み）を自動除外し、掴んでいる指と布の押し返し干渉を防ぎます。
- **決定論的アンカー（`Pick`）・布長ヒント・衣装変更時の安全抑止**:
  - **`Pick` ボタン**を押すと、現在位置から最寄りの裾ポイントを `(TargetGroupId, ChainIndex, PickOriginSlotKey, DepthRatio, Anchors)` として腰ローカル基準で確定保存するため、Timeline シークや `VideoExport` 再録画、チェーン本数変化や左右反転衣装でも同じ方向を再現できます。
  - `Pick` 確定時に 1 回だけ（`LateUpdate` 負荷 0・自動強制クランプなし）、有効な構造辺の長さから同一グループ内の他アクティブ枠との最短布長を計算し、同一点競合または `5 mm` 超の不足がある場合は 0 始まり表記（例：`Grab 0`）で目安と代替鎖候補（全対象実体で有効な候補がある場合）を `Grab` ウィンドウに表示します。`Grab Max Reach Scale` や枠設定の変更・再構築でキャッシュヒントは失効します。
  - Pick 失敗理由は「分岐鎖で代表鎖番号へ逆引きできない」「無効点・構築範囲外」「実際の鎖番号が 64 以上」の 3 種に分離表示します。
  - 衣装・アクセ変更が起きた場合はコーデ保存値を壊さずにランタイム抑止フラグ（`RearmRequired`）を立てて自動誤掴みを防ぎます。新衣装で `Pick` を押すか、`Weight = 0` / `Enabled = OFF` を経由すると再アームされます（Studio シーンロード直後の自動再適用は 30 フレームのセトリング保護により誤抑止されません）。

---

## 4. アニメーション連携（Timeline / VNGE Clip）と保存仕様

### 4.1 Timeline 連携（`[O]` ボタンオンデマンド方式）
1. Timeline 導入環境でのみ、対応項目の右端に **`[O]` ボタン** が表示されます。
2. キーフレーム化したい項目の **`[O]`** を押すとボタンがハイライトされ、Timeline の左ペイン（`SPCRSkirt`）に**その 1 項目だけ**が追加候補として現れます（再クリックで解除）。
3. Timeline 側でトラックを追加・キーフレーム登録します。一度追加したトラックは、別の項目の `[O]` を押した後やシーン保存・再読込後も独立して動作します。
4. 補間コールバックは型別（`bool` / `int` / `float` / `Vector3`）に値を記録するだけで、同じフレームの更新処理でまとめて反映されます。同時刻に複数のキーがあっても、適用順による巻き戻りは起きません。
   - **`bool` と `grab.chain` は左のキーの値を保持**し、次のキーの時刻で切り替わります。`7 → 0` のような変化の途中で、間の番号のチェーンを掴むことはありません。
   - 最後に受け取った値は、一時停止中や再構築後も保持されます。**再生中は Timeline の値が UI・GCT の操作より優先**され、停止中に UI や GCT で編集した項目は、編集した値に切り替わって Timeline の保持値が解除されます。
   - 物理 7 項目と `Surface Deform Margin` / `Max Offset` の再生値は実行時だけのもので、設定には保存されません。
   - **`phys.*` はグループ単位**で適用されます。`[O]` を押した時点で左ペイン `Edit` タブにて選択中のグループ ID がキーに埋め込まれるため、複数グループへ別々の `Wind Force` や `BlendRatio` を送っても互いに上書きしません。
   - 値の読み出しは Timeline の保持値、該当グループの稼働インスタンスのランタイム実値の順に優先し、補間中に遅延 `CustomPhysics` を自動生成しません。
   - `Surface Deform` の項目はキャラ全体に適用されます。
   - `grab.*` はスロット番号（`SlotIndex` 0〜3）で識別されます。
5. **再生観測・`Stop`・自然ループ・スクラブ制御**:
   - 診断 OFF の間も `SpcrSkirtPipelineRunner` が毎フレーム 1 回だけ Timeline の再生時計（`playbackTime` / `isPlaying` / `duration`）を観測し、`Stop` / `Play` / `Pause` / `NextFrame` / `PreviousFrame` / `SeekPlaybackTime` / `ApplyPlaybackTime` / `OnGridTopMouse` への観測専用フックと組み合わせて操作を識別します（フック取得不可時はポーリング推定へ縮退し、曖昧な遷移を強制 `Stop` にしません）。
   - 操作はシーン世代ごとの単調増加通番（および独立した `LatestStopSeq`）で管理され、各 Controller が Stage B と Grab 更新後に個別に消費します（`VideoExport` のフレーム末 `Stop` 等、ランナー通過後に届いた操作は次周期で回収します）。`SeekPlaybackTime` / `ApplyPlaybackTime` の処理中は `GetPlaybackState()` が操作前の再生状態を返し、Timeline 側の一時フラグ書換で T-1 の UI/GCT 優先権を誤判定させません。
   - `Auto Settle on Pose Snap` が ON の場合：
     - 明示 **`Stop`**（`0 → 0` の同値停止や `Time.timeScale == 0` 中も含む）は `Settle`（`L1Reason.Seek`）を 1 回実行し、録画開始時の再現性を高めるため Stop 専用で `FakeWave` 位相と `CollisionScale` をフェード・風反映後の基準値へ初期化します（通常の姿勢急変では触りません）。
     - 同位置での **`Pause`** は強制 `Settle`・残時間破棄・第2層リセットを行いません（Unity の時計が動いていれば物理は継続して揺れます）。
     - **自然ループ折り返し**（`loopWrap`）は速度と残時間を維持し、`0.35 s` 冷却のみ迂回して `DetectPoseSnap` へ委ねます（シームレスループは途切れず、不連続ループは即座に整定）。
     - **1 コマ送り**（`NextFrame` / `PreviousFrame`）は連続小移動の途中で残時間を切り直さず冷却迂回の `DetectPoseSnap` へ委ねます。**グリッドの連続スクラブ**は先頭の大移動で 1 回整定したあと、押下中は途中の整定を抑止し、離した時点で未反映の最終姿勢だけを 1 回整定します。
     - Timeline 整定の直後の有効 1 フレームのみ、アニメ姿勢の遅着に備えて冷却迂回の再確認（`postActionRecheck`）を許可し、無意味な重複（`duplicate`）と分けて記録します。
   - `Auto Settle on Pose Snap` が OFF の場合、Timeline 操作由来の強制 `Settle`・合成 `Warp`・`SettleGeneration` 更新は一切行わず、`Stop` や単発 Seek 開始時の旧残時間整理だけを行います。

### 4.2 VNGE Clip（VNAnime2 / Clip2）連携（GCT 経由）
VNGE 標準の **Generic Component Tracker (GCT)** を使うことで、VNGE 本体を無改造のまま Clip2 でキーフレーム補間できます。

1. Studio で対象キャラを 1 人選択し、VNGE の **SSS（Scene Save State）** → Trackable 画面で `Add selected`（未登録時）→ 下部の **`Advanced functions`** を ON → **Generic Component Tracker** を開きます。
2. `Search:` に `SpcrSkirtCharaController` と入力し、横のチェックを **`Component` のみ ON（`Data name` は必ず OFF）** にします。
3. `SpcrSkirtCharaController` を展開して追跡したいプロパティ（`Grab0*`〜`Grab3*`〔各 `Enabled` / `Weight` / `Chain` / `Depth` / `Offset`〕、`TimelineWindForce`、`TimelineGravity`、`TimelineBlendRatio`、`TimelineSurfaceDeform*` 等）にチェックを入れ、**`Update`** を押します（一覧に `+GCT` が付与されます）。
4. **VNAnime2（Clip2）** でキャラを追加し、`gct_data` プロパティにキーフレームを登録して再生・補間します（同値書き込みは内部で自動スキップされます）。

Timeline がグループ単位の値を扱うのに対し、GCT の `Timeline*` プロパティは**キャラ共通の設定**を直ちに書き換え、物理項目・`Surface Deform` 項目ともに全グループへランタイム反映します（各グループの個別物理設定 `CustomPhysics` 自体は書き換えません）。物理 7 項目の読み出しは実効値（既定 `skirt` の稼働実体 → FK 停止中でない先頭稼働実体 → `skirt` の保存済み `CustomPhysics` → ルート `Config` の順。ゼロ GC 維持のため名前指定プリセットは読み出し時に遅延ロードしません）を返します。グループごとに別の物理値を動かしたい場合は Timeline の `[O]` を使ってください。プリセットの読み込みはグループの物理設定全体を置き換える操作で、GCT のプロパティでは行えません。

### 4.3 保存の優先順位・XML・Studio FK 連携
- **保存優先順位**: **Studio シーン自動保存 ＞ キャラカード／コーデ自動保存**（シーン読込時はシーン側が最優先で復元され、キャラ複製時も設定が引き継がれます）。
- **スキーマ v14**: **`SchemaVersion = 14`** に完全一致する設定だけを読み込みます。v13 以前（ログでは `UnsupportedLegacy v13`）と未知の将来バージョンのデータは、変換も適用もしません。XML の保存／読込にはヘッダの **`Export`** / **`Import`** を使います。非対応ファイルをインポートしても現在の設定は変わりません。
- **非対応データの保護**:
  - **カード・コーデ・シーン**: 保存時に元データをそのまま書き戻します。置き換わるのは、そのキャラで SPCR Skirt を ON にする・設定を変更する・XML をインポートする・プリセットを読み込む、のいずれかを自分で行った後だけです。シーンを保存しても、キャラ自身のカードやコーデに入っている旧データは置き換わりません。
  - **プリセット**: 非対応のプリセットファイルは、`Save Preset` でも `Restore Built-in` でも上書きされません。例外は v0.1.7 の初期内容と一致する内蔵プリセットだけで、起動時に v14 へ更新されます。[v0.1.x からのプリセット更新](PARAMETERS_REFERENCE.ja.md#v01x-からのプリセット更新) を参照してください。
  - **シーン Import の競合**: ID の衝突などでキャラへ安全に対応付けられない設定は適用しません。シーン内に別枠で隔離保存し、以降の保存でも保持します。保護・隔離した件数はログに出力されます。
- **Studio スカート FK 連携**: Studio の FK でスカート（`BoneGroup.Skirt`）を有効化すると、SPCR 物理・第2層変形・Grab ロックを自動的に一時停止して元のボーンへ戻し、FK を OFF にすると物理を冪等に再開します（復帰時に残時間をリセットし跳ねを防止）。

---

## 5. 既知の制限事項と安全動作仕様

### 5.1 ワンピース等の同一メッシュで `StudioSoftBody`（衣装追従）と併用した場合（`KNOWN-LIMIT-001`）
- 通常の「トップスとスカートが別パーツ（別 `SkinnedMeshRenderer`）」の衣装では、`StudioSoftBody` の衣装追従（`C2GarmentFollow`）は胸元のみを対象とし `_sk_` スカート骨を除外するため競合しません。
- **胸元とスカート裾が 1 つのメッシュ（同一 `SkinnedMeshRenderer`）にまとまっているワンピース等**では、`SPCRSkirt`（第2層 Surface Deform / Weight Cleanup）と `StudioSoftBody` の両方が同じ `sharedMesh` を差し替えようとするため、**先勝ち排他**で動作します：
  - 取得前から外部プラグイン（`"[soft body"` / `"[C2 external"`）が所有しているメッシュには、`SPCRSkirt` の第2層・Weight Cleanup を適用せず自動スキップします（第1層ボーン物理は継続動作）。
  - 後から外部プラグインへメッシュを奪われた場合は、`SPCRSkirt` 側の変形を止め、元メッシュにも外部プラグインのメッシュにも触れません。外部プラグインが復帰先として参照している可能性があるため、自前の複製は保留回収キューへ移し、`SkinnedMeshRenderer` が破棄された後に解放します。
  - 使用中の複製と回収待ちの複製は、合計 `64` 枠を共有します。上限に達すると新しい複製は作られず（`retired-queue-full`）、該当グループは 5.2 のとおりに復帰します。現在の使用数は診断ダンプの `Mesh publications: slots=n/64` 行で確認できます。
- **運用ガイド**: 上下一体のワンピースで `StudioSoftBody` の衣装追従と `SPCRSkirt` の第2層／Weight Cleanup を同時に効かせることはできないため、優先したい側の機能のみを有効にしてください。

### 5.2 1 グループ内に第2層有効パーツと無効パーツが混在したときの手押し挙動（`KNOWN-LIMIT-002`）
- **`Hand / Forearm Outer Push (L2)`** が ON で、グループ内に稼働可能な第2層メッシュがあるとき、手がスカートを二重に押して歪むのを防ぐため第1層側の手・前腕コライダーは自動で除外されます。
- グループ内で稼働可能な第2層メッシュが **0 件**（全メッシュが非可読・破損ウェイト・外部競合・枠満杯等でスキップまたは休止）になった場合は、手の当たり判定が消えないよう自動で **第1層側の手・前腕コライダーへ復帰**します。ボーン欠損や枠不足など、コライダー同期の前に分かる問題は同じフレームで反映されます。外部プラグインによる奪取やボーン行列の異常など、第1層の実行後に起きた変化は**次フレーム**で反映されます。
- 同一グループ内に「第2層が動く本体」と「非可読等で第2層スキップされた飾りパーツ」が**混在**している場合は、本体が二重押しで崩れるのを防ぐため **第2層（L1 手除外維持）を優先**し、スキップされたパーツ名と理由をログおよび診断ダンプへ出力します。なお、別グループが高優先度で所有しているメッシュのみを参照する候補グループは、自身の第2層が 0 件のためインスタンス単位で第1層手へ復帰します。
- **運用ガイド**: 第2層対象外の飾りパーツにも手の当たり判定を付けたい場合は、そのパーツを別グループへ分けるか、該当グループの **`Hand / Forearm Outer Push (L2)`** を OFF にしてください。
