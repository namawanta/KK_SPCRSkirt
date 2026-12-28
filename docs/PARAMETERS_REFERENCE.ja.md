# 全パラメーターリファレンス ＆ 想定される動き（Parameters Reference）

**Language:** [English](PARAMETERS_REFERENCE.md) | 日本語

対象プラグイン: `KK_SPCRSkirt` / `KKS_SPCRSkirt` v0.2.2（GUID: `spcr.skirt` / 設定ウィンドウ開閉: `LeftAlt + S`）

> 本ページのスクリーンショットは v0.1.0 時点のものです。項目名や値が異なる場合は、v0.2.0 に合わせた表の記載を優先してください。

---

## 1. UI 操作と共通コントロール

- **4 ウィンドウ構成**:
  - **Main Window**: 左ペイン（`Edit` / `Assign (N)` 2 タブ・検索フィルタ・Group ドロップダウン・グループ単位 Preset・スロット一覧・`Colliders` / `Grab` 起動ボタン）、右ペイン（`Basic` / `Advanced` / `Settings` 3 タブ）、下部 Debug バー（`Debug Lines` / `Selected Only` ＋ 13 色凡例）、フッタ（`Debug` 起動ボタン）。
  - **独立サブウィンドウ 3 枚**: **`Colliders`** / **`Grab`** / **`Debug & Info`**（それぞれ独立ドラッグ・開閉可能）。
- **スロット選択 ＆ XYZ 軸ギズモ**: 左ペイン（`Edit` / `Assign` 共通）でスロットカードをクリックすると、モデル上の対象パーツ位置に小さい XYZ 軸ギズモが表示されます（`Debug Lines` OFF でもウィンドウ表示中のみ表示）。
- **スライダー／直接入力**: スライダーのトラック／ツマミ上をドラッグして連続調整でき、右端の数値欄へ直接キーボード入力（`Enter` で確定）も可能です。
- **マウスホイール ＆ 左右チルトホイール**:
  - **左右チルトホイール（Win32 `WM_MOUSEHWHEEL`）**: Main / `Colliders` / `Grab` 全ウィンドウのスライダー／数値欄上で右チルト＝増加、左チルト＝減少（ペインスクロール直後でも即反応）。
  - **縦ホイール**: 誤爆防止のため、ペイン縦スクロール直後（`0.45s`）や通過中（静止 `0.20s` 未満）はペインスクロールが優先されます。項目上で少し止めるか、`Shift` / `Ctrl` を押しながら回すと数値変更できます。
  - 修飾キー: **`Shift`** = 1/10 微調整、**`Ctrl`** = 5 倍大調整。
- **`[C]` / `[P]` / `[R]` ボタン**:
  - セクションヘッダ／部位アコーディオン右端: セクション単位・部位単位のコピー／ペースト／ベースラインへリセット。
  - 各行右端: 単一値のクリップボードコピー／ペースト（範囲自動クランプ）／リセット。
- **`[O]` ボタン（Timeline 導入時のみ）**: 押した項目だけを Timeline の候補一覧へ送出（選択中はハイライト、再クリックで解除）。
  物理パラメータ（`phys.*`）は**グループ単位**で送出されます。
- **2 段カーブ項目（`根元 (腰側 / t=0)` / `先端 (裾側 / t=1)`）**: 腰側と裾側の 2 点を指定し、中間ボーンは線形補間されます。

---

## 2. Main ヘッダ・左ペイン・スロット管理

| 項目名 | 種類 / 選択肢 | スコープ | 内容と想定される動き |
|---|---|---|---|
| **Enable SPCR Skirt**（ヘッダ左上トグル） | Toggle（既定 `OFF`） | キャラ共通 | ON でバニラ `DynamicBone` を停止し、SPCR スカート物理へ切り替えます。OFF でバニラへ復帰します。 |
| **Export / Import**（ヘッダ右上） | Button（ネイティブダイアログ） | キャラ全体 | キャラ 1 人分の全グループ＋全スロット割り当て＋全共通設定を Windows ファイル保存／開くダイアログで XML 出力・読込します（前回フォルダを自動記憶）。読み込めるのは `SchemaVersion = 14` の XML のみで、v13 以前（および v15 以降）を指定した場合は現在の設定を変更しません。 |
| **Settle / Warp / Reset / Rebuild**（右ペイン上部） | 4 Buttons | キャラ共通 | `Settle`: 現在ポーズで太もも上へ強制整列。<br>`Warp`: 瞬間移動時の慣性リセット。<br>`Reset`: 第1層・第2層を初期状態へリセット。<br>`Rebuild`: 衣装検出・ボーン構築・コライダー・第2層を完全再構築。 |
| **Edit / Assign (N)**（左ペイン 2 タブ） | Tab | 表示切替 | `Edit`: 選択中グループに所属するスロットの管理・プリセット適用。<br>`Assign (N)`: 未所属（OFF）スロット（`Other Accessory / Cloth Groups`・`Single-Chain Accessories`）の一覧とグループ割当。両タブとも衣装／アクセサリ名を含む検索フィルタ（`Filter:`）に対応。 |
| **Group セレクタ**（`Edit` 上部） | Dropdown | 編集対象グループ | 編集対象の物理グループを選択します（スクロール対応で多数グループも選択可能）。所属スロットが 0 件の空グループでも選択して事前設定できます。 |
| **Preset (`<` / `{name}` / `>` / `Load`)** | Preset 操作 | 選択グループ物理のみ | 選択中グループの `Basic` / `Advanced` 物理値のみを上書きします（`Settings` の共通設定や `Enabled` は変更しません）。`CustomPhysics` は実際に値を変更した瞬間にのみ遅延生成されます。読み込めないプリセットは `[v13]` のようなタグ付きで表示され、`Load` を押しても設定は変わりません。 |
| **スロット行のグループ割り当て** | Dropdown | スロット別（要 Rebuild） | スロットを `OFF (Unassigned)` または任意の物理グループへ割り当てます。1 本鎖アクセ（`Single-Chain Accessories`）は既定 OFF で、明示登録時のみ動作し横拘束・`RingAntiTwist`・ループが自動 OFF になります。 |
| **Max Depth** (`Auto` / `<` `2`..`16` `>`) | ステッパー（既定 `Auto`） | スロット別（要 Rebuild） | スカートチェーンを何段目のボーンまで物理計算するかの上限。ミニスカや上着の裾だけ浅く動かしたいときに `2`〜`3` へ絞ると安定します。 |
| **Colliders / Grab / Debug** ランチャー | Button（トグル） | ウィンドウ開閉 | それぞれ独立サブウィンドウを開閉します（左ペイン下部に `Colliders` / `Grab`、フッタ右端に `Debug`）。 |

