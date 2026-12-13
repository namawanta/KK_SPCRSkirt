# 全パラメーターリファレンス ＆ 想定される動き（Parameters Reference）

対象プラグイン: `KK_SPCRSkirt` / `KKS_SPCRSkirt` v0.1.0（GUID: `spcr.skirt` / 設定ウィンドウ開閉: `LeftAlt + S`）

---

## 1. UI 操作と共通コントロール

- **スライダー／直接入力**: スライダーのトラック／ツマミ上をドラッグして連続調整でき、右端の数値欄へ直接キーボード入力（`Enter` で確定）も可能です。
- **マウスホイール ＆ 左右チルトホイール**:
  - **左右チルトホイール（Win32 `WM_MOUSEHWHEEL`）**: スライダー／数値欄上で右チルト＝増加、左チルト＝減少（ペインスクロール直後でも即反応）。
  - **縦ホイール**: 誤爆防止のため、ペイン縦スクロール直後（`0.45s`）や通過中（静止 `0.20s` 未満）はペインスクロールが優先されます。項目上で少し止めるか、`Shift` / `Ctrl` を押しながら回すと数値変更できます。
  - 修飾キー: **`Shift`** = 1/10 微調整、**`Ctrl`** = 5 倍大調整。
- **`[C]` / `[P]` / `[R]` ボタン**:
  - セクションヘッダ右端: セクション単位のコピー／ペースト／ベースラインへリセット。
  - 各行右端: 単一値のクリップボードコピー／ペースト（範囲自動クランプ）／リセット。
- **`[O]` ボタン（Timeline 導入時のみ）**: 押した項目だけを Timeline の候補一覧へ送出（選択中はハイライト、再クリックで解除）。
- **2 段カーブ項目（`Root (腰側 / t=0)` / `Tip (裾側 / t=1)`）**: 腰側と裾側の 2 点を指定し、中間ボーンは線形補間されます。

---

## 2. ヘッダ・左ペイン・スロット管理

| 項目名 | 種類 / 選択肢 | スコープ | 内容と想定される動き |
|---|---|---|---|
| **Enable SPCR Skirt** | Toggle（既定 `OFF`） | キャラ共通 | ON でバニラ `DynamicBone` を停止し、SPCR スカート物理へ切り替えます。OFF でバニラへ復帰します。 |
| **Settle** | Button | キャラ共通 | 現在のポーズ（座位・開脚など）でスカートを太ももの上へ強制的に整列・収束させます。座らせた直後のめり込みを一発で解消したいときに使います。 |
| **Warp** | Button | キャラ共通 | キャラを大きく移動・瞬間移動させた際に、物理の慣性（速度）をリセットして現在位置へ追従させます。 |
| **Reset** | Button | キャラ共通 | スカートの物理状態と第2層残余変位を初期状態へリセットします（`Auto Settle on Init` ON 時は Settle 実行）。 |
| **Rebuild** | Button | キャラ共通 | 衣装検出・ボーン構築・コライダー・第2層デフォーマを完全に再構築します。MOD 衣装差し替え直後や構成変更後に使用します。 |
| **Slot Mode**（系統 A: `Shared` / `Detach` / `Exclude`、系統 B: `Shared` / `Custom` / `Exclude`） | 3 択 | スロット別（要 Rebuild） | `Shared`: 共有ボーンで一括計算。<br>`Detach`（系統 A）: 専用クローンボーンで独立した物理パラメータを適用。<br>`Custom`（系統 B）: クローンせず、このスロット専用のプリセット／個別物理のみ適用。<br>`Exclude`: SPCR の対象外にしてバニラ `DynamicBone` を維持。<br>※ ユーザーが未設定の場合の初期状態はスロットごとに自動判定されます（既定 `Exclude` の系統 B グループは折りたたみ欄へ）。 |
| **Other Accessory / Cloth Groups (N)** | 折りたたみセクション（既定 閉） | 表示のみ | 既定 `Exclude` の系統 B グループを格納します。閉じている間は各行を一切描画しないため、87 枠超のキャラでも UI 負荷はゼロです。展開時は補助バッジ（`[Head]` / `[Upper]` / `[OpenSheet]` / `[Disabled]`）と共に表示され、1 クリックで `Shared` / `Custom` へオプトインできます。 |
| **Max Depth** (`Auto` / `2`..`6`) | 6 択（既定 `Auto`） | スロット別（要 Rebuild） | スカートチェーンを何段目のボーンまで物理計算するかの上限。ミニスカや上着の裾だけ浅く動かしたいときに `2`〜`3` へ絞ると安定します。 |
| **Slot Presets** (`Apply` / `Save` / `Restore Built-in`) | Preset 操作 | 選択スロット物理のみ | 選択中スロットの `Basic` / `Advanced` 物理値のみを上書き・保存します（`Settings (Global)` や `Enabled` は変更しません）。`Custom` スロットでは実際に値を変更した瞬間にのみ `CustomPhysics` スナップショットが生成・保存されます。 |
| **Full Character Save (XML)** | `Copy`/`Paste`/`Export`/`Import` | キャラ全体 | キャラ 1 人分の全スロット＋全 Global 設定を XML でクリップボードまたは指定フォルダへ保存・復元します。 |

