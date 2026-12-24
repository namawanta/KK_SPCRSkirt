# KK_SPCRSkirt

**Language:** [English](README.md) | 日本語

**コイカツ！（KK）** および **コイカツ！サンシャイン（KKS）** 向けのスカート物理プラグイン（BepInEx 5）です。  
標準の揺れ表現では起きやすいスカートの割れ・脚の突き抜け・座りポーズでのめり込みを抑え、布らしい自然な揺れと接触表現を実現します。

---

## このプラグインで出来ること

- **自然で割れにくい布の揺れ（XPBD ソルバー）**
  - スカート全体をひと続きの XPBD 布シート（横張力／横圧縮・シアー・縦横曲げ・裾の遊びを独立制御）としてシミュレーションするため、ターンや座りポーズでの割れ・プルプル振動・脚の貫通を軽減します。
  - 標準スカートだけでなく MOD 衣装やアクセサリ（マント・リボン・1 本鎖アクセなど）にも対応し、グループ別の **Weight Cleanup（ウェイトクリーンアップ）** により MOD 衣装の素体ウェイト漏れも非破壊で補正できます。
- **手・腕・アイテムによる凹みと細かい貫通軽減（Surface Deform）**
  - 手や腕、他のキャラ、Studio のアイテムがスカートに触れたときに布が自然に凹む表現を追加できます。
  - 太ももや尻まわりのわずかな貫通もメッシュ単位で抑えられ、破損・非可読メッシュは事前検証で安全にスキップします。
- **スカートをつまんで持ち上げる（Skirt Grab）**
  - 自キャラの手だけでなく、他のキャラの手や Studio のアイテム・FK ボーンを使ってスカートの裾をつまみ上げられます（最大 4 箇所、二重スカートも横伝播付きでまとめて掴めます）。
- **パーツ別の物理グループ管理 ＆ 全身コライダー調整**
  - 衣装やアクセサリをグループ分けして、パーツごとに別の揺れ方やプリセットを適用できます。
  - キャラの体型に合わせて自動生成される全身コライダーも、プレビューを見ながら部位ごとの ON/OFF やサイズを細かく調整できます。
- **アニメーション連携 ＆ 自動保存**
  - Timeline（`[O]` ボタン）や VNGE Clip でのキーフレームアニメーション、VideoExport での録画に対応しています。
  - 設定は Studio シーンやキャラカード・コーデへ自動保存されるほか、XML ファイルでの書き出し／読み込みも可能です。
- **日本語・英語 UI 標準対応**
  - OS 言語に自動追従（`auto`）して日本語／英語を切り替えられるほか、`設定` タブや BepInEx の F1 メニューから手動切替・カスタム言語 JSON の追加ができます。`XUnity.AutoTranslator` による誤訳やエラーを抑止するガードも内蔵しています。

![メインウィンドウ（Basic タブ）](docs/images/ui_main_basic.png)

---

## インストール