---

## 3. `Basic` タブ（選択グループの基本物理）

![メインウィンドウ - Basic タブ](images/ui_main_basic.png)

### Core Physics

| パラメータ名 | 範囲 / 選択肢 | 初期値 | Timeline `[O]` | 内容と値を変えたときの想定される動き |
|---|---|---|---|---|
| **SubSteps** | `1 .. 8` | `2` | — | 1 ステップの時間分割数。**上げる**と高速ダンス・急旋回でも貫通や暴れが減り安定しますが CPU 負荷が増えます。通常 `2`〜`4`。 |
| **Relaxation** | `1 .. 8` | `3` | — | 1 サブステップ内の拘束・衝突反復回数。**上げる**と布が伸び縮みしにくくなり脚貫通も減りますが、やや硬い質感になり負荷が増えます。 |
| **Hardness (Root→Tip)** | `0.0 .. 30.0` | `3.00 → 0.15` | — | 元のボーン姿勢へ戻ろうとする復元バネ。**上げる**と元ポーズに張り付いて動かなくなり、**下げる**と重力・風・つまみに素直に垂れ・なびきます（Root 高め・Tip 低めが自然）。 |
| **Resistance (Root→Tip)** | `0.0 .. 20.0` | `1.00 → 5.00`（既定プリセット: `1.50 → 4.50`） | — | 空気抵抗・減衰ブレーキ。**下げる**と軽くヒラヒラ揺れ続け、**上げる**としっとり重く動きがすぐ収束します。 |
| **Gravity Y** | `-25.0 .. 25.0` | `-9.80` | Vector3 行 | 上下方向の重力加速度 (m/s²)。**負の値を強くする**ほど重く真下へ垂れ、**`-4 〜 -6`** で軽いシフォン調、**正の値**で上へめくれ上がります。 |
| **Horizontal Tension** | `0.0 .. 1.0` | `0.65` | ○ (グループ) | 裾が元幅より**広がったとき**に引き戻す横方向の硬さ。**広がりやすさの最重要値**。下げると大きく広がり、上げるとタイトに締まります。 |
| **Horizontal Compression** | `0.0 .. 1.0` | `0.45` | ○ (グループ) | 裾が元幅より**潰れたとき**に押し返す横方向の硬さ。下げるとプリーツ同士が折り重なって細くなり、上げると筒のボリュームを保ちます。 |
| **Shear Stiffness** | `0.0 .. 1.0` | `0.30` | — | 布の斜め方向の硬さ。上げると斜めに歪みにくく、下げると柔らかく垂れます（`Compute Shear` ON 時に有効）。 |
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
| **Wind X / Y / Z** | `-20.0 .. 20.0` | `0, 0, 0` | ○ (`Wind Force` Vector3, グループ) | ワールド座標系の風ベクトル。`Horizontal Tension` が低いほど風で大きく広がり、高いほど控えめな揺れになります。 |

---

## 4. `Advanced` タブ（選択グループの詳細物理）

### Solver & Limits

![Advanced タブ - Solver & Limits](images/ui_main_advanced_solver.png)

| パラメータ名 | 範囲 | 初期値 | Timeline `[O]` | 内容と値を変えたときの想定される動き |
|---|---|---|---|---|
| **Stabilization FPS** | `30 .. 144` | `60` | — | 物理固定タイムステップの基準 FPS。基本は `60` 固定で問題ありません。 |
| **Max Loop Count** | `1 .. 6` | `2` | — | FPS 低下時に 1 フレームで追いつくための最大追加ステップ数。上げるほど低 FPS でもスローになりにくい一方、重くなります。 |
| **Max DeltaTime** | `0.016 .. 0.100` | `0.05` | — | 1 フレームの経過時間クランプ上限 (秒)。ロード直後のヒッチでスカートが吹き飛ぶのを防ぎます。 |
| **Animation BlendRatio** | `0.0 .. 1.0` | `0.0` | ○ (グループ) | 元アニメーション姿勢とのブレンド率。`0` = 完全物理、`1` = 元アニメそのまま。激しい動きの瞬間だけ Timeline で `0.3 〜 0.6` へ上げると破綻を防げます。 |
| **Root Slide Limit** | `-1.0 .. 10.0` | `2.0` | — | キャラが高速平行移動したときにスカートが後方へ引きずられすぎないよう追従補正する移動速度閾値 (`-1` で無効)。 |
| **Root Rotate Limit** | `-1.0 .. 720.0` | `360.0` | — | キャラが急旋回したときに追従補正する角速度閾値 (°/s, `-1` で無効)。 |
| **Reset Delay (sec)** | `0.0 .. 2.0` | `0.0` | — | 有効化／リセット後に物理開始を遅らせる秒数。 |
| **Gravity X / Z** | `-20.0 .. 20.0` | `0.0` | ○ (`Gravity` Vector3, グループ) | 横方向の重力成分。傾いた世界表現や特殊演出用。 |
| **Wind -> Anim Blend** | Toggle | `OFF` | — | 風の強さに応じて `BlendRatio` を変調します。通常 `OFF`。 |