---

## 3. `Basic` タブ（選択スロットの基本物理）

### Core Physics

| パラメータ名 | 範囲 / 選択肢 | 初期値 | Timeline `[O]` | 内容と値を変えたときの想定される動き |
|---|---|---|---|---|
| **SubSteps** | `1 .. 8` | `2` | — | 1 ステップの時間分割数。**上げる**と高速ダンス・急旋回でも貫通や暴れが減り安定しますが CPU 負荷が増えます。通常 `2`〜`4`。 |
| **Relaxation** | `1 .. 8` | `3` | — | 1 サブステップ内の拘束・衝突反復回数。**上げる**と布が伸び縮みしにくくなり脚貫通も減りますが、やや硬い質感になり負荷が増えます。 |
| **Hardness (Root→Tip)** | `0.0 .. 30.0` | `3.00 → 0.15` | — | 元のボーン姿勢へ戻ろうとする復元バネ。**上げる**と元ポーズに張り付いて動かなくなり、**下げる**と重力・風・つまみに素直に垂れ・なびきます（Root 高め・Tip 低めが自然）。 |
| **Resistance (Root→Tip)** | `0.0 .. 20.0` | `1.50 → 4.50` | — | 空気抵抗・減衰ブレーキ。**下げる**と軽くヒラヒラ揺れ続け、**上げる**としっとり重く動きがすぐ収束します。 |
| **Gravity Y** | `-25.0 .. 25.0` | `-9.80` | Vector3 行 | 上下方向の重力加速度 (m/s²)。**負の値を強くする**ほど重く真下へ垂れ、**`-4 〜 -6`** で軽いシフォン調、**正の値**で上へめくれ上がります。 |
| **All Shrink (Flare Lim)** | `0.0 .. 1.5` | `0.35` | ○ (Shared) | 横方向・曲げ方向で**裾が広がりすぎたときに元幅へ引き戻す力**（縦長には既定で非適用）。**「ふわっと感・めくれやすさ」の最重要値**。下げると大きく広がり・めくれ、上げるとタイトに締まります。 |
| **All Stretch (Volume)** | `0.0 .. 1.5` | `0.70` | ○ (Shared) | 横方向・曲げ方向で**裾が内側に潰れすぎたときに元幅へ押し返す張り**。下げるとプリーツ同士が折り重なって細くなり、上げると筒のボリューム・丸みを保ちます。 |
| **Point Radius** | `0.000 .. 0.050` | `0.008` | — | 各ボーン点の衝突半径 (m)。**上げる**と体との隙間が広がって貫通しにくくなりますが、上げすぎるとスカートが体から浮いて見えます。 |
| **Surface Collision (Pushout)** | Toggle | `ON` | — | 隣接チェーン間の**面（ポリゴン）単位で太もも等の貫通を押し出す**機能。ON でボーン間隙からの脚突き抜けを大幅に抑えます。 |
| **Loop Mode** | `Auto` / `Loop` / `Open` | `Auto` | — | 円周を閉じるか。`Auto` は全周スカートを自動で閉じ、前開きコート等を自動で開きます。意図と異なる場合のみ手動指定します。 |
| **Angle Limit (Prevent Flip)** | Toggle | `ON` | — | 過度な折れ曲がり・めくれ固着を防ぐ角度制限の ON/OFF。 |
| **Limit Angle (deg)** | `45 .. 160`（Adv: `0..180`） | `115` | — | 許容する最大曲がり角 (°)。狭すぎる（`45°` 等）と座ったとき太ももに乗れず下へ潜り、広すぎる（`160°` 等）と急回転で裏返りやすくなります。座位対応は `95 〜 125°` 推奨。 |
| **Auto Settle on Init** | Toggle | `ON` | — | 有効化・Rebuild 直後に自動で `Settle` を実行し、座りポーズ等での初期貫通を解消します。 |
| **Auto Settle on Pose Snap** | Toggle | `ON` | — | ポーズ切替・VMD ジャンプ等の急激な姿勢変化を検知した瞬間に自動で `Settle` を走らせ、めり込みや暴れを抑えます。 |

