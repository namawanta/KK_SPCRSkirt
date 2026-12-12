# 基本動作解説（How It Works）

本ドキュメントでは、`KK_SPCRSkirt` / `KKS_SPCRSkirt`（プラグイン識別子 `spcr.skirt`）がどの衣装・ボーンをスカートとして認識し、第1層（SPCR ボーン物理）・第2層（Surface Deform）・つまみ上げ（Grab）・アニメーション連携をどのような順序と仕組みで動かしているかを解説します。

---

## 1. 対象オブジェクト・ボーンの選ばれ方

`Enable SPCR Skirt` を ON にする（または衣装変更・`Rebuild` が走る）と、`SkirtDetector` が以下のステップで対象スカートを自動検出します。

### 1.1 スキャン範囲と髪ボーン除外
1. **トップス・ボトムス**: `ChaControl.objClothes[0]`（トップス：`Include Top Clothes` ON 時）および `objClothes[1]`（ボトムス：`Include Bot Clothes` ON 時）配下の `DynamicBone` を収集します。
2. **アクセサリ／拡張衣装**: `Include Accessory Skirts` が ON の場合、`ChaControl` 全体から `MoreAccessories` / `ClothesToAccessories` 等を含む外部 `DynamicBone` も収集します。
3. **髪ボーンの自動除外**: 頭・髪ルート配下の `DynamicBone` はスキャン対象から自動的に除外されます。

### 1.2 標準スカート（バニラ `cf_j_sk_*`）の検出
- `DynamicBone.m_Root`（または直下の子ボーン）に `cf_d_sk_` / `cf_j_sk_` / `cm_d_sk_` / `cm_j_sk_` を含むものを**標準スカート**として分類します。
- 同時に `SkirtSlotScanner` が各衣装・アクセサリの `SkinnedMeshRenderer` を検査し、**深さ 1 段目以降のスカートボーンに実際のメッシュウェイトが乗っているスロット**だけを「有効なスカートスロット」として登録します。
  - これにより、`cf_j_sk_*` へ `DynamicBone` を持っていても実際にはスカート頂点を持たない下着パーツ等は自動除外されます。
- 複数の衣装パーツ（例：トップスとボトムス）が同じ体ボーン `cf_j_sk_*` を共有している場合、後述のスロットモード（`Shared` / `Detach` / `Exclude`）に従って統合または分離されます。

### 1.3 MOD スカート（独自ボーン名）のヒューリスティック検出
`Enable MOD Skirt Heuristic` が ON のとき、標準ボーン名を持たない MOD スカートを構造から自動検出します。

1. **除外キーワードフィルタ**: `Excluded Bone Keywords`（既定：`ribbon`, `tie`, `belt`, `hair` 等）に一致するボーン・パーツは除外されます。
2. **親ボーン別バケット分離（`ModBucketKey(Owner, Parent)`）**:
   - 同じ衣装オブジェクト内に複数の `DynamicBone` が存在する場合、「衣装オブジェクト＋チェーン親ボーン」の組でグルーピングします（単一子のダミーラッパー親がある場合は 1 段上へ透過）。
   - たとえば同一 `ct_clothesTop` 配下に `dress → スカート_0_0..11`（12 本）と `cf_j_spine03 → rb`（胸リボン・1 本）が同居していても別グループに分離されます。
3. **放射チェーン本数と広がり判定**:
   - グループ内の放射チェーン本数が **`MOD Min Radial Chains`**（既定 `4`）以上あり、かつ空間的に放射状の広がりを持つグループだけを MOD スカートとして採用します（これにより 1〜2 本しかない胸リボンや帯はブラックリスト不要で自動除外されます）。

### 1.4 軸非依存の周回ソートと自動ループ判定
- 各チェーンの根元→子ボーン方向の平均軸から投影平面を自動算出するため、親ボーンが Y-up でない MOD 衣装（Z-up や傾いた `dress` ボーン等）でも正しく円周順（`0°..360°`）に並べ替えます。
- チェーン本数が 4 本以上かつ最大角度ギャップが `110°` 未満の場合、自動的に全周ループ（`AutoIsLoop = true`）と判定し、先頭と末尾のチェーンを横拘束で閉じます（`Loop Mode` で `Loop` / `Open` を手動強制することも可能）。

### 1.5 初期姿勢の復元と未ウェイト末端ボーンの自動トリム
- **初期姿勢復元**: 揺れ途中やアニメーション中に `Rebuild` しても静止長（Rest Length）が歪まないよう、バニラ `DynamicBone` を無効化した直後に `DynamicBone.InitTransforms()` で装着時の正確な初期ローカル姿勢へ戻します（未初期化時のみ `sharedMesh.bindposes` を安全ガード付きでフォールバック使用）。
- **未ウェイト末端トリム（`Auto Trim Unweighted Tail Bones`）**: 衣装メッシュのスキンウェイト（閾値 `>= 0.05`）が乗っていない余剰先端ボーン（ミニスカ下の透明ボーン等）を自動検出し、SPCR の拘束網からカットします。