### Curves (Root → Tip)

![Advanced タブ - Curves](images/ui_main_advanced_curves.png)

| パラメータ名 | 範囲 | 初期値 | 内容と値を変えたときの想定される動き |
|---|---|---|---|
| **Gravity Scale** | `0.0 .. 5.0` | `1.0 → 1.0` | 重力倍率。Tip 側を大きくすると裾だけ重く下へ引かれます。 |
| **Wind Force Scale** | `0.0 .. 5.0` | `1.0 → 1.0` | 風力倍率（内部で深さ率も乗算）。Tip 側を上げると裾先だけが強く翻ります。 |
| **Friction Curve** | `0.0 .. 1.0` | `0.7 → 0.7` | `Collider Friction` に対する部位別倍率。 |
| **Horizontal Slack** | `0.0 .. 0.20` | `0.0 → 0.015` | 横構造が `Horizontal Tension` で引き戻し始めるまでに許す遊び幅 (m)。**横構造のみ**に効き、シアーや曲げには影響しません。`Horizontal Tension` を下げずに裾だけ広げたいときに Tip を上げます。 |

### Constraints

![Advanced タブ - Constraints & Edge Collisions](images/ui_main_advanced_constraints.png)

| パラメータ名 | 範囲 / 選択肢 | 初期値 | 内容と値を変えたときの想定される動き |
|---|---|---|---|
| **Compute Structural Vertical** | Toggle | `ON` | 縦方向の骨長拘束。**OFF にするとスカートが縦に伸びちぎれるため常に ON 推奨**。 |
| **Compute Structural Horizontal** | Toggle | `ON` | 隣接チェーン間の横距離拘束。ON でスカート全体の筒形状を維持します。 |
| **Compute Shear** | Toggle | `ON` | 斜め対角線拘束。硬さは `Basic` タブの `Shear Stiffness` で調整します。v0.2.0 では硬さを調整できる XPBD 拘束になり、既定値と内蔵プリセット 4 種のすべてで ON です。 |
| **Ring Anti-Twist (Stop Spin)** | `0.0 .. 1.0` | `0.35` | 「腰軸まわりの横回転（フラフープねじれ）」だけを抑える専用補正。重力や広がりを邪魔せずにねじれを抑えます（全周ループ時のみ有効・目安 `0.25 〜 0.55`）。 |
| **Compute Bending Vertical / Horizontal** | Toggle | `ON` / `ON` | 1 つ飛ばしボーン間の曲げ拘束。ON で折れ目や円筒の凹み潰れを防ぎます。 |
| **Bending Vertical / Bending Horizontal** | `0.0 .. 1.0` | `0.40` / `0.35` | 縦・横の曲げ拘束の硬さ。上げると張りのある滑らかな曲面を保ち、下げると折れやすくなります。 |
| **Vertical Stiffness** | `0.0 .. 1.0` | `1.00` | 縦方向の骨長拘束の硬さ。`1.00` で伸びなし、下げると縦に伸びるようになります。 |

### Edge Collisions & Angle Lock

| パラメータ名 | 範囲 | 初期値 | 内容と値を変えたときの想定される動き |
|---|---|---|---|
| **Collide Struct Vertical / Horizontal / Shear** | Toggle 3 種 | `ON` / `ON` / `OFF` | 頂点だけでなく各拘束エッジ（線分）でも体コライダー衝突を判定します。3 種は独立して切り替えられ、対応する `Compute` が ON なら硬さが `0` でも衝突判定だけを使えます。 |
| **Collision Return Start / Speed** | `0.0 .. 1.0` / `0.0 .. 5.0` | `0.5` / `0.5` | `BlendRatio` が高い状態から物理へ戻るときのコライダー半径復帰タイミングと速度。 |
| **Use Limit Angles / Limit Angle / Limit From Root / Limit Power** | Toggle / `0..180` / Toggle / `0..1` | `ON` / `115` / `ON` / `1.0→1.0` | `Limit From Root` ON で常に親のレスト姿勢基準で角度制限、OFF で 1 段上のシミュ結果基準。`Limit Power` は引き戻し強度。 |

### Settle / Unbury

![Advanced タブ - Edge Collisions, Settle & Fake Wave](images/ui_main_advanced_settle.png)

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
| **Fake Wave Speed / Power** | `0..30` / `0..0.5` | `10.0` / `0.02` | ○ (グループ) | 擬似波の周期速度と振幅。微風演出なら `Power 0.01 〜 0.03` が目安。 |

---

## 5. `Colliders` ウィンドウ（グループ別部位マスク ＋ キャラ共通形状）

![Colliders ウィンドウ](images/ui_colliders.png)

### Group Colliders（選択中グループ・右側に T-Pose カラーワイヤープレビュー付）