### Wind

| パラメータ名 | 範囲 | 初期値 | Timeline `[O]` | 内容と値を変えたときの想定される動き |
|---|---|---|---|---|
| **Wind X / Y / Z** | `-20.0 .. 20.0` | `0, 0, 0` | ○ (`Wind Force` Vector3, Shared) | ワールド座標系の風ベクトル。`All Shrink` が低いほど風に大きくたなびき、高いほど微動になります。 |

---

## 4. `Advanced` タブ（選択スロットの詳細物理）

### Solver & Limits

| パラメータ名 | 範囲 | 初期値 | Timeline `[O]` | 内容と値を変えたときの想定される動き |
|---|---|---|---|---|
| **Stabilization FPS** | `30 .. 144` | `60` | — | 物理固定タイムステップの基準 FPS。基本は `60` 固定で問題ありません。 |
| **Max Loop Count** | `1 .. 6` | `2` | — | FPS 低下時に 1 フレームで追いつくための最大追加ステップ数。上げるほど低 FPS でもスローになりにくい一方、重くなります。 |
| **Max DeltaTime** | `0.016 .. 0.100` | `0.05` | — | 1 フレームの経過時間クランプ上限 (秒)。ロード直後のヒッチでスカートが吹き飛ぶのを防ぎます。 |
| **Animation BlendRatio** | `0.0 .. 1.0` | `0.0` | ○ (Shared) | 元アニメーション姿勢とのブレンド率。`0` = 完全物理、`1` = 元アニメそのまま。激しい動きの瞬間だけ Timeline で `0.3 〜 0.6` へ上げると破綻を防げます。 |
| **Root Slide Limit** | `-1.0 .. 10.0` | `2.0` | — | キャラが高速平行移動したときにスカートが後方へ引きずられすぎないよう追従補正する移動速度閾値 (`-1` で無効)。 |
| **Root Rotate Limit** | `-1.0 .. 720.0` | `360.0` | — | キャラが急旋回したときに追従補正する角速度閾値 (°/s, `-1` で無効)。 |
| **Constraint Shrink Limit** | `-1.0 .. 5.0` | `-1.0` | — | 横・曲げ・シアー拘束の縮み戻し力の上限 (`-1` で無制限)。 |
| **Reset Delay (sec)** | `0.0 .. 2.0` | `0.0` | — | 有効化／リセット後に物理開始を遅らせる秒数。 |
| **Gravity X / Z** | `-20.0 .. 20.0` | `0.0` | ○ (`Gravity` Vector3, Shared) | 横方向の重力成分。傾いた世界表現や特殊演出用。 |
| **Wind -> Anim Blend** | Toggle | `OFF` | — | 風の強さに応じて `BlendRatio` を変調します。通常 `OFF`。 |

### Curves (Root → Tip)