お使いのゲームに対応する DLL を、ゲームフォルダ内の `BepInEx\plugins\` に配置してください。

- **コイカツ！（KK）**: `KK_SPCRSkirt.dll`
- **コイカツ！サンシャイン（KKS）**: `KKS_SPCRSkirt.dll`

---

## 基本的な操作方法

### まずは動かしてみる

1. キャラを選択した状態で **`LeftAlt + S`** を押して設定ウィンドウを開きます（キーは BepInEx 設定の `Toggle Window Key` で変更できます）。
2. ウィンドウ左上のトグルスイッチを **ON** にすると、そのキャラのスカートが SPCR 物理に切り替わります。
3. 左ペイン **`Edit`** タブ上部の **`Preset`** から好みの質感（`MMDD_PleatedSkirt` / `MMDD_FlareSkirt` / `TightSkirt` / `SoftCloth`）を選び、**`Load`** を押すと手早く調整を始められます。
4. 右ペイン **`Basic`** タブで揺れの硬さ・重さ・風などを好みに合わせて調整します。座りポーズなどで初期位置がめり込んでいる場合は、右ペイン上部の **`Settle`** を押すと太ももの上へ整列します。

### よく使う機能

- **MOD 衣装やアクセサリを対象に追加・グループ分けする**
  - 左ペインの **`Assign`** タブから、未割り当ての衣装・アクセサリをグループへ追加できます。
  - 別々の揺れ方をさせたい場合は、右ペイン **`Settings`** タブの `Physics Groups` から新しいグループを作成します。
- **手やアイテムの凹み・細かい貫通軽減を使う（Surface Deform）**
  - 右ペイン **`Settings`** タブで **`Enable Surface Deform (Layer 2)`** を ON にし、あわせて対象グループの **`Surface Deform (L2)`** も ON にします。
- **コライダーを調整する**
  - 左ペイン下部の **`Colliders`** ボタンで専用ウィンドウを開き、部位ごとの ON/OFF やサイズ・位置、左右別 Mute を調整できます。
  - メインウィンドウ下部の **`Debug Lines`** を ON にすると、コライダーや拘束線を 3D 画面上で確認できます。
- **スカートをつまみ上げる（Skirt Grab）**
  1. 右ペイン **`Settings`** タブの `Physics Groups` で、対象グループの **`Allow Grab`** を ON にします。
  2. 左ペイン下部の **`Grab`** ボタンで専用ウィンドウを開き、使いたいスロット（Slot 0〜3）を展開します。
  3. キャラの手（Studio では他キャラの手やアイテムも指定可能）をスカートの裾に近づけて **`Pick`** を押し、**`Enabled`** を ON にすると手先に合わせて持ち上がります。
- **Timeline でアニメーションさせる**
  - Timeline 導入環境では、対応項目の右端に **`[O]`** ボタンが表示されます。ボタンを押した項目だけが Timeline の追加候補に現れるため、そのままトラックを追加してキーフレームを打てます。
- **設定の保存・共有**
  - Studio のシーン保存やキャラカード／コーデ保存を行うと、設定も自動で一緒に保存されます（シーン保存が最優先されます）。
  - ウィンドウ右上の **`Export`** / **`Import`** から、1 キャラ分の設定を XML ファイルとして保存・読み込みすることもできます。

| Colliders ウィンドウ | Skirt Grab ウィンドウ |
|---|---|
| ![Colliders ウィンドウ](docs/images/ui_colliders.png) | ![Skirt Grab ウィンドウ](docs/images/ui_grab.png) |

### UI 操作のコツ

- スライダー右側の数値欄は直接キーボード入力に対応しています。
- マウスホイール（左右チルトホイール対応）で数値を増減できます（**`Shift`** で微調整、**`Ctrl`** で大きく調整）。
- 各項目やセクション右上の **`[C]`**（コピー）/ **`[P]`**（ペースト）/ **`[R]`**（リセット）で値の複製や初期化ができます。
- ウィンドウ上部の **`ダーク` / `ライト`**（`Dark` / `Light`）ボタンで見た目のテーマを切り替えられます。
- 表示言語（`自動` / `English (en)` / `日本語 (ja)`）および **`AutoTranslatorを除外`** は、**`設定`（`Settings`）タブ** の `インターフェース` カードまたは BepInEx の F1 メニューから切り替えられます。

---

## 設定・プリセットの保存場所（KK / KKS 共通）

- **BepInEx 設定ファイル**: `BepInEx\config\spcr.skirt.cfg`
- **内蔵／ユーザープリセット**: `BepInEx\config\SPCRSkirt\Presets\`
- **カスタム言語 JSON（任意）**: `BepInEx\config\SPCRSkirt\lang\`（または DLL と同じフォルダ内の `lang\`）
- **XML エクスポート既定先**: `BepInEx\config\SPCRSkirt\Exports\`（`Export` / `Import` で前回フォルダを記憶）
- **診断ログ出力先**: `BepInEx\config\SPCRSkirt\diagnostics.txt`

### v0.1.x から v0.2.0 へ更新する場合

布ソルバーを XPBD へ刷新したため、設定形式が `SchemaVersion 13` から `14` に変わりました。v13 の設定は**自動変換されません**。

- **シーン・キャラカード・コーデ**: v13 の設定は適用されず、該当キャラの SPCR Skirt は初期値・OFF の状態で始まります。元データは、そのキャラで SPCR Skirt を ON にする・設定を変更する・XML をインポートする・プリセットを読み込む、のいずれかを自分で行うまで保持されます。操作後に保存すると新しい v14 設定へ置き換わるため、元データを残したい場合は別名で保存してください。
- **プリセット**: v0.1.7 の初期内容と一致する内蔵プリセットは、起動時に自動で更新されます。それ以外の v13 プリセットは変更されず、`[v13]` と表示されます。`Restore Built-in`（内蔵プリセットを復元）でも上書きされないため、[v0.1.x からのプリセット更新](docs/PARAMETERS_REFERENCE.ja.md#v01x-からのプリセット更新) の手順で更新してください。
- **再設定**: v14 プリセットを読み込み、必要に応じて調整してから、シーン・カード・プリセットを保存し直してください。

---

## 不具合・エラー報告について

不具合を報告される際は、以下の情報を添えていただけると原因の特定と修正がスムーズになります。

- **環境**: ゲーム（KK / KKS）、モード（Main / Maker / CharaStudio / VR）、プラグインのバージョン
- **再現手順**: どのような操作を行うと発生するか（着替え、プリセット読込、`Settle` / `Rebuild`、Grab `Pick`、シーン保存／読込など）
- **期待する動作と実際の動作**: 本来どうなってほしいか、実際にどうなったか
- **ログファイル**: 現象を再現した後の `BepInEx\LogOutput.log`
- **あると助かる情報**:
  - `Debug & Info` ウィンドウの **`Dump Skirt & Collider Info to Log`** で出力される `BepInEx\config\SPCRSkirt\diagnostics.txt`（動作が重い場合は、先に [診断の記録手順](docs/HOW_IT_WORKS.ja.md#25-軽量化と診断ダンプの見方) を行ってください）
  - 再現時のスクリーンショットや、問題が起きている設定の Export XML
  - 関連しそうな MOD・衣装構成や、導入中の主要プラグイン（`IllusionFixes`、`KKABMX`、`MoreAccessories`、`Timeline`、`VideoExport`、`VNGE`、`StudioSoftBody` など）

---

## 動作環境・導入要件

| 項目 | KK (`KK_SPCRSkirt.dll`) | KKS (`KKS_SPCRSkirt.dll`) |
|---|---|---|
| **対象ゲーム** | コイカツ！（KK）本体・VR・CharaStudio | コイカツ！サンシャイン（KKS）本体・VR・CharaStudio |
| **OS** | Windows | Windows |

### 必須プラグイン

本プラグインの動作には、お使いのゲーム向けの以下が必要です（HF Patch 等に通常含まれています）。

| プラグイン | 必須バージョン等 | 役割 |
|---|---|---|
| **BepInEx 5**（HarmonyX 同梱） | `5.x`（Mono 版） | プラグインローダーおよびフック基盤 |
| **IllusionModdingAPI (`KKAPI` / `KKSAPI`)** | **`1.45` 以上** | キャラ／シーン拡張、Studio 保存連携、Timeline 連携 API |
| **BepisPlugins (`ExtensibleSaveFormat`)** | KK 版 / KKS 版 | キャラカード・コーデ・Studio シーンへの自動保存 |

### 任意連携・共存プラグイン（未導入でも動作可能）

| プラグイン | 連携・共存内容 |
|---|---|
| **Timeline** | 導入時のみ UI に `[O]` ボタンが表示され、Grab・風・重力・BlendRatio・Surface Deform などをキーフレーム補間できます |
| **VideoExport** | 録画時（`Exact Capture Step` ON）にフレームレート差のない安定したシミュレーション結果を得られます |
| **VNGE（VNAnime2 / Clip2）** | VNGE 標準の `Generic Component Tracker (GCT)` 経由でキーフレーム補間に対応します |
| **ABMX（`KK_ABMX`）** | 体型・ボーンの変更を自動検知してコライダーや制約長を追従させます |
| **MoreAccessories** | 拡張アクセサリスロット（20 枠超）の衣装・アクセサリも自動で検出します |
| **KKShadersPlus** | `Surface Deform Update Tangents` を ON にすることで法線マップ等の陰影品質を保ちます |
| **StudioSoftBody** | 同一 `SkinnedMeshRenderer` 上のメッシュ所有権競合を自動検知し、第1層を維持したまま第2層・Weight Cleanup のみ安全に休止／スキップして共存します（ワンピース一体メッシュ等の詳細は [`docs/HOW_IT_WORKS.ja.md`](docs/HOW_IT_WORKS.ja.md) を参照） |
| **IllusionFixes** | 衣装差し替え時の動作と協調して安全に動作します |
| **XUnity.AutoTranslator** | 内蔵の IMGUI ガード（`AutoTranslatorを除外`、既定 ON）により、SPCR Skirt ウィンドウの誤訳・改行崩れ・大量未翻訳リクエストによるエラーを抑止します |

---

## 詳細ドキュメント

仕組みの技術解説や全パラメーターの一覧は `docs/` 配下をご覧ください。

| ドキュメント | 内容 |
|---|---|
| [`docs/HOW_IT_WORKS.ja.md`](docs/HOW_IT_WORKS.ja.md) | 対象衣装・ボーンの選ばれ方、二層物理の仕組み、コライダー、Grab、Timeline / VNGE 連携、保存仕様の詳細解説 |
| [`docs/PARAMETERS_REFERENCE.ja.md`](docs/PARAMETERS_REFERENCE.ja.md) | 全パラメーターの名前・範囲・初期値・動き、内蔵プリセット比較、目的別の調整レシピ |
| [`docs/REFERENCES.ja.md`](docs/REFERENCES.ja.md) | 参考とした技術・物理エンジン・アルゴリズム・関連プラグインへのリンク一覧 |

---

## ソースからのビルド（開発者向け）

.NET SDK 環境があれば、参照アセンブリを NuGet から自動取得するためローカルのゲームパス設定なしでビルドできます。

```powershell
dotnet build src/KK_SPCRSkirt/KK_SPCRSkirt.csproj -c Release
dotnet build src/KKS_SPCRSkirt/KKS_SPCRSkirt.csproj -c Release
dotnet run --project tests/SkirtSurfaceSolverTests/SkirtSurfaceSolverTests.csproj -c Release
```

---

## ライセンス

- 本リポジトリのコードは **MIT License**（[`LICENSE`](LICENSE)）の下で公開されています。
- サードパーティ表記および参照アルゴリズムの一覧は [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md) をご覧ください。