| パラメータ名 | 範囲 / 選択肢 | 初期値 | 即時反映 | 内容と値を変えたときの想定される動き |
|---|---|---|---|---|
| **Collider Parts (this group)** | 23 部位 3 列トグルボタン | `LowerBodyPreset` | ○ | このグループが使用する共有コライダー部位を選びます（`Head` / `Neck` / `Chest` / `BustL/R` / `ShoulderL/R` / `UpperArmL/R` / `ForearmL/R` / `HandL/R` / `UpperWaist` / `Waist` / `Pelvis` / `ButtL/R` / `ThighL/R` / `CalfL/R` / `Floor`）。Master Mute 中の部位は `(M)` 表記・赤系で連動表示されます。 |
| **Lower Body / Upper Head / Arms + Hands / Full Body / Clear** | Button | — | ○ | 部位マスクの一括プリセット。`Lower Body` は前屈時の干渉回避のため `UpperWaist` を含まず、`Floor` を含みます。 |
| **Hand / Forearm Outer Push (L2)** | Toggle Button | `ON` | ○ | ON かつ `Surface Deform (L2)` 有効時、`ForearmL/R`・`HandL/R` は第1層では無効化され第2層の片面押し込み専用になります。`UpperArm` は対象外です。グループ内に稼働可能な第2層メッシュが無い場合は、自動で第1層へ戻ります（[基本動作解説 5.2](HOW_IT_WORKS.ja.md) を参照）。 |

### Colliders [Character Global]（`Global` ＋ 14 部位アコーディオン）

| パラメータ名 | 範囲 / 選択肢 | 初期値 | 即時反映 | 内容と値を変えたときの想定される動き |
|---|---|---|---|---|
| **Refit Colliders**（上部ツールバー） | Button | — | ○ | 体型変更後に `BodyMesh` コライダーを現在の体・頭メッシュから再計測・再配置します（プロキシのインデックスは維持）。 |
| **Global: Radius Scale / Offset / Length Scale / Friction** | `0.5..2.0` / `-0.05..0.05` / `0.2..1.8` / `0..1` | `1.00` / `0.000` / `1.00` / `0.12` | ○ | 床を除く全コライダーの基準倍率・加算値・軸長倍率・表面摩擦。スカートが浮きすぎるときは Offset を `-0.005 〜 -0.015` へ下げます。 |
| **Floor Collider (`Mute`)** | Toggle Button (`Global` 内) | `OFF` | ○ | 床コライダー（半径 100 m 球）のキャラ全体マスターミュート。 |
| **14 部位個別アコーディオン** (`Head`, `Neck`, `Chest`, `Bust`, `Shoulder`, `UpperArm`, `Forearm`, `Hand`, `UpperWaist`, `Waist`, `Pelvis`, `Butt`, `Thigh`, `Calf`) | `Radius Scale` (`0.4..2.0`, `Butt` は `0.5..3.0`) / `Length Scale` (`0..1.8`, `Bust`・`Butt` 除く) / `Radius Offset` (`-0.05..0.05`) / `Offset X,Y,Z` (`-0.15..0.15`) ＋ 部位単位 `[C][P][R]` | `1.0` / `1.0` / `0.0` / `0,0,0` | ○ | 部位ごとの形状・ローカル位置を個別に微調整します（左右対称ペア部位は左側のみ X オフセットが自動ミラーされます）。 |
| **部位別 Master Mute** (`Mute` / `Mute L`・`Mute R`) | 各部位見出し横の赤トグルボタン | すべて OFF | ○ | キャラ共通で該当部位を完全に無効化します（左右ペア 8 部位は左右独立でミュート可）。グループの `Collider Parts` より優先され、Debug Lines からも非表示になります。 |
| **Surface Force** | `Off` / `Push` / `Pull` | `Off` | ○ | `Surface Collision` 時の軸方向強制押し出し方向。基本は `Off`。 |

---

## 6. `Grab` ウィンドウ（スカートつまみ上げ）

![Skirt Grab ウィンドウ](images/ui_grab.png)

4 スロット（既定：Slot 0 = 自キャラ左手、Slot 1 = 自キャラ右手、Slot 2/3 = `None`、アコーディオン式）。Studio では全スロットで自キャラ左右手・他キャラ左右手・Studio アイテム／フォルダ／FK ボーンを選択できます（Maker では自キャラ左右手のみ選択可、外部種別は Muted 表示）。