| パラメータ名 | 範囲 | 初期値 | 内容と値を変えたときの想定される動き |
|---|---|---|---|
| **Mass Scale** | `0.01 .. 10.0` | `1.0 → 1.0` | 質量倍率。**上げる**と風力（`WindForce / Mass`）の影響を受けにくくなり重厚な動きになります。 |
| **Gravity Scale** | `0.0 .. 5.0` | `1.0 → 1.0` | 重力倍率。Tip 側を大きくすると裾だけ重く下へ引かれます。 |
| **Wind Force Scale** | `0.0 .. 5.0` | `1.0 → 1.0` | 風力倍率（内部で深さ率も乗算）。Tip 側を上げると裾先だけが強く翻ります。 |
| **Friction Curve** | `0.0 .. 1.0` | `0.7 → 0.7` | `Collider Friction` に対する部位別倍率。 |
| **Slider Joint Length** | `0.0 .. 0.20` | `0.0 → 0.0` | 横・曲げ拘束に許す「ゆるみ・遊び (m)」。`All Shrink` 高めのまま裾の広がり幅だけ増やしたいときに Tip を `0.03 〜 0.08` にします。 |
| **All Shrink Scale** | `0.0 .. 1.5` | `0.8 → 0.7` | `All Shrink` に対する Root→Tip 倍率。 |
| **All Stretch Scale** | `0.0 .. 1.5` | `0.8 → 0.7` | `All Stretch` に対する Root→Tip 倍率。 |

### Constraints Compute & Individual

| パラメータ名 | 範囲 / 選択肢 | 初期値 | 内容と値を変えたときの想定される動き |
|---|---|---|---|
| **Compute Structural Vertical** | Toggle | `ON` | 縦方向の骨長拘束。**OFF にするとスカートが縦に伸びちぎれるため常に ON 推奨**。 |
| **Compute Structural Horizontal** | Toggle | `ON` | 隣接チェーン間の横距離拘束。ON でスカート全体の筒形状を維持します。 |
| **Compute Shear (Rigid Truss; OFF rec.)** | Toggle | **`OFF`** | 斜め対角線拘束。閉じたスカートで ON にすると三角トラス化してガチガチに固まり重力も効きにくくなるため **OFF 推奨**。 |
| **Ring Anti-Twist (Stop Spin)** | `0.0 .. 1.0` | `0.35` | `Shear OFF` 時に発生する「腰軸まわりの横回転（フラフープねじれ）」だけを抑える専用補正。重力や広がりを邪魔せずにねじれを防ぎます（目安 `0.25 〜 0.55`）。 |
| **Compute Bending Vertical / Horizontal** | Toggle | `ON` / `ON` | 1 つ飛ばしボーン間の曲げ拘束。ON で折れ目や円筒の凹み潰れを防ぎます。 |
| **All->Struct / Shear / Bend** ＆ 個別スライダー | Toggle / `0.0 .. 1.5` | 縦 Struct のみ OFF (`1.0`)、他 ON | ON 時は `All Shrink` / `All Stretch` を参照。OFF にすると該当拘束だけ個別に硬さを指定できます。 |

### Edge Collisions & Angle Lock

| パラメータ名 | 範囲 | 初期値 | 内容と値を変えたときの想定される動き |
|---|---|---|---|
| **Collide Struct V / H / Shear** | Toggle | `ON` | 頂点だけでなく各拘束エッジ（線分）でも体コライダー衝突を判定します。 |
| **Collision Return Start / Speed** | `0.0 .. 1.0` / `0.0 .. 5.0` | `0.5` / `0.5` | `BlendRatio` が高い状態から物理へ戻るときのコライダー半径復帰タイミングと速度。 |
| **Use Limit Angles / Limit Angle / Limit From Root / Limit Power** | Toggle / `0..180` / Toggle / `0..1` | `ON` / `115` / `ON` / `1.0→1.0` | `Limit From Root` ON で常に親のレスト姿勢基準で角度制限、OFF で 1 段上のシミュ結果基準。`Limit Power` は引き戻し強度。 |

### Settle / Unbury

