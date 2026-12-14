# KK_SPCRSkirt

**コイカツ！（Koikatu / KK）** および **コイカツ！サンシャイン（Koikatsu Sunshine / KKS）** の両対応二層ハイブリッド・スカート物理プラグイン（BepInEx 5）です。
バニラの `DynamicBone` ベースで制御されるスカートを **第1層：SPCR ボーン物理（`SPCRJointDynamics` ベース）** と **第2層：逆スキニング頂点変形（`Surface Deform`）** の二層構造へ置き換え、高品位な揺れ・脚貫通の軽減・手や腕による局所的な凹み・スカートつまみ上げ（Grab）・Timeline / VNGE Clip 連携を実現します。

---

## 主な機能

- **第1層：SPCR ボーン物理**
  - バニラ標準スカート（`cf_j_sk_*` / 男性の `cm_j_sk_*`）および独自ボーン構成の MOD スカート・独立アクセサリ（1 本鎖アクセ含む）を自動検出し、円周ループ拘束・面衝突（`Surface Collision`）・めくれ防止角度制限・移動制限半径（`Movable Limit Radius`）・ポーズ急変時の自動整列（`Auto Settle`）で安定シミュレーション。
  - 体・頭メッシュ表面から全身 23 部位（`Head` / `Neck` / `Chest` / `BustL/R` / `ShoulderL/R` / `UpperArmL/R` / `ForearmL/R` / `HandL/R` / `UpperWaist` / `Waist` / `Pelvis` / `ButtL/R` / `ThighL/R` / `CalfL/R` / `Floor`）の共有コライダープールを自動フィット生成し、14 部位個別チューニング（`Radius` / `Length` / `Offset X,Y,Z`・左右別 `Mute L/R`）に対応。
  - **物理グループ管理 ＆ 4 ウィンドウ UI**: モード 3 択を廃止し、ユーザー管理の物理グループ（未所属＝OFF）へ一本化。メインウィンドウ（左ペイン `Edit` / `Assign` 2 タブ＋検索フィルタ＋衣装／アクセ名表示＋選択スロット XYZ ギズモ、右ペイン `Basic` / `Advanced` / `Settings` 3 タブ、下部 13 色デバッグバー）と、独立サブウィンドウ 3 枚（`Colliders`〔T-Pose プレビュー付〕 / `Grab` / `Debug & Info`）で快適に操作できます。
  - `MoreAccessories` の非同期スロット生成には最大 2 秒の readiness リトライで追従します。
- **第2層：Surface Deform（頂点メッシュ変形）**
  - 確定した第1層ボーン姿勢から、厳密テーパードカプセル SDF（`sdRoundCone`）と逆スキニングにより、体幹・脚からの微小貫通押し出しと、手・前腕・他キャラ・Studio アイテムによる局所的な凹みを 0 フレーム遅延で適用。
  - 表裏ゼロ厚みメッシュの法線保護・裏地ペア追従・BlendShape 対応・マルチスレッド並列化・`StudioSoftBody` 競合自動回避。
- **スカートつまみ上げ（Skirt Grab）**
  - 第1層ボーン Pin（`Hardness` / `LimitAngle` 緩和＋到達距離クランプ）と第2層頂点つまみ尖りを組み合わせ、自キャラの左手・右手でスカート裾をつまんで持ち上げ可能（4 スロット制、グループ単位で二重スカートも同時掴み対応、Phase 1 完了）。
  - `Pick` ボタンで現在の手位置から最寄りの裾位置を確定でき、Timeline シークや `VideoExport` 再録画でも同じ位置を再現。衣装変更時は誤掴み防止のため自動抑止。
- **アニメーション連携・保存**
  - **Timeline**: `MaterialEditor` / `ComponentUtil` と同じ **`[O]` ボタン** によるオンデマンド送出方式に対応（ゼロ GC 型別補間・`phys.*` グループ単位対応）。
  - **VNGE Clip（VNAnime2 / Clip2）**: VNGE 標準の `Generic Component Tracker (GCT)` 経由でキーフレーム補間に対応。
  - **自動保存**: Studio シーン保存（最優先）・キャラカード／コーデ保存に自動対応。ネイティブファイルダイアログによる XML エクスポート／インポートやグループ単位プリセットも搭載。

---

## 動作環境

| 項目 | KK (`KK_SPCRSkirt.dll`) | KKS (`KKS_SPCRSkirt.dll`) |
|---|---|---|
| **対象ゲーム** | コイカツ！（Koikatu / KK）本体・VR・CharaStudio | コイカツ！サンシャイン（KKS）本体・VR・CharaStudio |
| **エンジン / ランタイム** | Unity `5.6.2f1` (Mono / `.NET Framework 3.5`) | Unity `2019.4.9f1` (Mono / `.NET Framework 4.6`) |
| **OS** | Windows（左右チルトホイール連携に Win32 `WM_MOUSEHWHEEL` を使用） | Windows（同左） |

### 必須プラグイン

本プラグインを動作させるには、各ゲーム向けに以下のプラグインが導入されている必要があります（HF Patch 等に通常含まれています）。

| プラグイン | 必須バージョン等 | 入手先リンク | 役割 |
|---|---|---|---|
| **BepInEx 5**（HarmonyX / `0Harmony` 同梱） | `5.x`（Mono 版） | https://github.com/BepInEx/BepInEx | プラグインローダーおよび Harmony パッチ基盤 |
| **IllusionModdingAPI (`KKAPI` / `KKSAPI`)** | **`>= 1.45`**（`[BepInDependency]` 指定） | https://github.com/IllusionMods/IllusionModdingAPI | キャラ／シーン拡張コントローラ、Studio 保存連携、`TimelineCompatibility` API |
| **BepisPlugins (`ExtensibleSaveFormat`)** | KK 版 / KKS 版 | https://github.com/IllusionMods/BepisPlugins | キャラカード・コーデ・Studio シーンへの設定自動保存 |