| パラメータ名 | 範囲 | 初期値 | Timeline `[O]` | 内容と値を変えたときの想定される動き |
|---|---|---|---|---|
| **Pick**（スロットヘッダ右） | Button | — | — | 現在の手位置（`Local Offset` 加算後）に最も近い裾ポイントを自動探索し、`Target Group`・`Chain Index`・`Depth Ratio`・`Anchors` へ書き込みます。衣装変更後の再アームも同時に解除します。 |
| **Target Group** | Dropdown（`Auto` / 各 `AllowGrab` グループ） | `Auto` | — | `Auto` は掴んだ瞬間に最寄りの `AllowGrab` グループを 1 つだけ解決し、ランタイム volatile（`_grabResolvedGroupId`）へ保持します（設定 XML へは書き戻しません）。特定グループを固定したい場合は明示選択します。 |
| **Bound instances** | 表示のみ | — | — | 現在そのスロットにバインドされているインスタンス数。`AllowGrab == true` のグループに属する全インスタンスが同時に掴まれます。 |
| **Enabled** | Toggle | `OFF` | ○ | スロットのつまみ ON/OFF。ON で第1層 Pin と第2層頂点つまみが有効になります。 |
| **Target Type** | Dropdown（None / Self L/R / Other Chara L/R / Studio Item） | Slot 0: Self L、Slot 1: Self R、他 None | — | 掴みターゲット種別。Studio では 6 種、Maker では Self 3 種のみ（外部種別は Muted 表示）。Other Chara L↔R 間の切替では Partner キーを保持し、それ以外の種別切替では外部 Key/SubPath をリセットしてロック解除します。 |
| **Partner / Object** | Dropdown ＋ Button（`[Pick Object]` `[×]`） | — | — | 他キャラ左右手では自キャラ以外の `OCIChar` を `#dicKey: 名前 (F/M)` でインライン列挙して選択、StudioItem では `#id: 名称`／`<Unassigned>`／`<Missing #id>` の読取専用表示と `[Pick Object]`・`[×]` を配置。`[×]` で外部参照を解除します。 |
| **Pick Object 待機捕捉** | Button / Esc キャンセル | — | — | `[Pick Object]` 待機中はバナーと強調 `[Picking... Esc]`／`[Cancel Pick]` を表示。3D ビューまたは Workspace で他キャラ・アイテム・フォルダ・FK ボーンをクリックすると捕捉し（自分自身のキャラは除外）、FK ボーンではルートからの相対パスを自動抽出します。別種の対象をクリックした場合は対応する Target Type へ自動切替されます。 |
| **FK SubPath / [Root]** | 相対パス表示 ＋ Button | — | — | StudioItem で FK ボーン等を指定した場合のルート Transform からの相対パス。`[Root]` でルート Transform（SubPath 空）へ戻ります。解決不能時は `<Missing bone: path>` を警告表示します。 |
| **Weight** | `0.0 .. 1.0` | `1.00` | ○ | つまみ引き寄せ率。`0` で完全に解放（重力で自然落下）、`0.2 → 0.5 → 1.0` と上げるにつれ手先へ滑らかに追随します。 |
| **Chain Index** | `-1 .. 63` | `-1` | ○ | 掴む放射チェーン番号。`-1` は `Weight > 0` の立ち上がり時に最寄りボーンを自動ロック。`0..63` の明示値（`Pick` 推奨）にするとシーク・録画でも同じ位置を再現します。グループ内でチェーン数が異なるインスタンスへは初期角度に基づくトポロジ写像が適用されます。 |
| **Depth Ratio** | `0.00 .. 1.00` | `0.85` | ○ | チェーンの掴み高さ（`0.00` = 可動根元、`1.00` = 裾先端）。低いとスカートの中腹を、高いと裾の端をつまみます。 |
| **Pinch Sharpness** | `0.0 .. 1.0` | `0.70` | — | 第2層（`Surface Deform` ON 時）の指先つまみ尖りの強さ。上げると指先がキュッと鋭く尖り、下げると第1層ボーンのみの丸い持ち上がりになります。 |
| **Offset X / Y / Z** | `-0.30 .. 0.30` | `0, 0, 0` | ○ (`Grab 1..4 Offset` Vector3) | 手の回転を基準とした掴み位置オフセット (m)。指と布の微細な位置ズレ調整用。 |
| **Grab Max Reach Scale** | `1.00 .. 1.30` | `1.05` | — | つまみで伸ばせる上限を、固定ルートからのチェーン静止長に対する倍率で指定します。届かない位置の目標は到達可能な位置へ補正されます。 |
| **Grab Spread Hops** | `0 .. 3` | `2` | — | 掴んだチェーンに追従する左右の隣接チェーン数。`0` は掴んだチェーンのみ、上げるほど広い範囲が一緒に持ち上がります。 |
| **Grab Release Hardness Scale** | `0.01 .. 1.00` | `0.15` | — | つまみ中に元形状復元力（`Hardness`）へ掛ける倍率。小さいほど硬いスカートでも大きくめくり上がります。 |
| **Grab Exclude Push Radius** | `0.00 .. 0.30` | `0.06` | — | つまみ点周辺で第2層パス 1（手コライダー押し込み）を除外する半径 (m)。掴んだ指が布を押し返してチラつくのを防ぎます。 |
| **Grab Max Vertex Offset** | `0.005 .. 0.200` | `0.06` | — | 第2層つまみアンカー頂点の最大移動量 (m)。`Surface Deform Max Offset` より大きく設定でき、指先への追従性を確保します。 |

---

## 7. `Settings`（設定）タブ（インターフェース・プリセット・グループ管理・キャラクター共通設定）

![Settings タブ - Create Preset / Physics Groups / Surface Deform](images/ui_main_settings_groups.png)

### Interface（インターフェース）