| パラメータ名 | 範囲 | 初期値 | 内容と値を変えたときの想定される動き |
|---|---|---|---|
| **Settle Steps** | `4 .. 60` | `24` | `Settle` 時の事前物理計算ステップ数。増やすとより確実に落ち着きます。 |
| **Settle Flare Angle (deg)** | `0 .. 45` | `30` | `Settle` 開始時に太ももの上へ逃がすための初期開き角度 (°)。座位で貫通が残るときは `35°` 前後へ上げます。 |
| **Settle Damping** | `0.50 .. 0.98` | `0.82` | `Settle` 中の速度減衰率。低いほど跳ねずに素早く静止します。 |
| **Pose Snap Root Dist / Root Angle / Thigh Angle** | `0.05..2.0` / `15..180` / `15..180` | `0.25` / `50` / `55` | 「ポーズが急変した」とみなして `Auto Settle` を発火させる閾値（腰移動距離 m・腰回転角 °・太もも回転角 °）。ダンス中に誤発火する場合は値を上げます。 |

### Fake Wave

| パラメータ名 | 範囲 | 初期値 | Timeline `[O]` | 内容と値を変えたときの想定される動き |
|---|---|---|---|---|
| **Is Fake Wave** | Toggle | `OFF` | — | 静止ポーズでも裾をわずかに波打たせる擬似風アニメーションの ON/OFF。 |
| **Fake Wave Speed / Power** | `0..30` / `0..0.5` | `0` / `0` | ○ (Shared) | 擬似波の周期速度と振幅。微風演出なら `Power 0.01 〜 0.03` が目安。 |

---

## 5. `Settings (Global)` タブ（キャラクター共通設定）

### Colliders ＆ Collider Bridge Detail

| パラメータ名 | 範囲 / 選択肢 | 初期値 | 要 Rebuild | 内容と値を変えたときの想定される動き |
|---|---|---|---|---|
| **Collider Source** | `BodyMesh` / `Original` | `BodyMesh` | ○ | `BodyMesh` は体メッシュ表面から自動フィット、`Original` は既存の `DynamicBoneCollider` を使用。 |
| **Refit Body Colliders** | Button | — | — | 体型変更後に `BodyMesh` コライダーを現在の体メッシュから再計測・再配置します。 |
| **Include Calf Colliders** | Toggle | `ON` | ○ | `BodyMesh` 時、ふくらはぎコライダーを含めます。ロングスカート・正座で有効。 |
| **Include Upper Waist (Spine01)** | Toggle | `OFF` | ○ | `BodyMesh` 時、上腰（`spine01`）コライダーを追加します。ハイウエスト衣装向け。 |
| **Lower-Body Colliders Only / Include Waist Upper** | Toggle | `ON` / `OFF` | ○ | `Original` 時のコライダー範囲フィルタ。 |
| **Include Hand/Arm Colliders** | Toggle | `OFF` | ○ | 手・前腕コライダーを有効化します。**`Enable Surface Deform` ON 時は第2層専用（局所凹み）として働き、第1層の膨張は起きません**。OFF 時は第1層ボーン衝突として働きます。 |
| **Collider Radius Scale / Offset** | `0.5..2.0` / `-0.05..0.05` | `1.00` / `0.000` | — | 床を除く全コライダーの半径倍率・加算値 (m)。スカートが浮きすぎるときは Offset を `-0.005 〜 -0.015` へ下げます。 |
| **Thigh / Butt / Waist Radius Scale & Offset** | Scale `0.5..2.0` / Offset `-0.05..0.05` | `1.00` / `0.000` | — | 部位別の半径微調整。太もも前面の浮きや尻後ろのめり込みをピンポイントで調整します。 |
| **Collider Length Scale (All) / Thigh / Waist Length Scale** | `0.2..1.8` | `1.00` | — | カプセル軸長の倍率。膝への届き具合や腰の横幅を調整します。 |
| **Collider Friction** | `0.0 .. 1.0` | `0.12` | — | コライダー表面摩擦。低いと太もも上をツルッと滑り落ち、高いと引っ掛かって留まります。 |
| **Include Floor Collider** | Toggle | `ON` | ○ | 床コライダーを含めます。床に座った際のロングスカートめり込み防止に有効。 |
| **Surface Force** | `Off` / `Push` / `Pull` | `Off` | — | `Surface Collision` 時の軸方向強制押し出し方向。基本は `Off`。 |
| **Excluded Collider Names** | CSV 文字列 + `Apply` | 空 | ○ | 指定キーワードを含むコライダーを除外します。 |