### 1.6 複数スカートのスロットモード（`Shared` / `Detach` / `Exclude`）
中央ペイン上部の **`Skirt Slots`** カードでは、検出された各衣装・アクセサリスロットに対して以下の動作を選べます。

| モード | 動作と使い分け |
|---|---|
| **`Shared`**（既定） | 同じ `cf_j_sk_*` ボーン群を共有するスロット同士を 1 つの SPCR インスタンスとしてまとめて計算します。通常の単一スカートや一体型ドレスに最適。 |
| **`Detach`** | 対象スロット専用のクローンボーン階層を自動生成し、`SkinnedMeshRenderer.bones` を差し替えることで**完全に独立した物理インスタンス**として動かします。ペチコートとオーバースカートで硬さや `Max Depth` を変えたい場合に使用します。 |
| **`Exclude`** | そのスロットを SPCR 対象から外し、バニラの `DynamicBone` を維持します。他の `Shared` スロットが存在する場合は、`Shared` 側を自動的に隔離クローンボーンへ退避させて `Exclude` 側へ一切影響が出ないようにします。 |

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
  - **`Pick` ボタン**を押すと、現在位置から最寄りの裾ポイントを `(ChainIndex, DepthRatio)` として保存します。明示指定しておけば Timeline の途中シークや `VideoExport` 再録画でも 100% 同じ位置を掴みます。
  - **衣装変更時**: コーデ変更・単品パーツ変更・アクセ変更・リロードのいずれが起きても、コーデ保存値を壊さずにランタイム抑止フラグ（`RearmRequired`）を立てて自動誤掴みを防ぎます。新衣装で `Pick` を押すか、`Weight = 0` / `Enabled = OFF` を経由すると再アームされます（Studio シーンロード直後の自動再適用は 30 フレームのセトリング保護により誤抑止されません）。

---

## 4. アニメーション連携（Timeline / VNGE Clip）と保存仕様

### 4.1 Timeline 連携（`[O]` ボタンオンデマンド方式）
1. Timeline 導入環境でのみ、対応項目の右端に **`[O]` ボタン** が表示されます。
2. キーフレーム化したい項目の **`[O]`** を押すと、ボタンが水色にハイライトされ、Timeline の左ペイン（`SPCRSkirt`）に**その 1 項目だけ**が追加候補として現れます。
3. Timeline 側でトラックを追加・キーフレーム登録します。一度追加したトラックは、別の項目の `[O]` を押した後やシーン保存・再読込後も独立して動作します。
4. 補間コールバックは型別（`bool` / `int` / `float` / `Vector3`）のゼロ GC 専用セッターで直接反映されます（`phys.*` 系は `Shared` スロットのみへ適用され、`Detach` スロットの個別物理は上書きされません）。

### 4.2 VNGE Clip（VNAnime2 / Clip2）連携（GCT 経由）
VNGE 標準の **Generic Component Tracker (GCT)** を使うことで、VNGE 本体を無改造のまま Clip2 でキーフレーム補間できます。

1. Studio で対象キャラを 1 人選択し、VNGE の **SSS（Scene Save State）** → Trackable 画面で `Add selected`（未登録時）→ 下部の **`Advanced functions`** を ON → **Generic Component Tracker** を開きます。
2. `Search:` に `SpcrSkirtCharaController` と入力し、横のチェックを **`Component` のみ ON（`Data name` は必ず OFF）** にします。
3. `SpcrSkirtCharaController` を展開して追跡したいプロパティ（`Grab0*`, `Grab1*`, `TimelineWindForce`, `TimelineGravity`, `TimelineBlendRatio`, `TimelineSurfaceDeform*` 等）にチェックを入れ、**`Update`** を押します（一覧に `+GCT` が付与されます）。
4. **VNAnime2（Clip2）** でキャラを追加し、`gct_data` プロパティにキーフレームを登録して再生・補間します（同値書き込みは内部で自動スキップされます）。

### 4.3 保存の優先順位と Studio FK 連携
- **保存優先順位**: **Studio シーン自動保存 ＞ キャラカード／コーデ自動保存**（シーン読込時はシーン側が最優先で復元され、キャラ複製時も設定が引き継がれます）。
- **Studio スカート FK 連携**: Studio の FK でスカート（`BoneGroup.Skirt`）を有効化すると、SPCR 物理・第2層変形・Grab ロックを自動的に一時停止して元のボーンへ戻し、FK を OFF にすると物理を再開します。