| 項目名 | 種類 / 選択肢 | 初期値 | 内容と想定される動き |
|---|---|---|---|
| **表示言語（Language）** | Dropdown（`自動` / `English (en)` / `日本語 (ja)` / 外部 JSON 言語） | `自動`（`auto`） | 全 4 ウィンドウ・ドロップダウン・Timeline `[O]` 表示名の言語を即時切り替えます（`自動` は OS 言語に追従）。BepInEx の F1 メニュー（`[UI] Language`）からも変更できます（F1 メニューの項目名・説明文は再起動後に反映）。 |
| **言語再読込（Reload Lang）** | Button | — | `BepInEx\config\SPCRSkirt\lang\`（または DLL と同じフォルダ内の `lang\`）に配置したカスタム言語 JSON ファイルを再起動なしで再読み込みします。 |
| **AutoTranslatorを除外（Block AutoTranslator）** | Toggle | `ON` | SPCR Skirt の各ウィンドウ描画中のみ `XUnity.AutoTranslator` の翻訳を一時停止し、誤訳・改行崩れ・未翻訳リクエスト集中によるエラーを抑止します。BepInEx の F1 メニューからも切り替え可能です。 |

### Create Preset（プリセット作成）

| 項目名 | 種類 | 内容と想定される動き |
|---|---|---|
| **Preset Name ＋ Save Preset** | TextField + Button | 現在選択中グループの有効物理設定を新規 XML プリセットとして保存します。保存されるのは `Basic` / `Advanced` の物理値だけです。キャラ共通の設定（`Grab`・`Surface Deform`・検出・コライダー）は既定値で書き出され、`Load` でも適用されません。同名の v13 プリセットなど読み込めないファイルへの上書きは拒否されるため、別名で保存してください。 |
| **プリセット削除（Dropdown ＋ `Delete` → `YES`/`NO`）** | Dropdown + Button | カスタムプリセットをインライン確認付きで削除します。内蔵 4 種（`MMDD_PleatedSkirt`, `MMDD_FlareSkirt`, `TightSkirt`, `SoftCloth`）は保護され削除不可です。 |
| **Restore Built-in** | Button | 欠けている内蔵プリセットを作成し、既存の v14 内蔵プリセットを初期値へ戻します。v13 形式のまま残っている内蔵プリセットは**スキップ**され、ステータス欄に表示されます（[v0.1.x からのプリセット更新](#v01x-からのプリセット更新) を参照）。 |

### Physics Groups（グループ管理）

| パラメータ名 | 範囲 / 選択肢 | 初期値 | 要 Rebuild | 内容と値を変えたときの想定される動き |
|---|---|---|---|---|
| **グループ一覧 / Display Name** | Text | — | — | グループの表示名。`GroupId` は `[` `]` 内に表示され、英数字と `_` のみ使用できます。 |
| **Preset** | 読取専用表示 | `(Default)` | — | 現在グループに適用されているプリセット名（個別編集済みは `(Modified)` / `Custom`）。適用は左ペイン `Edit` の Preset バーで行います。 |
| **Allow Grab** | Toggle | `OFF` | ○ | このグループを Grab 対象にするか。`OFF` のグループは掴まれません。 |
| **Surface Deform (L2)** | Toggle | `OFF` | ○ | このグループの第2層変形を有効にします。キャラ共通 `Enable Surface Deform` との **AND** で確定します。 |
| **Movable Limit Radius** | `OFF` / `ON` (`0.01..0.50 m`) | `OFF` | —（即時） | 各物理点を元アニメ姿勢からこの半径以内に拘束します（ゼロ GO 方式）。 |
| **Weight Cleanup（ウェイトクリーンアップ）** | `OFF` / `ON`（`0.05..1.00`、ON 初期値 `0.85`） | `OFF` | —（ドラッグ終了 / 0.15s デバウンス） | MOD 衣装の可動スカート頂点へ混在した素体ボーンウェイト（`cf_s_waist02` 等）をクローンメッシュ上で非破壊に減衰・再正規化し、布表面を SPCR 拘束ラインへ一致させます。Depth 0 は絶対保護され、Depth 1/2/3+ へ累乗カーブ（`s^2.5 / s^1.5 / s`）が掛かります。適用後の毎フレーム負荷は 0 ms です。非可読・破損メッシュはそのメッシュだけスキップされます。 |
| **Execution Order** | `Default` / `AfterDefault` | `Default` | ○ | 物理の実行順。干渉する他プラグインがある場合に `AfterDefault` へ送れます。 |
| **Delete** | Button | — | ○ | グループを削除します（既定グループ `skirt` は削除不可）。所属スロットと Grab スロットの `TargetGroupId` は OFF / 空へ倒されます。 |
| **Add Group** | Text + Button | — | ○ | 新しいグループを追加します。名前は英数字と `_` に正規化され、重複時はサフィックスが付きます。 |

### Surface Deform (Layer 2) [Character Global]

| パラメータ名 | 範囲 | 初期値 | Timeline `[O]` | 内容と値を変えたときの想定される動き |
|---|---|---|---|---|
| **Enable Surface Deform (Layer 2)** | Toggle | `OFF` | ○ | 第2層頂点変形の**キャラ共通ゲート**。グループ側の `Surface Deform (L2)` と AND で評価されます。 |
| **Surface Deform Margin** | `0.000 .. 0.015` | `0.003` | ○ | 体コライダー表面からの押し出し余裕 (m)。上げると太ももから少し余裕を持って離れ、下げると肌にピタッと沿います。 |
| **Surface Deform Max Offset** | `0.005 .. 0.080` | `0.035` | ○ | 1 頂点の最大変位量 (m)。大きくすると深い貫通や深い手の凹みまで対応しますが、大きすぎるとメッシュが伸びて見えます。 |
| **Surface Deform Smooth Passes** | `1 .. 6` | `3` | — | 接触境界のコタンジェント平滑化反復回数。増やすと凹みや押し出しの輪郭がなだらかになります（負荷増）。 |
| **Surface Deform Smooth Strength** | `0.0 .. 1.0` | `0.50` | — | 1 パスあたりの平滑化強度。低いと局所的でシャープ、高いと広範囲へ柔らかく馴染みます。 |
| **Surface Deform Return Speed** | `2.0 .. 30.0` | `12.0` | — | 手や脚が離れた後に元のメッシュ形状へ戻る指数減衰速度 (1/s)。低いと凹みが余韻を持ってゆっくり戻り、高いと即座に戻ります。 |
| **Surface Deform Update Tangents** | Toggle | `OFF` | — | 法線回転後に Tangent も Gram-Schmidt 再直交化します。`KKShadersPlus` 等の法線マップ・Tangent 依存シェーダーで陰影ズレが気になるときに ON にします。 |

### Detection & Tracking / Capture

![Settings タブ - Detection & Tracking / Capture](images/ui_main_settings_detection.png)

| パラメータ名 | 範囲 / 選択肢 | 初期値 | 要 Rebuild | 内容と想定される動き |
|---|---|---|---|---|
| **Include Top / Bot / Accessory** | Toggle | 全 `ON` | ○ | それぞれの衣装部位をスカート検出対象に含めるか。 |
| **Enable MOD Skirt Heuristic** | Toggle | `ON` | ○ | 独自ボーン名の MOD スカートを構造ヒューリスティックで自動検出するか。 |
| **Auto Trim Unweighted Tail Bones** | Toggle | `ON` | ○ | ウェイトの乗っていない末端余剰ボーンを自動カットするか。ミニスカ下が不自然に床へ当たる現象を防ぎます。 |
| **Auto Track Parent Bone Edits** | Toggle | `ON` | — | ABMX / BoneSlider / Timeline 等による親ボーン・体型ボーン変更を検知して制約長と共有コライダー（`RefitInPlace`）を自動追従させます。 |
| **MOD Min Radial Chains** | `2 .. 16` | `4` | ○ | MOD スカートと判定する最小放射チェーン数。これ未満の系統 B グループは既定 OFF（折りたたみ欄）へ回ります。 |
| **Excluded Bone Keywords** | CSV + `Apply` | **空** | ○ | 検出から手動除外するボーン名キーワード。誤検出防止は構造判定（アタッチ領域＋スケール正規化 3D 幾何＋既定 OFF）へ一本化しているため**既定は空**です。 |
| **Exact Capture Step (VideoExport)** | Toggle | `ON` | — | `VideoExport` 録画中（`Time.captureFramerate > 0`）に固定ステップでシミュレーションを進め、コマ落ちやフレームレート差のない決定論的な出力を得ます。 |

---

## 8. Main 下部 Debug バー ＆ `Debug & Info` ウィンドウ

![Debug & Info ウィンドウ](images/ui_debug.png)

| 項目名 | 内容と用途 |
|---|---|
| **Debug Lines / Selected Only**（Main 下部バー） | 選択キャラの拘束線とコライダーワイヤーを描画します（Mute 中部位は自動非表示）。<br>**白**: 頭 / **ピンク**: 首 / **紫**: 胸郭 / **濃ピンク**: 胸 / **明緑**: 肩 / **緑**: 上腕 / **青緑**: 前腕 / **アクア**: 手 / **シアン**: 腰・骨盤 / **橙**: 尻 / **黄**: 太もも / **マゼンタ**: 反転コライダー / **灰**: ふくらはぎ・その他。<br>`Selected Only` ON 時は選択中グループの拘束線・有効部位のみを描画します。 |
| **Performance (All Active SPCR)**（`Debug & Info` ウィンドウ） | 全 SPCR コントローラの処理時間（Last / Avg ms）、Tick 数、総ボーン数・コライダー数、`captureFramerate` を表示します。 |
| **Force Main-Thread (No JobSystem)** | 物理演算本体（`JobExecuteSimulation`）もメインスレッド実行へ切り替えるデバッグスイッチ（通常 OFF のままで問題ありません）。 |
| **Skip Initial Broadphase (P-2a)** / **Compact Active Colliders (P-2b)** | 第1層の軽量化。どちらも既定 `ON` です。性能比較や不具合の切り分け時のみ OFF にします。 |
| **Surface Deform (Layer 2)** | 第2層の処理時間（Last / Avg ms）、アクティブ頂点数、登録デフォーマ数、`Rest / Active / Settled / Suspended` の状態内訳を表示します。 |
| **Skip Unused Surface Build (P-3a)** / **Share Surface Collider Cache (P-3b)** | 第2層の軽量化。どちらも既定 `ON` です。性能比較や不具合の切り分け時のみ OFF にします。 |
| **Dump Skirt & Collider Info to Log** | 検出グループ、チェーン周回ソート結果、テレメトリ、コライダープール（23 部位）、Weight Cleanup 統計、第2層 `maxOffset`、Grab スロット状態、実行パイプライン状態を `BepInEx\config\SPCRSkirt\diagnostics.txt` とログへ書き出します。 |
| **Active Groups on Target** | 対象キャラで稼働中の全インスタンスの点数・トリム数・拘束数・コライダー数・Depth・ジョブテレメトリをカード表示します。 |

次の設定は BepInEx の F1 メニュー（ConfigurationManager）の `Debug` カテゴリにもあります。

| 設定名 | 既定 | 内容 |
|---|---|---|
| **Record L1 Diagnostics** | `OFF` | ダンプ用に第1層**と第2層**の処理時間・カウンタを記録します。F1 メニュー専用で、`Debug & Info` ウィンドウにはありません。 |
| **P-2a / P-2b / P-3a / P-3b** | `ON` | `Debug & Info` ウィンドウと同じ 4 つの軽量化トグルです。 |

各軽量化の内容とダンプの読み方は [基本動作解説 2.5](HOW_IT_WORKS.ja.md#25-軽量化と診断ダンプの見方) を参照してください。

---

## 9. 内蔵プリセット 4 種の比較

v0.2.0 で XPBD ソルバーに合わせて数値を調整し直しています。

| プリセット名 | `Hardness (R→T)` | `Resistance (R→T)` | `Horizontal Tension` | `Horizontal Compression` | `Shear Stiffness` | `Bending V / H` | `Horizontal Slack (R→T)` | `Ring Anti-Twist` | `Limit Angle` |
|---|---|---|---|---|---|---|---|---|---|
| **`MMDD_PleatedSkirt`** | `3.00 → 0.15` | `1.50 → 4.50` | `0.65` | `0.45` | `0.30` | `0.40 / 0.35` | `0 → 0.015` | `0.35` | `115°` |
| **`MMDD_FlareSkirt`** | `2.00 → 0.10` | `0.80 → 2.50` | `0.55` | `0.35` | `0.25` | `0.25 / 0.25` | `0 → 0.030` | `0.35` | `120°` |
| **`TightSkirt`** | `5.00 → 0.30` | `3.00 → 6.00` | `0.85` | `0.60` | `0.50` | `0.50 / 0.55` | `0 → 0.005` | `0.45` | `95°` |
| **`SoftCloth`** | `1.50 → 0.10` | `1.00 → 3.00` | `0.45` | `0.20` | `0.15` | `0.15 / 0.15` | `0 → 0.035` | `0.35` | `115°` |

4 種とも `SubSteps` は `2`、`Vertical Stiffness` は `1.00`、`Compute Shear` は ON です。`Relaxation` は `3`（`SoftCloth` のみ `2`）です。

- **`MMDD_PleatedSkirt`**: バランス型。プリーツの輪郭を保ちつつダンス・座位どちらにも自然に対応。
- **`MMDD_FlareSkirt`**: 軽快・広がり重視。ターンや風で裾が大きく翻るフレア・ロングスカート向け。
- **`TightSkirt`**: 張り・抑制重視。タイトスカートや制服の控えめな揺れ向け。
- **`SoftCloth`**: しっとり柔らかい布。ナイトドレスや薄手のワンピース向け。

### v0.1.x からのプリセット更新

v0.2.0 が読み込むのは `SchemaVersion = 14` のプリセットだけです。ソルバーのパラメータ構成が変わったため、v13 の値は変換されません。

- **未編集の内蔵プリセット**: v0.1.7 の初期内容と一致するファイルは、起動時に自動で v14 へ更新されます。
- **それ以外の v13 内蔵プリセット**: そのまま残り、`[v13]` と表示されます。`Restore Built-in` ではスキップされます。更新するには、v13 の XML を `BepInEx\config\SPCRSkirt\Presets\` の外へ移動してから、ゲームを再起動するか `Restore Built-in` を押してください。
- **自作プリセット**: そのまま残り、`[v13]` と表示されます。近い v14 内蔵プリセットを読み込んで調整し直し、別名で保存してください。
- **v13 プリセットを参照しているグループ**: v14 プリセットを読み込むまでは、キャラ共通の基本物理値で動作します。

---

## 10. 目的別クイック調整レシピ

- **スカートをふわっと柔らかく・風になびきやすくしたい**
  1. `Basic` タブ → `Horizontal Tension` を **`0.45 〜 0.55`** に下げる（`MMDD_FlareSkirt` / `SoftCloth` を読み込んで出発点にしても可）
  2. `Hardness Tip` を **`0.05 〜 0.15`**、`Resistance Tip` を `2.0 〜 3.5` に下げる
  3. 裾をさらに広げたい場合は `Advanced` タブ → `Horizontal Slack` の Tip を `0.030 〜 0.035` に上げる
- **座ったときスカートが太ももから浮きすぎる**
  1. `Colliders` ウィンドウ → `Global` → `Radius Offset` を **`-0.005 〜 -0.015`** に下げる
  2. `Basic` タブ → `Point Radius` を **`0.004 〜 0.006`**、`Colliders` ウィンドウ → `Global` → `Friction` を `0.02 〜 0.08` にして **`Settle`** を押す
- **太ももや尻が薄く貫通する／手を当てた凹みを出したい**
  1. `Settings` タブ → **`Enable Surface Deform (Layer 2)`** と対象グループの **`Surface Deform (L2)`** を ON にする（手・腕を当てたい場合は `Colliders` ウィンドウの **`Hand / Forearm Outer Push (L2)`** も ON）
  2. 押し出しが足りない場合は `Surface Deform Margin`（`0.004 〜 0.006`）や `Max Offset`（`0.045 〜 0.060`）を少し上げる
- **デバッグ拘束線は膝・太ももの外側なのに、布表面だけ内側へ沈んで貫通する（MOD ウェイト漏れ）**
  1. `Settings` タブ → `Physics Groups` で対象グループの **`Weight Cleanup`（ウェイトクリーンアップ）** を ON にする（初期値 `0.85`）
  2. まだ貫通が残る場合は立ちポーズのウエスト境界を確認しながら **`Cleanup Strength`（クリーンアップ強度）** を **`0.90 〜 1.00`** へ上げる
- **スカートが腰まわりにねじれる（フラフープ現象）**
  1. `Advanced` タブ → `Ring Anti-Twist` を **`0.40 〜 0.60`** に上げる（`Compute Shear` は既定の **ON** のままにする）
- **スカートをつまんで綺麗に持ち上げたい（動画・Timeline 向け）**
  1. `Settings` タブ → `Physics Groups` で対象グループの **`Allow Grab`** を ON にする
  2. キャラの手（または Studio で指定した他キャラの手・アイテム）を裾付近へ近づけ、`Grab` ウィンドウ → Slot 0 で **`Pick`** を押す
  3. `Enabled` ON、`Weight = 1.0` で追従確認後、Timeline で **`Weight`** の **`[O]`** ボタンを押して `0.0 → 1.0 → 0.0` のキーフレームを打つ
  4. 指先の尖りを出したい場合は `Enable Surface Deform`（＋グループの `Surface Deform (L2)`）を ON にして `Pinch Sharpness = 0.6 〜 0.8` に調整する