### Skirt Grab (Layer 1 Pin + Layer 2 Pinch)

4 スロット（Slot 0: `Left Hand`, Slot 1: `Right Hand`, Slot 2/3: `None` [Phase 2 予約]）。

| パラメータ名 | 範囲 | 初期値 | Timeline `[O]` | 内容と値を変えたときの想定される動き |
|---|---|---|---|---|
| **Pick**（スロットヘッダ右） | Button | — | — | 現在の手位置（`Local Offset` 加算後）に最も近い裾ポイントを自動探索し、`Chain Index`・`Depth Ratio`・`Target Slot Key` へ書き込みます。インスタンス選択は系統 A（体側共用スカート）優先のタイブレーク付き。衣装変更後の再アームも同時に解除します。 |
| **Enabled** | Toggle | `OFF` | ○ | スロットのつまみ ON/OFF。ON で第1層 Pin と第2層頂点つまみが有効になります。 |
| **Weight** | `0.0 .. 1.0` | `1.00` | ○ | つまみ引き寄せ率。`0` で完全に解放（重力で自然落下）、`0.2 → 0.5 → 1.0` と上げるにつれ手先へ滑らかに追従します。 |
| **Chain Index** | `-1 .. 63` | `-1` | ○ | 掴む放射チェーン番号。`-1` は `Weight > 0` の立ち上がり時に最寄りボーンを自動ロック。`0..` の明示値（`Pick` 推奨）にするとシーク・録画でも同じ位置を再現します。 |
| **Target Slot Key** | 文字列（`Pick` 時に自動設定） | 空 | — | `Chain Index >= 0` の解決で最優先するインスタンスの `SlotKey`。系統 B インスタンスを追加してもシーン再読込で別グループへ誤バインドしません。空文字の場合は従来のフォールバック検索を行います（既存 XML と完全互換）。 |
| **Depth Ratio** | `0.00 .. 1.00` | `0.85` | ○ | チェーンの掴み高さ（`0.00` = 可動根元、`1.00` = 裾先端）。低いとスカートの中腹を、高いと裾の端をつまみます。 |
| **Pinch Sharpness** | `0.0 .. 1.0` | `0.70` | — | 第2層（`Surface Deform` ON 時）の指先つまみ尖りの強さ。上げると指先がキュッと鋭く尖り、下げると第1層ボーンのみの丸い持ち上がりになります。 |
| **Offset X / Y / Z** | `-0.30 .. 0.30` | `0, 0, 0` | ○ (`Grab N Offset` Vector3) | 手の回転を基準とした掴み位置オフセット (m)。指と布の微細な位置ズレ調整用。 |
| **Grab Release Hardness Scale** | `0.01 .. 1.00` | `0.15` | — | つまみ中に元形状復元力（`Hardness`）へ掛ける倍率。小さいほど硬いスカートでも大きくめくり上がります。 |
| **Grab Exclude Push Radius** | `0.00 .. 0.30` | `0.06` | — | つまみ点周辺で第2層パス 1（手コライダー押し込み）を除外する半径 (m)。掴んだ指が布を押し返してチラつくのを防ぎます。 |
| **Grab Max Vertex Offset** | `0.005 .. 0.200` | `0.06` | — | 第2層つまみアンカー頂点の最大移動量 (m)。`Surface Deform Max Offset` より大きく設定でき、指先への追従性を確保します。 |

### Surface Deform (Layer 2)