### 任意連携・共存プラグイン（未導入でも動作可能）

| プラグイン | 入手先リンク | 連携・共存内容 |
|---|---|---|
| **Timeline** (`IllusionMods/HSPlugins`) | https://github.com/IllusionMods/HSPlugins | 導入時のみ UI に `[O]` ボタンが表示され、Grab・風・重力・BlendRatio・Surface Deform 等をキーフレーム補間可能 |
| **VideoExport** (`IllusionMods/HSPlugins`) | https://github.com/IllusionMods/HSPlugins | `Exact Capture Step` により `Time.captureFramerate > 0` 時の固定ステップ決定論シミュレーションに対応 |
| **VNGE（VNAnime2 / Clip2）** | （Studio 向け Python 拡張環境） | `SpcrSkirtCharaController` の公開プロパティを `Generic Component Tracker (GCT)` で追跡し、Clip2 で補間可能 |
| **ABMX (`KK_ABMX`)** | https://github.com/ManlyMarco/ABMX | 親ボーン・体型ボーンの Scale / Position 変更を自動検知し、制約長・`BodyMesh` コライダーを再追従。極端な非均一スケールでも第2層逆スキニングが破綻しないよう Tikhonov 正則化を内蔵 |
| **KKShadersPlus** | https://github.com/xukmi/KKShadersPlus | `Surface Deform Update Tangents` を ON にすることで Tangent 依存シェーダーの陰影品質を維持 |
| **StudioSoftBody** | https://github.com/yuricorga/StudioSoftBody | 同一メッシュに対する外部クローン（`"[soft body"` / `"[C2 external"`）を毎フレーム監視し、競合検知時は第2層のみ安全休止して共存 |
| **IllusionFixes** | https://github.com/IllusionMods/IllusionFixes | 衣装差し替え時の `Null Checks` 等の動作と協調し、破棄済みボーンによる例外を防御 |

---

## インストールと基本操作

1. CharaStudio / ゲーム本体を終了します。
2. 対象ゲームに応じた DLL（KK 向け `KK_SPCRSkirt.dll` または KKS 向け `KKS_SPCRSkirt.dll`）をゲームフォルダ内の `BepInEx\plugins\` に配置します。
3. ゲームを起動し、キャラを選択した状態で **`LeftAlt + S`**（BepInEx 設定の `Toggle Window Key` で変更可）を押して設定ウィンドウを開きます。
4. ウィンドウ左上のトグル（**Enable SPCR Skirt**）を ON にすると、対象キャラのスカートが SPCR 物理へ切り替わります。
   - 左ペイン `Edit` タブ上部の **`Preset`** から用途に合ったプリセット（`MMDD_PleatedSkirt` 等）を選んで `Load` を押すと素早く調整を始められます。
   - 手・前腕の凹みや脚の微小貫通をさらに抑えたい場合は `Settings` タブの **`Enable Surface Deform (Layer 2)`**（および各グループの `Surface Deform (L2)`）を ON にします。

### 設定・プリセットの保存場所（KK / KKS 共通）

- BepInEx 設定ファイル: `BepInEx\config\spcr.skirt.cfg`
- 内蔵／ユーザープリセット: `BepInEx\config\SPCRSkirt\Presets\`
- XML 手動エクスポート既定先: `BepInEx\config\SPCRSkirt\Exports\`（ヘッダの `Export` / `Import` ダイアログで前回フォルダを記憶）
- 診断ログ出力先: `BepInEx\config\SPCRSkirt\diagnostics.txt`

### ソースからのビルド（.NET SDK）

NuGet（`IllusionMods` / `nuget.org`）から参照アセンブリを自動取得するため、ローカルのゲームパス設定なしでビルドできます。

```powershell
dotnet build src/KK_SPCRSkirt/KK_SPCRSkirt.csproj -c Release
dotnet build src/KKS_SPCRSkirt/KKS_SPCRSkirt.csproj -c Release
dotnet run --project tests/SkirtSurfaceSolverTests/SkirtSurfaceSolverTests.csproj -c Release
```

---

## ライセンス

- 本リポジトリのコードは **MIT License**（[`LICENSE`](LICENSE)）の下で公開されています。
- サードパーティ表記および参照アルゴリズムの一覧は [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md) をご覧ください。

---

## ドキュメント一覧

| ドキュメント | 内容 |
|---|---|
| [`docs/HOW_IT_WORKS.md`](docs/HOW_IT_WORKS.md) | 対象オブジェクト・ボーンの選ばれ方、二層アーキテクチャ、コライダー、つまみ上げ（Grab）、Timeline / VNGE Clip 連携、保存仕様の基本動作解説 |
| [`docs/PARAMETERS_REFERENCE.md`](docs/PARAMETERS_REFERENCE.md) | 全パラメーターの名前・範囲・初期値・内容・想定される動き、操作方法、内蔵プリセット比較、目的別調整レシピ |
| [`docs/REFERENCES.md`](docs/REFERENCES.md) | 本プラグインの設計・実装にあたり参考とした物理エンジン、数理アルゴリズム、既存プラグインへのリンク一覧 |