| パラメータ名 | 範囲 | 初期値 | Timeline `[O]` | 内容と値を変えたときの想定される動き |
|---|---|---|---|---|
| **Enable Surface Deform (Layer 2)** | Toggle | `OFF` | ○ | 第2層頂点変形を有効化します。ON にすると微小貫通押し出し・手/前腕の局所凹み・つまみ尖りが機能します。 |
| **Surface Deform Margin** | `0.000 .. 0.015` | `0.003` | ○ | 体コライダー表面からの押し出し余裕 (m)。上げると太ももから少し余裕を持って離れ、下げると肌にピタッと沿います。 |
| **Surface Deform Max Offset** | `0.005 .. 0.080` | `0.035` | ○ | 1 頂点の最大変位量 (m)。大きくすると深い貫通や深い手の凹みまで対応しますが、大きすぎるとメッシュが伸びて見えます。 |
| **Surface Deform Smooth Passes** | `1 .. 6` | `3` | — | 接触境界のコタンジェント平滑化反復回数。増やすと凹みや押し出しの輪郭がなだらかになります（負荷増）。 |
| **Surface Deform Smooth Strength** | `0.0 .. 1.0` | `0.50` | — | 1 パスあたりの平滑化強度。低いと局所的でシャープ、高いと広範囲へ柔らかく馴染みます。 |
| **Surface Deform Return Speed** | `2.0 .. 30.0` | `12.0` | — | 手や脚が離れた後に元のメッシュ形状へ戻る指数減衰速度 (1/s)。低いと凹みが余韻を持ってゆっくり戻り、高いと即座に戻ります。 |
| **Surface Deform Update Tangents** | Toggle | `OFF` | — | 法線回転後に Tangent も Gram-Schmidt 再直交化します。`KKShadersPlus` 等の法線マップ・Tangent 依存シェーダーで陰影ズレが気になるときに ON にします。 |

### Detection & Tracking / Capture

| パラメータ名 | 範囲 / 選択肢 | 初期値 | 要 Rebuild | 内容と想定される動き |
|---|---|---|---|---|
| **Include Top / Bot / Accessory** | Toggle | 全 `ON` | ○ | それぞれの衣装部位をスカート検出対象に含めるか。 |
| **Enable MOD Skirt Heuristic** | Toggle | `ON` | ○ | 独自ボーン名の MOD スカートを構造ヒューリスティックで自動検出するか。 |
| **Auto Trim Unweighted Tail Bones** | Toggle | `ON` | ○ | ウェイトの乗っていない末端余剰ボーンを自動カットするか。ミニスカ下が不自然に床へ当たる現象を防ぎます。 |
| **Auto Track Parent Bone Edits** | Toggle | `ON` | — | ABMX / BoneSlider / Timeline 等による親ボーン・体型ボーン変更を検知して制約長と `BodyMesh` コライダーを自動追従させます。 |
| **MOD Min Radial Chains** | `2 .. 16` | `4` | ○ | MOD スカートと判定する最小放射チェーン数。これ未満の系統 B グループは既定 `Exclude`（折りたたみ欄）へ回ります。 |
| **Excluded Bone Keywords** | CSV + `Apply` | **空** | ○ | 検出から手動除外するボーン名キーワード。誤検出防止は構造判定（アタッチ領域＋スケール正規化 3D 幾何＋既定 `Exclude`）へ一本化しているため**既定は空**です。特定 MOD だけ手動で潰したい場合の逃がし弁として使います。 |
| **Exact Capture Step (VideoExport)** | Toggle | `ON` | — | `VideoExport` 録画中（`Time.captureFramerate > 0`）に固定ステップでシミュレーションを進め、コマ落ちやフレームレート差のない決定論的な出力を得ます。 |

---

## 6. `Debug & Info` ペイン（右ペイン・折りたたみ式）

| 項目名 | 内容と用途 |
|---|---|
| **Performance (All Active SPCR)** | 全 SPCR コントローラの処理時間（Last / Avg ms）、Tick 数、総ボーン数・コライダー数、`captureFramerate` を表示します。 |
| **Force Main-Thread (No JobSystem)** | 物理演算本体（`JobExecuteSimulation`）もメインスレッド実行へ切り替えるデバッグスイッチ（通常 OFF のままで問題ありません）。 |
| **Surface Deform (Layer 2)** | 第2層の処理時間（Last / Avg ms）、アクティブ頂点数、登録デフォーマ数、`Rest / Active / Settled / Suspended` の状態内訳を表示します。 |
| **Draw Debug Lines / Selected Slot Only** | 選択キャラの拘束線とコライダーワイヤーを描画します（**黄**: 太もも / **橙**: 尻 / **シアン**: 腰・胴 / **灰**: その他 / **マゼンタ**: 反転コライダー）。 |
| **Dump Skirt & Collider Info to Log** | 検出グループ、チェーン周回ソート結果、テレメトリ、コライダー一覧、第2層 `maxOffset`、Grab スロット状態、実行パイプライン状態を `BepInEx\config\SPCRSkirt\diagnostics.txt` とログへ書き出します。 |

---

## 7. 内蔵プリセット 4 種の比較

| プリセット名 | `Hardness (R→T)` | `Resistance (R→T)` | `All Shrink` | `All Stretch` | `Ring Anti-Twist` | `Limit Angle` | 想定される動き・向き |
|---|---|---|---|---|---|---|---|
| **`MMDD_PleatedSkirt`** | `3.00 → 0.15` | `1.50 → 4.50` | `0.35` | `0.70` | `0.35` | `115°` | バランス型。プリーツの輪郭を保ちつつダンス・座位どちらにも自然に対応。 |
| **`MMDD_FlareSkirt`** | `2.00 → 0.15` | `0.80 → 2.50` | `0.20` | `0.65` | `0.35` | `120°` | 軽快・広がり重視。ターンや風で裾が大きく華やかに翻るフレア・ロングスカート向け。 |
| **`TightSkirt`** | `6.00 → 0.35` | `3.00 → 6.00` | `0.85` | `0.90` | `0.45` | `95°` | 張り・抑制重視。タイトスカートや制服の控えめな揺れ向け。 |
| **`SoftCloth`** | `1.50 → 0.15` | `1.00 → 3.00` | `0.15` | `0.50` | `0.35` | `115°` | しっとり柔らかい布。ナイトドレスや薄手のワンピース向け。 |

---

## 8. 目的別クイック調整レシピ

- **スカートをふわっと柔らかく・風になびきやすくしたい**
  1. `All Shrink` を **`0.15 〜 0.30`** に下げる（最も変化が大きい）
  2. `Hardness Tip` を **`0.05 〜 0.15`**、`Resistance Tip` を `2.0 〜 3.5` に下げる
- **座ったときスカートが太ももから浮きすぎる**
  1. `Settings (Global)` → `Collider Radius Offset` を **`-0.005 〜 -0.015`** に下げる
  2. `Point Radius` を **`0.004 〜 0.006`**、`Collider Friction` を `0.02 〜 0.08` にして **`Settle`** を押す
- **太ももや尻が薄く貫通する／手を当てた凹みを出したい**
  1. `Settings (Global)` → **`Enable Surface Deform (Layer 2)`** を ON（手・腕を当てたい場合は **`Include Hand/Arm Colliders`** も ON）
  2. 押し出しが足りない場合は `Surface Deform Margin`（`0.004 〜 0.006`）や `Max Offset`（`0.045 〜 0.060`）を少し上げる
- **スカートが腰まわりにねじれる（フラフープ現象）**
  1. `Advanced` → `Ring Anti-Twist` を **`0.40 〜 0.60`** に上げる（`Compute Shear` は **OFF** のままにする）
- **スカートをつまんで綺麗に持ち上げたい（動画・Timeline 向け）**
  1. キャラの手を裾付近へ近づけ、`Settings (Global)` → `Skirt Grab` Slot 0（左手）で **`Pick`** を押す
  2. `Enabled` ON、`Weight = 1.0` で追従確認後、Timeline で **`Weight`** の **`[O]`** ボタンを押して `0.0 → 1.0 → 0.0` のキーフレームを打つ
  3. 尖りを出したい場合は `Enable Surface Deform` ON ＋ `Pinch Sharpness = 0.6 〜 0.8` に調整する
