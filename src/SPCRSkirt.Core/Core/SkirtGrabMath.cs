using System;
using System.Collections.Generic;

namespace SPCRSkirt.Core
{
    /// <summary>Grab スロットの解決モード。Pick 時の基準からチェーン・深度がどう変わったかで分類する。</summary>
    public enum SkirtGrabSlotMode
    {
        /// <summary>最近傍へ自動追従する。</summary>
        Auto = 0,
        /// <summary>チェーンと深度がともに Pick 時の基準と一致する。</summary>
        ExactPickAnchor = 1,
        /// <summary>チェーンは基準と同じで、深度だけが変更されている。</summary>
        DepthOnlyEdited = 2,
        /// <summary>チェーンが基準から変更されている、または有効な基準がない。</summary>
        ChainEdited = 3,
        /// <summary>チェーン番号が無効。</summary>
        InvalidChain = 4
    }

    /// <summary>Grab スロットを解決できなかった理由。</summary>
    public enum SkirtGrabUnresolvedReason
    {
        /// <summary>失敗なし。</summary>
        None = 0,
        /// <summary>チェーン番号が有効範囲または構築済み本数を外れている。</summary>
        OutOfRangeChain = 1,
        /// <summary>掴める可動ポイントがない。</summary>
        NoMovablePoint = 2,
        /// <summary>Pick 元の実体を一意に決められず、再 Pick が必要。</summary>
        AmbiguousOriginRePickRequired = 3,
        /// <summary>スロットの合併・分割で Pick 元との対応が崩れ、再 Pick が必要。</summary>
        MergedOrSplitRePickRequired = 4,
        /// <summary>チェーン配置が退化しており、有効な偏角が得られない。</summary>
        DegenerateGeometry = 5,
        /// <summary>対象グループが存在しない、または Grab が許可された実体がない。</summary>
        GroupDisallowedOrMissing = 6
    }

    /// <summary>Pick したポイントを保存できなかった理由。None 以外の間は、そのスロットの Grab を適用しない。</summary>
    public enum SkirtGrabPickFailure
    {
        /// <summary>失敗なし。</summary>
        None = 0,
        /// <summary>代表の枝から外れたポイントで、チェーン番号を逆引きできない。</summary>
        ChainUnmapped = 1,
        /// <summary>掴めないポイント、または構築済みの範囲外。</summary>
        InvalidPoint = 2,
        /// <summary>チェーン番号が、保存できる上限の 63 を超えている。</summary>
        ChainLimitExceeded = 3
    }

    /// <summary>チェーン番号入力の検査結果。</summary>
    public enum SkirtGrabChainInputStatus
    {
        /// <summary>Auto として受理。</summary>
        AcceptedAuto = 0,
        /// <summary>手動指定として受理。</summary>
        AcceptedManual = 1,
        /// <summary>設定可能範囲（0..63）外のため拒否。</summary>
        RejectedOutOfDomain = 2,
        /// <summary>構築済みチェーン本数を超えるため拒否。</summary>
        RejectedExceedsBuiltCount = 3,
        /// <summary>指定チェーンに可動ポイントがないため拒否。</summary>
        RejectedNoMovablePoint = 4
    }

    /// <summary>
    /// Unity 非依存の 3x4 アフィン変換行列（<c>W.worldToLocalMatrix</c> 相当）。
    /// C1: 共通腰基準ローカル XZ 投影・特異スケール検出・オフライン検証用。
    /// </summary>
    public struct SkirtMatrix3x4
    {
        /// <summary>1 行目の成分（<c>M03</c> は X の平行移動）。</summary>
        public float M00, M01, M02, M03;
        /// <summary>2 行目の成分（<c>M13</c> は Y の平行移動）。</summary>
        public float M10, M11, M12, M13;
        /// <summary>3 行目の成分（<c>M23</c> は Z の平行移動）。</summary>
        public float M20, M21, M22, M23;

        /// <summary>左上 3x3 部分の行列式を倍精度で求める。</summary>
        public double Determinant3x3()
        {
            double a00 = M00, a01 = M01, a02 = M02;
            double a10 = M10, a11 = M11, a12 = M12;
            double a20 = M20, a21 = M21, a22 = M22;
            return a00 * (a11 * a22 - a12 * a21)
                 - a01 * (a10 * a22 - a12 * a20)
                 + a02 * (a10 * a21 - a11 * a20);
        }

        /// <summary>全成分が有限で、行列式の絶対値が <see cref="SkirtGrabMath.MinMatrixDeterminant"/> 以上か。</summary>
        public bool IsValidNonSingular()
        {
            if (!SkirtGrabMath.IsFinite(M00) || !SkirtGrabMath.IsFinite(M01) || !SkirtGrabMath.IsFinite(M02) || !SkirtGrabMath.IsFinite(M03) ||
                !SkirtGrabMath.IsFinite(M10) || !SkirtGrabMath.IsFinite(M11) || !SkirtGrabMath.IsFinite(M12) || !SkirtGrabMath.IsFinite(M13) ||
                !SkirtGrabMath.IsFinite(M20) || !SkirtGrabMath.IsFinite(M21) || !SkirtGrabMath.IsFinite(M22) || !SkirtGrabMath.IsFinite(M23))
            {
                return false;
            }
            double det = Determinant3x3();
            return !double.IsNaN(det) && !double.IsInfinity(det) && Math.Abs(det) >= SkirtGrabMath.MinMatrixDeterminant;
        }

        /// <summary>点を平行移動込みで変換する。</summary>
        public void MultiplyPoint3x4(float px, float py, float pz, out float lx, out float ly, out float lz)
        {
            lx = M00 * px + M01 * py + M02 * pz + M03;
            ly = M10 * px + M11 * py + M12 * pz + M13;
            lz = M20 * px + M21 * py + M22 * pz + M23;
        }

    }

    /// <summary>
    /// 構築済みチェーン（<c>_RefChildPoint</c> 経路上のみ）のワールド座標供給インターフェース。
    /// 構造体実装によりボクシング・GC ゼロで Build 時とオフラインテストから共用する。
    /// </summary>
    public interface ISkirtGrabChainPointSource
    {
        /// <summary>指定チェーンの経路上にあるポイント数を返す。</summary>
        int GetChainPathLength(int chainIndex);
        /// <summary>指定チェーン・深さのポイントのワールド座標を取得する。取得できなければ false。</summary>
        bool TryGetChainPointWorldPosition(int chainIndex, int depthIndex, out float wx, out float wy, out float wz);
    }

    /// <summary>
    /// 代表選択・手動解決・診断で共用するインスタンス観測ビュー（値型・LateUpdate ゼロ GC）。
    /// </summary>
    public struct SkirtGrabInstanceView
    {
        /// <summary>代表スロットキー。</summary>
        public string SlotKey;
        /// <summary>所属スロット集合から構築した代表元キー（<see cref="SkirtGrabMath.BuildOriginSlotKey"/>）。</summary>
        public string OriginSlotKey;
        /// <summary>実体に含まれる全スロットキー。</summary>
        public IList<string> SlotKeys;
        /// <summary>所属する物理グループ ID。</summary>
        public string PhysicsGroupId;
        /// <summary>所属グループで Grab が許可されているか。</summary>
        public bool AllowGrab;
        /// <summary>系統 A（体側共用スカート）の実体か。</summary>
        public bool IsSharedBody;
        /// <summary>構築済みチェーン本数。</summary>
        public int BuiltChainCount;
        /// <summary>チェーン配置のトポロジ。</summary>
        public SkirtChainTopology Topology;
        /// <summary>各チェーンの初期偏角（ラジアン、腰ローカル）。</summary>
        public float[] InitialAnglesRad;
        /// <summary>各チェーンの初期偏角が有効か。</summary>
        public bool[] InitialAnglesValid;
        /// <summary>ターゲットに最も近いポイントのインデックス（未計算・該当なしは -1）。</summary>
        public int NearestPointIndex;
        /// <summary>最近傍ポイントまでの距離の 2 乗。</summary>
        public float NearestDistanceSq;
    }

    /// <summary>保存済みアンカーの値型ビュー（LateUpdate ゼロ GC）。</summary>
    public struct SkirtGrabAnchorView
    {
        /// <summary>アンカーが属するスロットキー。</summary>
        public string SlotKey;
        /// <summary>アンカーのチェーン番号（解決不能は -1）。</summary>
        public int ChainIndex;
        /// <summary>アンカーの深度比（0..1）。</summary>
        public float DepthRatio;
    }

    /// <summary>生存中 Rebuild での原根対応引き直し用インスタンス記述子。</summary>
    public sealed class SkirtLiveInstanceDescriptor<TBone> where TBone : class
    {
        /// <summary>代表スロットキー。</summary>
        public string SlotKey = string.Empty;
        /// <summary>代表元キー。</summary>
        public string OriginSlotKey = string.Empty;
        /// <summary>実体に含まれる全スロットキー。</summary>
        public IList<string> SlotKeys;
        /// <summary>所属する物理グループ ID。</summary>
        public string PhysicsGroupId = string.Empty;
        /// <summary>所属グループで Grab が許可されているか。</summary>
        public bool AllowGrab;
        /// <summary>系統 A（体側共用スカート）の実体か。</summary>
        public bool IsSharedBody;
        /// <summary>チェーン番号順に並べた、複製前の元のチェーン根。</summary>
        public TBone[] OriginalChainRoots;
    }

    /// <summary>生存中 Rebuild 前後のスロット状態（純 C# で原根引き直しを完結させるための転送データ）。</summary>
    public sealed class SkirtLiveGrabSlotState
    {
        /// <summary>対象グループ ID（空文字は未指定）。</summary>
        public string TargetGroupId = string.Empty;
        /// <summary>現在のチェーン番号。</summary>
        public int ChainIndex = SkirtGrabMath.AutoChainIndex;
        /// <summary>Pick 時の基準チェーン番号。</summary>
        public int PickChainIndex = SkirtGrabMath.UnsetPickChainIndex;
        /// <summary>Pick 元の代表元キー。</summary>
        public string PickOriginSlotKey = string.Empty;
        /// <summary>Pick 時の基準深度比。</summary>
        public float PickDepthRatio = 0.85f;
        /// <summary>現在の深度比。</summary>
        public float DepthRatio = 0.85f;
        /// <summary>実体ごとの保存済みアンカー。</summary>
        public readonly List<SkirtGrabAnchorView> Anchors = new List<SkirtGrabAnchorView>();
    }

    /// <summary>生存中 Rebuild 直前に採取した原根スナップショット。</summary>
    public sealed class SkirtLiveGrabSlotSnapshot<TBone> where TBone : class
    {
        /// <summary>引き直しに使えるスナップショットを採取できたか。</summary>
        public bool HasValidSnapshot;
        /// <summary>Pick 時の基準チェーンに対応する元のチェーン根。</summary>
        public TBone PickOriginBone;
        /// <summary>現在のチェーンに対応する元のチェーン根。</summary>
        public TBone CurrentChainBone;
        /// <summary>採取時に解決した対象グループ ID。</summary>
        public string PhysicsGroupId;
        /// <summary>採取時のチェーン番号。</summary>
        public int CapturedChainIndex;
        /// <summary>採取時の基準チェーン番号。</summary>
        public int CapturedPickIndex;
        /// <summary>採取時の Pick 元代表元キー。</summary>
        public string CapturedOriginKey;
        /// <summary>採取時にスロットへ設定されていた対象グループ ID。</summary>
        public string CapturedTargetGroup;
        /// <summary>採取時の深度比。</summary>
        public float CapturedDepthRatio;
        /// <summary>採取時の基準深度比。</summary>
        public float CapturedPickDepthRatio;
        /// <summary>各アンカーに対応する元のチェーン根。</summary>
        public readonly List<TBone> AnchorBones = new List<TBone>();
        /// <summary>各アンカーの深度比（<see cref="AnchorBones"/> と同順）。</summary>
        public readonly List<float> AnchorDepths = new List<float>();
        /// <summary>各アンカーのスロットキー（<see cref="AnchorBones"/> と同順）。</summary>
        public readonly List<string> AnchorSlotKeys = new List<string>();
        /// <summary>各アンカーのチェーン番号（<see cref="AnchorBones"/> と同順）。</summary>
        public readonly List<int> AnchorChainIndices = new List<int>();
    }

    /// <summary>Grab の座標計算・ピン拘束・チェーン番号の検査と解決を行う純 C# ロジック（Unity 非依存）。</summary>
    public static class SkirtGrabMath
    {
        /// <summary>ピン適用時の速度の減衰率。前フレーム位置を現在位置へ寄せる割合（重み 1 のとき）で、大きいほど残留速度が小さくなる。</summary>
        public const float PinVelocityDamp = 0.8f;

        // ---- R05: -1 の 3 意味と手動範囲定数 ----
        /// <summary><c>SkirtGrabSlotConfig.ChainIndex == -1</c>: Auto（最近傍自動追従）。</summary>
        public const int AutoChainIndex = -1;
        /// <summary><c>SkirtGrabSlotConfig.PickChainIndex == -1</c>: 未 Pick（基準未設定）。</summary>
        public const int UnsetPickChainIndex = -1;
        /// <summary><c>GrabInstanceAnchor.ChainIndex == -1</c>: 個別アンカー解決不能。</summary>
        public const int UnresolvableAnchorChainIndex = -1;
        /// <summary>範囲外・無効な手動チェーン入力を表すセンチネル（Auto の -1 や有効値 0..63 と厳密分離）。</summary>
        public const int InvalidChainIndex = -2;
        /// <summary>設定・保存で表現可能な手動チェーン index 上限。</summary>
        public const int MaxManualChainIndex = 63;

        /// <summary>深度比を同一とみなす許容差。</summary>
        public const float PickDepthEpsilon = 1e-4f;

        // ---- C1: 腰ローカル環重心偏角・退化判定・境界定数 ----
        /// <summary>環が退化していないとみなす、重心からの最大半径の下限。</summary>
        public const float MinRingMaxRadius = 5e-3f;
        /// <summary>環が退化していないとみなす、重心からの平均半径の下限。</summary>
        public const float MinRingMeanSpread = 2.5e-3f;
        /// <summary>環の中心上にあるとみなす半径の上限。このチェーンの偏角は無効になる。</summary>
        public const float PointOnCenterEpsilon = 1e-5f;
        /// <summary>腰のスケールを有効とみなす、各軸の絶対値の下限。</summary>
        public const float MinAxisScale = 1e-4f;
        /// <summary>変換行列を非特異とみなす行列式の絶対値の下限。</summary>
        public const double MinMatrixDeterminant = 1e-12;
        /// <summary>0° の継ぎ目近傍を角度 0 に揃える許容角（ラジアン）。<see cref="SkirtChainSorter.ZeroDegreeSeamEpsilonDegrees"/> の換算値。</summary>
        public const float ZeroDegreeSeamEpsilonRad = (float)(SkirtChainSorter.ZeroDegreeSeamEpsilonDegrees * Math.PI / 180.0);
        /// <summary>角度差を同距離とみなす許容差（ラジアン）。</summary>
        public const float AngleTieEpsilonRad = 1e-4f;

        /// <summary>NaN でも無限大でもない値か（.NET 3.5 に <c>float.IsFinite</c> がないための代替）。</summary>
        public static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }

        /// <summary>
        /// 現在位置を重みに応じてターゲットへ寄せ、前フレーム位置も現在位置へ寄せて速度を抑える。
        /// 重みが 0 以下なら何もせず、1 を超える場合は 1 として扱う。
        /// </summary>
        public static void ApplyPin(
            ref float currentX, ref float currentY, ref float currentZ,
            ref float previousX, ref float previousY, ref float previousZ,
            float targetX, float targetY, float targetZ,
            float weight)
        {
            if (weight <= 0f) return;
            if (weight > 1f) weight = 1f;

            currentX += (targetX - currentX) * weight;
            currentY += (targetY - currentY) * weight;
            currentZ += (targetZ - currentZ) * weight;

            float velocityDamp = weight * PinVelocityDamp;
            previousX += (currentX - previousX) * velocityDamp;
            previousY += (currentY - previousY) * velocityDamp;
            previousZ += (currentZ - previousZ) * velocityDamp;
        }

        /// <summary>
        /// 複数回に分けて適用しても合計の効きが <paramref name="weight"/> と一致する、1 回あたりの重みを求める。
        /// <c>1 - (1 - weight)^(1 / totalApplications)</c>。
        /// </summary>
        public static float ComputeSubstepPinWeight(float weight, int totalApplications)
        {
            if (weight <= 0f) return 0f;
            if (weight >= 1f) return 1f;
            if (totalApplications <= 1) return weight;
            return 1f - (float)Math.Pow(1.0 - weight, 1.0 / totalApplications);
        }

        /// <summary>
        /// 根からの距離が最大到達距離を超えるターゲットを、同じ方向の到達距離上へ引き戻す。
        /// <paramref name="maxReach"/> が 0 以下なら制限しない。
        /// </summary>
        public static void ClampToReach(
            float rootX, float rootY, float rootZ,
            float maxReach,
            ref float targetX, ref float targetY, ref float targetZ)
        {
            if (maxReach <= 0f) return;

            float dx = targetX - rootX;
            float dy = targetY - rootY;
            float dz = targetZ - rootZ;
            float sqrDistance = dx * dx + dy * dy + dz * dz;
            if (sqrDistance <= maxReach * maxReach) return;

            float distance = (float)Math.Sqrt(sqrDistance);
            if (distance <= 1e-8f) return;

            float scale = maxReach / distance;
            targetX = rootX + dx * scale;
            targetY = rootY + dy * scale;
            targetZ = rootZ + dz * scale;
        }

        /// <summary>
        /// 深度比をチェーン内のポイント番号へ変換する。
        /// 2 点以上あれば根（番号 0）を除いて先頭 1〜末尾へ割り当てる。チェーンが空なら -1。
        /// </summary>
        public static int ResolveChainDepthIndex(int chainLength, float depthRatio)
        {
            if (chainLength <= 0) return -1;

            int last = chainLength - 1;
            int first = last > 0 ? 1 : 0;
            if (last <= first) return last;

            float ratio = depthRatio;
            if (ratio < 0f) ratio = 0f;
            else if (ratio > 1f) ratio = 1f;

            int pos = (int)Math.Round(first + (last - first) * ratio);
            if (pos < first) pos = first;
            else if (pos > last) pos = last;
            return pos;
        }

        /// <summary>
        /// チェーン内のポイント番号を深度比（0..1）へ変換する。
        /// 掴める範囲が 1 点以下の場合は 1 を返す。
        /// </summary>
        public static float ComputeChainDepthRatio(int chainLength, int depthIndex)
        {
            if (chainLength <= 0) return 1f;

            int last = chainLength - 1;
            int first = last > 0 ? 1 : 0;
            if (last <= first) return 1f;

            float ratio = (float)(depthIndex - first) / (last - first);
            if (ratio < 0f) ratio = 0f;
            else if (ratio > 1f) ratio = 1f;
            return ratio;
        }

        /// <summary>Grab の再武装待ちを評価する。待機中は今回の適用を抑止し、Grab が無効になるか重みが閾値以下になれば次回から待機を解除する。</summary>
        /// <returns>今回の Grab 適用を抑止すべきなら true。</returns>
        public static bool EvaluateGrabRearm(
            bool rearmRequired,
            bool enabled,
            float weight,
            float weightEpsilon,
            out bool nextRearmRequired)
        {
            if (!rearmRequired)
            {
                nextRearmRequired = false;
                return false;
            }

            if (!enabled || weight <= weightEpsilon)
            {
                nextRearmRequired = false;
            }
            else
            {
                nextRearmRequired = true;
            }

            return true;
        }

        /// <summary>点がターゲットから半径以内にあるか（半径が 0 以下なら常に false）。</summary>
        public static bool IsWithinRadius(
            float pointX, float pointY, float pointZ,
            float targetX, float targetY, float targetZ,
            float radius)
        {
            if (radius <= 0f) return false;

            float dx = pointX - targetX;
            float dy = pointY - targetY;
            float dz = pointZ - targetZ;
            return dx * dx + dy * dy + dz * dz <= radius * radius;
        }

        // ---- R05: 正規化前入力検査 ＆ -1 の 3 意味分離 ----------------------------------------

        /// <summary>スロットのチェーン番号が Auto を表すか。</summary>
        public static bool IsAutoChainIndex(int chainIndex)
        {
            return chainIndex == AutoChainIndex;
        }

        /// <summary>基準チェーン番号が未 Pick を表すか。</summary>
        public static bool IsUnsetPickChainIndex(int pickChainIndex)
        {
            return pickChainIndex == UnsetPickChainIndex;
        }

        /// <summary>アンカーのチェーン番号が解決不能を表すか。</summary>
        public static bool IsUnresolvableAnchorChainIndex(int anchorChainIndex)
        {
            return anchorChainIndex == UnresolvableAnchorChainIndex;
        }

        /// <summary>手動指定として有効なチェーン番号（0..<see cref="MaxManualChainIndex"/>）か。</summary>
        public static bool IsValidManualChainDomain(int chainIndex)
        {
            return chainIndex >= 0 && chainIndex <= MaxManualChainIndex;
        }

        /// <summary>
        /// XML / Clone / 保存正規化での <c>ChainIndex</c> 検査。
        /// <c>-1</c> は Auto、<c>0..63</c> は有効手動、それ以外（<c>-2</c> や <c>64</c> 等）は
        /// <c>-1</c> や <c>63</c> へ丸めず <see cref="InvalidChainIndex"/> として無効保持する。
        /// </summary>
        public static int NormalizeSlotChainIndex(int rawValue)
        {
            if (rawValue == AutoChainIndex) return AutoChainIndex;
            if (rawValue >= 0 && rawValue <= MaxManualChainIndex) return rawValue;
            return InvalidChainIndex;
        }

        /// <summary>
        /// XML / Clone / 保存正規化での <c>PickChainIndex</c> 検査。
        /// <c>-1</c> は未設定（未 Pick）、<c>0..63</c> は有効基準、それ以外は <see cref="InvalidChainIndex"/>。
        /// </summary>
        public static int NormalizePickChainIndex(int rawValue)
        {
            if (rawValue == UnsetPickChainIndex) return UnsetPickChainIndex;
            if (rawValue >= 0 && rawValue <= MaxManualChainIndex) return rawValue;
            return InvalidChainIndex;
        }

        /// <summary>
        /// XML / Clone / 保存正規化での個別アンカー <c>ChainIndex</c> 検査。
        /// <c>0..63</c> のみ有効とし、負値および <c>64</c> 以上は解決不能（<c>-1</c>）へ落とす（<c>64 -&gt; 63</c> 化け禁止）。
        /// </summary>
        public static int NormalizeAnchorChainIndex(int rawValue)
        {
            if (rawValue >= 0 && rawValue <= MaxManualChainIndex) return rawValue;
            return UnresolvableAnchorChainIndex;
        }

        /// <summary>
        /// Timeline <c>ApplyInt</c>・GCT・UI 入力/貼付の全入口でクランプ前に元値を検査する共通ゲート。
        /// </summary>
        public static SkirtGrabChainInputStatus ValidateChainInput(
            int rawValue,
            bool hasBuiltRepresentative,
            int builtChainCount,
            bool hasMovablePointOnChain,
            out int normalizedSlotValue)
        {
            if (rawValue == AutoChainIndex)
            {
                normalizedSlotValue = AutoChainIndex;
                return SkirtGrabChainInputStatus.AcceptedAuto;
            }

            if (rawValue < 0 || rawValue > MaxManualChainIndex)
            {
                normalizedSlotValue = InvalidChainIndex;
                return SkirtGrabChainInputStatus.RejectedOutOfDomain;
            }

            if (hasBuiltRepresentative)
            {
                if (builtChainCount <= 0 || rawValue >= builtChainCount)
                {
                    normalizedSlotValue = InvalidChainIndex;
                    return SkirtGrabChainInputStatus.RejectedExceedsBuiltCount;
                }
                if (!hasMovablePointOnChain)
                {
                    normalizedSlotValue = InvalidChainIndex;
                    return SkirtGrabChainInputStatus.RejectedNoMovablePoint;
                }
            }

            normalizedSlotValue = rawValue;
            return SkirtGrabChainInputStatus.AcceptedManual;
        }

        /// <summary>
        /// Pick 確定前の検査。65 本目の添字 64 等、保存上限（0..63）や構築鎖数を超える Pick は
        /// 既存スロット設定を書き換える前に拒否する。
        /// </summary>
        public static bool CanCommitPickedChain(int pickedChainIndex, int builtChainCount, bool hasMovablePoint)
        {
            return pickedChainIndex >= 0
                && pickedChainIndex <= MaxManualChainIndex
                && pickedChainIndex < builtChainCount
                && hasMovablePoint;
        }

        /// <summary>
        /// Pick したポイントを保存できない理由を分類する。保存できる場合は <see cref="SkirtGrabPickFailure.None"/> を返す。
        /// </summary>
        /// <param name="mapped">ポイントからチェーン番号を逆引きできたか。</param>
        /// <param name="chainIndex">逆引きしたチェーン番号。</param>
        /// <param name="builtChainCount">構築済みのチェーン数。</param>
        /// <param name="validPoint">範囲内にある可動ポイントか。</param>
        public static SkirtGrabPickFailure ClassifyPickedChain(
            bool mapped, int chainIndex, int builtChainCount, bool validPoint)
        {
            if (!validPoint) return SkirtGrabPickFailure.InvalidPoint;
            if (!mapped) return SkirtGrabPickFailure.ChainUnmapped;
            if (chainIndex > MaxManualChainIndex) return SkirtGrabPickFailure.ChainLimitExceeded;
            return CanCommitPickedChain(chainIndex, builtChainCount, true)
                ? SkirtGrabPickFailure.None
                : SkirtGrabPickFailure.InvalidPoint;
        }

        // ---- C1: 共通腰 W ローカル座標・環重心偏角・退化フォールバック ----------------------

        /// <summary>
        /// 共通腰 <paramref name="worldToWaist"/> ローカル XZ 平面上で環重心を求め、各構築鎖の偏角と有効性フラグを計算する。
        /// 根が水平分散不足の場合は <c>_RefChildPoint</c> 経路上の同一深さ子点で環全体を再計算し、
        /// 全深さ退化・特異スケール・非有限値・中心上の点では角度 0 代用を行わず無効（false）を返す。
        /// </summary>
        public static bool TryComputeWaistLocalChainAngles<TSource>(
            SkirtMatrix3x4 worldToWaist,
            int chainCount,
            ref TSource source,
            float[] outAnglesRad,
            bool[] outAnglesValid,
            out int usedDepth)
            where TSource : struct, ISkirtGrabChainPointSource
        {
            usedDepth = -1;
            if (outAnglesRad != null)
            {
                int clearLen = Math.Min(outAnglesRad.Length, Math.Max(0, chainCount));
                for (int i = 0; i < clearLen; i++) outAnglesRad[i] = float.NaN;
            }
            if (outAnglesValid != null)
            {
                int clearLen = Math.Min(outAnglesValid.Length, Math.Max(0, chainCount));
                for (int i = 0; i < clearLen; i++) outAnglesValid[i] = false;
            }

            if (chainCount < 2 ||
                outAnglesRad == null || outAnglesRad.Length < chainCount ||
                outAnglesValid == null || outAnglesValid.Length < chainCount)
            {
                return false;
            }

            if (!worldToWaist.IsValidNonSingular())
            {
                return false;
            }

            // 子点での再計算は全鎖が同じ深さまで存在するときだけ行う。
            int commonLength = source.GetChainPathLength(0);
            for (int i = 1; i < chainCount; i++)
                commonLength = Math.Min(commonLength, source.GetChainPathLength(i));
            if (commonLength <= 0) return false;

            var qx = new double[chainCount];
            var qz = new double[chainCount];
            for (int depth = 0; depth < commonLength; depth++)
            {
                double sumX = 0.0;
                double sumZ = 0.0;
                for (int i = 0; i < chainCount; i++)
                {
                    if (!source.TryGetChainPointWorldPosition(i, depth, out float wx, out float wy, out float wz))
                        return false;

                    if (!IsFinite(wx) || !IsFinite(wy) || !IsFinite(wz))
                    {
                        return false;
                    }

                    float lx, ly, lz;
                    worldToWaist.MultiplyPoint3x4(wx, wy, wz, out lx, out ly, out lz);
                    if (!IsFinite(lx) || !IsFinite(ly) || !IsFinite(lz))
                    {
                        return false;
                    }

                    qx[i] = lx;
                    qz[i] = lz;
                    sumX += lx;
                    sumZ += lz;
                }

                double cx = sumX / chainCount;
                double cz = sumZ / chainCount;
                double maxR = 0.0;
                double sumR = 0.0;
                for (int i = 0; i < chainCount; i++)
                {
                    double dx = qx[i] - cx;
                    double dz = qz[i] - cz;
                    double r = Math.Sqrt(dx * dx + dz * dz);
                    if (r > maxR) maxR = r;
                    sumR += r;
                }

                double meanR = sumR / chainCount;
                if (maxR < MinRingMaxRadius || meanR < MinRingMeanSpread)
                {
                    // 水平分散不足: _RefChildPoint 経路上の次の深さで環全体を再評価する。
                    continue;
                }

                int validCount = 0;
                for (int i = 0; i < chainCount; i++)
                {
                    double dx = qx[i] - cx;
                    double dz = qz[i] - cz;
                    double r = Math.Sqrt(dx * dx + dz * dz);
                    if (r <= PointOnCenterEpsilon)
                    {
                        // 中心上の点: 角度 0 への黙代用を禁じ、当該鎖のみ無効とする。
                        outAnglesValid[i] = false;
                        outAnglesRad[i] = float.NaN;
                        continue;
                    }

                    double theta = Math.Atan2(dz, dx);
                    if (Math.Abs(theta) <= ZeroDegreeSeamEpsilonRad)
                    {
                        theta = 0.0;
                    }
                    outAnglesRad[i] = (float)theta;
                    outAnglesValid[i] = true;
                    validCount++;
                }

                if (validCount < 2)
                {
                    for (int i = 0; i < chainCount; i++)
                    {
                        outAnglesValid[i] = false;
                        outAnglesRad[i] = float.NaN;
                    }
                    continue;
                }

                usedDepth = depth;
                return true;
            }

            return false;
        }

        // ---- トポロジ別チェーン追従（グループ内インスタンス間） --------------------------------

        /// <summary>
        /// プライマリインスタンスのチェーン index を、別トポロジ／別チェーン数の
        /// インスタンスのチェーン index へ決定論的にマップする（後方互換オーバーロード）。
        /// </summary>
        public static int MapChainAcrossTopology(
            SkirtChainTopology topology,
            int primaryChainIndex,
            int primaryChainCount,
            int targetChainCount,
            float[] targetInitialAnglesRad,
            float primaryInitialAngleRad)
        {
            return MapChainAcrossTopology(
                topology,
                primaryChainIndex,
                primaryChainCount,
                targetChainCount,
                targetInitialAnglesRad,
                null,
                primaryInitialAngleRad,
                IsFinite(primaryInitialAngleRad));
        }

        /// <summary>
        /// C1/C2: 構築鎖数による範囲検証・角度有効性フラグ・±π 最短角差・等距離安定タイブレーク付きの写像関数。
        /// 元角または対象角が無効な場合は角度 0 代用を行わず -1（解決失敗）を返す。
        /// </summary>
        public static int MapChainAcrossTopology(
            SkirtChainTopology topology,
            int primaryChainIndex,
            int primaryChainCount,
            int targetChainCount,
            float[] targetInitialAnglesRad,
            bool[] targetInitialAnglesValid,
            float primaryInitialAngleRad,
            bool primaryAngleValid)
        {
            if (targetChainCount <= 0 || primaryChainCount <= 0) return -1;
            if (primaryChainIndex < 0 || primaryChainIndex >= primaryChainCount || primaryChainIndex > MaxManualChainIndex)
                return -1;

            // OpenSheet（および 1 本鎖）は正規化比率で写像する。
            if (topology != SkirtChainTopology.Ring)
            {
                if (targetChainCount == 1 || primaryChainCount <= 1) return 0;
                float ratio = (float)primaryChainIndex / (primaryChainCount - 1);
                if (ratio < 0f) ratio = 0f;
                else if (ratio > 1f) ratio = 1f;
                int mapped = (int)Math.Round(ratio * (targetChainCount - 1));
                if (mapped < 0) mapped = 0;
                else if (mapped >= targetChainCount) mapped = targetChainCount - 1;
                return IsValidManualChainDomain(mapped) ? mapped : -1;
            }

            // Ring は有効な腰ローカル重心偏角が必須（角度 0 への黙代用は全面禁止）。
            if (!primaryAngleValid || !IsFinite(primaryInitialAngleRad)) return -1;
            if (targetInitialAnglesRad == null || targetInitialAnglesRad.Length < targetChainCount) return -1;
            if (targetInitialAnglesValid != null && targetInitialAnglesValid.Length < targetChainCount) return -1;

            int best = -1;
            double bestDelta = double.MaxValue;
            for (int i = 0; i < targetChainCount; i++)
            {
                if (targetInitialAnglesValid != null && !targetInitialAnglesValid[i]) continue;
                float targetAngle = targetInitialAnglesRad[i];
                if (!IsFinite(targetAngle)) continue;

                double delta = ShortestAngleDistanceRad(targetAngle, primaryInitialAngleRad);
                // C1: 同距離（許容差 AngleTieEpsilonRad 以内）は最初の安定順位を維持し、移動・回転の微少丸め差で割れないようにする。
                if (best < 0 || delta < bestDelta - AngleTieEpsilonRad)
                {
                    bestDelta = delta;
                    best = i;
                }
            }
            return IsValidManualChainDomain(best) ? best : -1;
        }

        /// <summary>±π 境界を跨ぐ最短角差 [0, π] を倍精度で算出する。</summary>
        public static double ShortestAngleDistanceRad(float angleA, float angleB)
        {
            double diff = (double)angleA - (double)angleB;
            double wrapped = Math.Atan2(Math.Sin(diff), Math.Cos(diff));
            return Math.Abs(wrapped);
        }

        /// <summary>
        /// Pick 基準値と現在値が一致するか（Timeline シーク耐性の決定論アンカー判定）。
        /// R05: -1（Auto / 未 Pick）同士の一致は基準一致とみなさない。
        /// </summary>
        public static bool IsPickAnchorUnchanged(
            int chainIndex, int pickChainIndex,
            float depthRatio, float pickDepthRatio,
            float epsilon)
        {
            if (chainIndex < 0 || chainIndex > MaxManualChainIndex) return false;
            if (pickChainIndex < 0 || pickChainIndex > MaxManualChainIndex) return false;
            if (chainIndex != pickChainIndex) return false;
            return Math.Abs(depthRatio - pickDepthRatio) < epsilon;
        }

        /// <summary>
        /// C2/R05: スロットの解決モードを厳密に 5 分類する（Auto / 基準一致 / 深度のみ変更 / 鎖変更済み / 無効鎖）。
        /// </summary>
        public static SkirtGrabSlotMode ClassifyGrabSlotMode(
            int chainIndex,
            int pickChainIndex,
            float depthRatio,
            float pickDepthRatio,
            float epsilon)
        {
            if (chainIndex == AutoChainIndex) return SkirtGrabSlotMode.Auto;
            if (chainIndex < 0 || chainIndex > MaxManualChainIndex) return SkirtGrabSlotMode.InvalidChain;

            if (pickChainIndex >= 0 && pickChainIndex <= MaxManualChainIndex && chainIndex == pickChainIndex)
            {
                if (Math.Abs(depthRatio - pickDepthRatio) < epsilon)
                {
                    return SkirtGrabSlotMode.ExactPickAnchor;
                }
                return SkirtGrabSlotMode.DepthOnlyEdited;
            }

            return SkirtGrabSlotMode.ChainEdited;
        }

        // ---- C2/C3/R06: 代表元識別子・統一代表選択・合併後実骨同定・生存中引き直し ------------

        /// <summary>
        /// インスタンスの所属スロット集合から決定論的な代表元キーを構築する（Build 時に 1 回計算してキャッシュする）。
        /// 単一スロットはそのまま <c>SlotKey</c>、連結成分マージ済み複数スロットは Ordinal 昇順の <c>'|'</c> 連結とする。
        /// </summary>
        public static string BuildOriginSlotKey(IList<string> slotKeys, string fallbackSlotKey)
        {
            if (slotKeys == null || slotKeys.Count == 0)
            {
                return fallbackSlotKey ?? string.Empty;
            }

            var distinct = new List<string>(slotKeys.Count);
            for (int i = 0; i < slotKeys.Count; i++)
            {
                string k = slotKeys[i];
                if (string.IsNullOrEmpty(k)) continue;
                if (!distinct.Contains(k)) distinct.Add(k);
            }

            if (distinct.Count == 0) return fallbackSlotKey ?? string.Empty;
            if (distinct.Count == 1) return distinct[0];

            distinct.Sort(StringComparer.Ordinal);
            return string.Join("|", distinct.ToArray());
        }

        /// <summary>スロットキーが実体の代表キー・代表元キー・構成スロットキーのいずれかと一致するか。</summary>
        public static bool InstanceContainsSlotKey(in SkirtGrabInstanceView inst, string slotKey)
        {
            if (string.IsNullOrEmpty(slotKey)) return false;
            if (string.Equals(inst.SlotKey, slotKey, StringComparison.Ordinal)) return true;
            if (string.Equals(inst.OriginSlotKey, slotKey, StringComparison.Ordinal)) return true;
            var keys = inst.SlotKeys;
            if (keys != null)
            {
                for (int i = 0; i < keys.Count; i++)
                {
                    if (string.Equals(keys[i], slotKey, StringComparison.Ordinal))
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// <paramref name="originSlotKey"/>（単一キーまたは <c>'|'</c> 複合キー）の構成スロットと
        /// <paramref name="inst"/> の構成スロットが 1 つでも交差するか（合併・逆分割の検出用・ゼロ GC）。
        /// </summary>
        public static bool InstanceOverlapsOriginKey(in SkirtGrabInstanceView inst, string originSlotKey)
        {
            if (string.IsNullOrEmpty(originSlotKey)) return false;
            if (InstanceContainsSlotKey(in inst, originSlotKey)) return true;

            int start = 0;
            int len = originSlotKey.Length;
            while (start <= len)
            {
                int bar = originSlotKey.IndexOf('|', start);
                int segLen = (bar < 0 ? len : bar) - start;
                if (segLen > 0 && InstanceContainsSlotKeySlice(in inst, originSlotKey, start, segLen))
                {
                    return true;
                }
                if (bar < 0) break;
                start = bar + 1;
            }
            return false;
        }

        /// <summary>複合キーの一部分が、実体の代表キーまたは構成スロットキーのいずれかと一致するか（部分文字列を確保しない）。</summary>
        private static bool InstanceContainsSlotKeySlice(in SkirtGrabInstanceView inst, string composite, int offset, int length)
        {
            if (EqualsSlice(inst.SlotKey, composite, offset, length)) return true;
            var keys = inst.SlotKeys;
            if (keys != null)
            {
                for (int i = 0; i < keys.Count; i++)
                {
                    if (EqualsSlice(keys[i], composite, offset, length)) return true;
                }
            }
            return false;
        }

        /// <summary>文字列が複合キーの指定範囲と Ordinal で一致するか。</summary>
        private static bool EqualsSlice(string candidate, string composite, int offset, int length)
        {
            if (candidate == null || candidate.Length != length) return false;
            return string.CompareOrdinal(candidate, 0, composite, offset, length) == 0;
        }

        /// <summary>代表元キーを優先し、無ければ代表スロットキーを安定キーとして返す。</summary>
        private static string GetStableKey(in SkirtGrabInstanceView inst)
        {
            if (!string.IsNullOrEmpty(inst.OriginSlotKey)) return inst.OriginSlotKey;
            return inst.SlotKey ?? string.Empty;
        }

        /// <summary>代表候補の優先順位を比較する。系統 A を優先し、同条件なら安定キーの Ordinal 最小を選ぶ。</summary>
        private static bool IsBetterCanonicalCandidate(in SkirtGrabInstanceView candidate, in SkirtGrabInstanceView currentBest)
        {
            if (candidate.IsSharedBody != currentBest.IsSharedBody)
            {
                return candidate.IsSharedBody;
            }
            return string.CompareOrdinal(GetStableKey(in candidate), GetStableKey(in currentBest)) < 0;
        }

        /// <summary>
        /// C2: Pick および Auto 新規ロックで共用する最近傍許可済みインスタンス選択。
        /// 同距離時は SharedBodySkirt 優先 → Ordinal 最小安定キー → 配列先頭で決定論的に解消する。
        /// </summary>
        public static int SelectNearestPermittedInstance(
            SkirtGrabInstanceView[] instances,
            int instanceCount,
            string requiredGroupId)
        {
            if (instances == null || instanceCount <= 0) return -1;
            int count = Math.Min(instanceCount, instances.Length);
            int bestIndex = -1;
            float bestDistSq = float.MaxValue;

            for (int i = 0; i < count; i++)
            {
                ref SkirtGrabInstanceView inst = ref instances[i];
                if (!inst.AllowGrab || inst.BuiltChainCount <= 0 || inst.NearestPointIndex < 0) continue;
                if (!string.IsNullOrEmpty(requiredGroupId) &&
                    !string.Equals(inst.PhysicsGroupId, requiredGroupId, StringComparison.Ordinal))
                {
                    continue;
                }

                float dSq = inst.NearestDistanceSq;
                if (!IsFinite(dSq)) continue;

                bool better = false;
                if (bestIndex < 0 || dSq < bestDistSq)
                {
                    better = true;
                }
                else if (dSq == bestDistSq)
                {
                    better = IsBetterCanonicalCandidate(in inst, in instances[bestIndex]);
                }

                if (better)
                {
                    bestDistSq = dSq;
                    bestIndex = i;
                }
            }

            return bestIndex;
        }

        /// <summary>指定グループに、Grab が許可され構築済みチェーンを持つ実体が 1 つでもあるか。</summary>
        private static bool GroupHasAnyAllowedInstance(
            SkirtGrabInstanceView[] instances,
            int count,
            string groupId)
        {
            if (string.IsNullOrEmpty(groupId)) return false;
            for (int i = 0; i < count; i++)
            {
                if (instances[i].AllowGrab &&
                    instances[i].BuiltChainCount > 0 &&
                    string.Equals(instances[i].PhysicsGroupId, groupId, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// C2: 明示 <paramref name="explicitTargetGroupId"/> → 保存元に一意対応する許可済みグループ → 有効ランタイム解決グループ →
        /// 最近傍許可済みグループの順に対象グループを決定する（Auto 解決結果は設定へ書き戻さない）。
        /// </summary>
        public static string ResolveEffectiveTargetGroup(
            string explicitTargetGroupId,
            string runtimeResolvedGroupId,
            int chainIndex,
            int pickChainIndex,
            string pickOriginSlotKey,
            SkirtGrabAnchorView[] anchors,
            int anchorCount,
            SkirtGrabInstanceView[] instances,
            int instanceCount,
            bool allowNearestFallback,
            out bool shouldCacheRuntimeGroup,
            out SkirtGrabUnresolvedReason failReason)
        {
            shouldCacheRuntimeGroup = false;
            failReason = SkirtGrabUnresolvedReason.None;
            if (instances == null || instanceCount <= 0)
            {
                failReason = SkirtGrabUnresolvedReason.GroupDisallowedOrMissing;
                return string.Empty;
            }
            int count = Math.Min(instanceCount, instances.Length);
            int aCount = anchors != null ? Math.Min(anchorCount, anchors.Length) : 0;

            if (!string.IsNullOrEmpty(explicitTargetGroupId))
            {
                if (!GroupHasAnyAllowedInstance(instances, count, explicitTargetGroupId))
                {
                    failReason = SkirtGrabUnresolvedReason.GroupDisallowedOrMissing;
                }
                return explicitTargetGroupId;
            }

            // 保存元のある手動指定では、以前の Auto ロック先より保存元を優先する。
            bool manual = IsValidManualChainDomain(chainIndex);
            bool hasOrigin = !string.IsNullOrEmpty(pickOriginSlotKey);
            if (!manual && hasOrigin && !GroupHasAnyAllowedInstance(instances, count, runtimeResolvedGroupId))
            {
                int saved = FindUniqueAutoOrigin(instances, count, pickOriginSlotKey, null);
                if (saved >= 0)
                {
                    shouldCacheRuntimeGroup = true;
                    return instances[saved].PhysicsGroupId;
                }
            }
            if (manual && (hasOrigin || aCount > 0))
            {
                string group = null;
                for (int i = 0; i < count; i++)
                {
                    ref var inst = ref instances[i];
                    if (hasOrigin)
                    {
                        if (!InstanceOverlapsOriginKey(in inst, pickOriginSlotKey)) continue;
                        if (GetStableKey(in inst) != pickOriginSlotKey)
                        {
                            failReason = SkirtGrabUnresolvedReason.MergedOrSplitRePickRequired;
                            return string.Empty;
                        }
                    }
                    else if (CountMatchingAnchorsForInstance(in inst, anchors, aCount, out _) == 0)
                        continue;

                    if (!inst.AllowGrab || inst.BuiltChainCount <= 0 || string.IsNullOrEmpty(inst.PhysicsGroupId) ||
                        (group != null && group != inst.PhysicsGroupId))
                    {
                        failReason = SkirtGrabUnresolvedReason.GroupDisallowedOrMissing;
                        return string.Empty;
                    }
                    group = inst.PhysicsGroupId;
                }
                if (group == null)
                {
                    failReason = SkirtGrabUnresolvedReason.GroupDisallowedOrMissing;
                    return string.Empty;
                }
                shouldCacheRuntimeGroup = true;
                return group;
            }

            if (GroupHasAnyAllowedInstance(instances, count, runtimeResolvedGroupId))
                return runtimeResolvedGroupId;

            if (allowNearestFallback)
            {
                int nearest = SelectNearestPermittedInstance(instances, count, null);
                if (nearest >= 0 && !string.IsNullOrEmpty(instances[nearest].PhysicsGroupId))
                {
                    shouldCacheRuntimeGroup = true;
                    return instances[nearest].PhysicsGroupId;
                }
            }

            // UI 表示等のアイドルフォールバック（未 Pick・距離未計算時）: 決定論的な最初の許可済み実体のグループ。
            int canonical = SelectCanonicalInstanceInGroup(instances, count, null);
            if (canonical >= 0 && !string.IsNullOrEmpty(instances[canonical].PhysicsGroupId))
            {
                return instances[canonical].PhysicsGroupId;
            }

            failReason = SkirtGrabUnresolvedReason.GroupDisallowedOrMissing;
            return string.Empty;
        }

        /// <summary>
        /// 安定キーが一致し、最近傍ポイントを持つ許可済み実体を探す。
        /// 該当が無い、または複数ある場合は -1 を返す。
        /// </summary>
        private static int FindUniqueAutoOrigin(SkirtGrabInstanceView[] instances, int count, string key, string group)
        {
            if (string.IsNullOrEmpty(key)) return -1;
            int saved = -1;
            for (int i = 0; i < count; i++)
            {
                ref var inst = ref instances[i];
                if (!inst.AllowGrab || inst.BuiltChainCount <= 0 || inst.NearestPointIndex < 0 ||
                    (!string.IsNullOrEmpty(group) && inst.PhysicsGroupId != group) || GetStableKey(in inst) != key)
                    continue;
                if (saved >= 0) return -1;
                saved = i;
            }
            return saved;
        }

        /// <summary>許可済み実体から距離に依存しない決定論的な代表を選ぶ。グループ指定が空なら全グループを対象とする。</summary>
        private static int SelectCanonicalInstanceInGroup(
            SkirtGrabInstanceView[] instances,
            int count,
            string requiredGroupId)
        {
            int best = -1;
            for (int i = 0; i < count; i++)
            {
                ref SkirtGrabInstanceView inst = ref instances[i];
                if (!inst.AllowGrab || inst.BuiltChainCount <= 0) continue;
                if (!string.IsNullOrEmpty(requiredGroupId) &&
                    !string.Equals(inst.PhysicsGroupId, requiredGroupId, StringComparison.Ordinal))
                {
                    continue;
                }
                if (best < 0 || IsBetterCanonicalCandidate(in inst, in instances[best]))
                {
                    best = i;
                }
            }
            return best;
        }

        /// <summary>
        /// C2/C3/R06: 指定グループ内での代表インスタンス選択を単一関数へ統一する（UI ステッパー上限・手動写像・診断で共用）。
        /// </summary>
        public static int SelectRepresentativeInstance(
            string targetGroupId,
            int chainIndex,
            int pickChainIndex,
            float depthRatio,
            float pickDepthRatio,
            string pickOriginSlotKey,
            SkirtGrabAnchorView[] anchors,
            int anchorCount,
            SkirtGrabInstanceView[] instances,
            int instanceCount,
            int activeOrLockedInstanceIndex,
            bool forUiPreview,
            out SkirtGrabUnresolvedReason unresolvedReason)
        {
            unresolvedReason = SkirtGrabUnresolvedReason.None;
            if (instances == null || instanceCount <= 0)
            {
                unresolvedReason = SkirtGrabUnresolvedReason.GroupDisallowedOrMissing;
                return -1;
            }
            int count = Math.Min(instanceCount, instances.Length);
            int aCount = anchors != null ? Math.Min(anchorCount, anchors.Length) : 0;

            bool unpicked = pickChainIndex == UnsetPickChainIndex && aCount == 0 && string.IsNullOrEmpty(pickOriginSlotKey);
            if (chainIndex == AutoChainIndex || (unpicked && IsValidManualChainDomain(chainIndex)))
            {
                if (activeOrLockedInstanceIndex >= 0 && activeOrLockedInstanceIndex < count)
                {
                    ref SkirtGrabInstanceView locked = ref instances[activeOrLockedInstanceIndex];
                    if (locked.AllowGrab && locked.BuiltChainCount > 0 &&
                        (string.IsNullOrEmpty(targetGroupId) || string.Equals(locked.PhysicsGroupId, targetGroupId, StringComparison.Ordinal)))
                    {
                        return activeOrLockedInstanceIndex;
                    }
                }
                int saved = FindUniqueAutoOrigin(instances, count, pickOriginSlotKey, targetGroupId);
                if (saved >= 0) return saved;
                int nearest = SelectNearestPermittedInstance(instances, count, targetGroupId);
                if (nearest >= 0) return nearest;
                if (forUiPreview || (unpicked && chainIndex != AutoChainIndex))
                    return SelectCanonicalInstanceInGroup(instances, count, targetGroupId);
                unresolvedReason = SkirtGrabUnresolvedReason.GroupDisallowedOrMissing;
                return -1;
            }

            if (!IsValidManualChainDomain(chainIndex) ||
                (pickChainIndex != UnsetPickChainIndex && !IsValidManualChainDomain(pickChainIndex)))
            {
                unresolvedReason = SkirtGrabUnresolvedReason.OutOfRangeChain;
                return -1;
            }

            if (string.IsNullOrEmpty(targetGroupId))
            {
                unresolvedReason = SkirtGrabUnresolvedReason.GroupDisallowedOrMissing;
                return -1;
            }

            // どの個別アンカーも別の成分の添字として解釈しない。代表元と実骨同定は別々に検査する。
            bool hasOrigin = !string.IsNullOrEmpty(pickOriginSlotKey);
            int exactMatch = -1;
            for (int i = 0; i < count; i++)
            {
                ref var inst = ref instances[i];
                if (!inst.AllowGrab || inst.BuiltChainCount <= 0 || inst.PhysicsGroupId != targetGroupId) continue;
                string key = GetStableKey(in inst);
                int matches = CountMatchingAnchorsForInstance(in inst, anchors, aCount, out string anchorKey);
                // 代表の複合キーが完全一致するときだけ、旧形式の代表単独キーも許可する。
                bool knownRepresentative = hasOrigin && key == pickOriginSlotKey && anchorKey == inst.SlotKey;
                if (matches > 1 || (matches == 1 && anchorKey != key && !knownRepresentative))
                {
                    unresolvedReason = SkirtGrabUnresolvedReason.MergedOrSplitRePickRequired;
                    return -1;
                }
                if (!hasOrigin || !InstanceOverlapsOriginKey(in inst, pickOriginSlotKey)) continue;
                if (key != pickOriginSlotKey || exactMatch >= 0)
                {
                    unresolvedReason = SkirtGrabUnresolvedReason.MergedOrSplitRePickRequired;
                    return -1;
                }
                exactMatch = i;
            }
            if (hasOrigin)
            {
                if (exactMatch < 0) unresolvedReason = SkirtGrabUnresolvedReason.GroupDisallowedOrMissing;
                return exactMatch;
            }

            // 旧 v14 Pick 済みデータ: 合併・非代表キー吸収の検査。
            int groupAllowedCount = 0;
            int soleGroupInstance = -1;
            int uniquePickValueMatch = -1;
            int pickValueMatchCount = 0;
            int uniqueChainIndexMatch = -1;
            int chainIndexMatchCount = 0;

            for (int i = 0; i < count; i++)
            {
                ref SkirtGrabInstanceView inst = ref instances[i];
                if (!inst.AllowGrab || inst.BuiltChainCount <= 0) continue;
                if (!string.Equals(inst.PhysicsGroupId, targetGroupId, StringComparison.Ordinal)) continue;

                groupAllowedCount++;
                soleGroupInstance = i;

                if (TryFindUniqueAnchorForInstance(in inst, anchors, aCount, out SkirtGrabAnchorView anc))
                {
                    if (anc.ChainIndex == pickChainIndex)
                    {
                        uniqueChainIndexMatch = i;
                        chainIndexMatchCount++;
                        if (Math.Abs(anc.DepthRatio - pickDepthRatio) < PickDepthEpsilon)
                        {
                            uniquePickValueMatch = i;
                            pickValueMatchCount++;
                        }
                    }
                }
            }

            if (groupAllowedCount <= 0)
            {
                unresolvedReason = SkirtGrabUnresolvedReason.GroupDisallowedOrMissing;
                return -1;
            }

            // 単一実体かつ単一アンカーで SlotKey 完全一致なら代表元は一意。
            if (groupAllowedCount == 1 && aCount == 1 &&
                anchors[0].SlotKey == GetStableKey(in instances[soleGroupInstance]))
            {
                return soleGroupInstance;
            }

            var mode = ClassifyGrabSlotMode(chainIndex, pickChainIndex, depthRatio, pickDepthRatio, PickDepthEpsilon);
            if (mode == SkirtGrabSlotMode.ChainEdited)
            {
                // C3: 旧 v14 で複数実体／複数アンカーがあり鎖編集済み（ChainIndex != PickChainIndex）の場合は誤写像を止める。
                unresolvedReason = SkirtGrabUnresolvedReason.AmbiguousOriginRePickRequired;
                return -1;
            }

            // 旧 v14 で未編集／深度のみ変更の UI 表示用代表: 一意一致があればそれ、無ければ決定論代表を返す。
            if (pickValueMatchCount == 1) return uniquePickValueMatch;
            if (chainIndexMatchCount == 1) return uniqueChainIndexMatch;
            return SelectCanonicalInstanceInGroup(instances, count, targetGroupId);
        }

        /// <summary>実体の構成スロットと交差するアンカーの数を数え、最初に一致したアンカーのスロットキーを返す。</summary>
        private static int CountMatchingAnchorsForInstance(
            in SkirtGrabInstanceView inst,
            SkirtGrabAnchorView[] anchors,
            int anchorCount,
            out string firstMatchedSlotKey)
        {
            firstMatchedSlotKey = null;
            if (anchors == null || anchorCount <= 0) return 0;
            int matches = 0;
            for (int a = 0; a < anchorCount; a++)
            {
                if (InstanceOverlapsOriginKey(in inst, anchors[a].SlotKey))
                {
                    if (matches == 0) firstMatchedSlotKey = anchors[a].SlotKey;
                    matches++;
                }
            }
            return matches;
        }

        /// <summary>実体に対応するアンカーがちょうど 1 件で、そのキーが実体の安定キーまたは代表スロットキーと完全一致する場合だけ返す。</summary>
        private static bool TryFindUniqueAnchorForInstance(
            in SkirtGrabInstanceView inst,
            SkirtGrabAnchorView[] anchors,
            int anchorCount,
            out SkirtGrabAnchorView found)
        {
            found = default(SkirtGrabAnchorView);
            if (anchors == null || anchorCount <= 0) return false;
            int matches = 0;
            for (int a = 0; a < anchorCount; a++)
            {
                if (InstanceOverlapsOriginKey(in inst, anchors[a].SlotKey))
                {
                    found = anchors[a];
                    matches++;
                }
            }
            return matches == 1 && (found.SlotKey == GetStableKey(in inst) || found.SlotKey == inst.SlotKey);
        }

        /// <summary>
        /// C1〜C3 / R05〜R06: 手動スロット（<c>ChainIndex &gt;= 0</c>）の全インスタンス解決を純 C# で一括実行する。
        /// 基準完全一致・深度のみ変更・鎖変更済みを分離し、合併後再採番・旧 v14 代表元不明・範囲外・退化時は
        /// 既存アンカーを汚さず失敗理由を返す（呼び出し側は全ピンをクリアする）。
        /// </summary>
        public static bool TryResolveManualGrabSlot(
            string explicitTargetGroupId,
            string runtimeResolvedGroupId,
            int chainIndex,
            int pickChainIndex,
            float depthRatio,
            float pickDepthRatio,
            string pickOriginSlotKey,
            SkirtGrabAnchorView[] anchors,
            int anchorCount,
            SkirtGrabInstanceView[] instances,
            int instanceCount,
            int[] outResolvedChains,
            float[] outResolvedDepths,
            out string resolvedTargetGroupId,
            out bool shouldCacheRuntimeGroup,
            out int primaryInstanceIndex,
            out SkirtGrabUnresolvedReason unresolvedReason,
            int activeInstance = -1)
        {
            resolvedTargetGroupId = string.Empty;
            shouldCacheRuntimeGroup = false;
            primaryInstanceIndex = -1;
            unresolvedReason = SkirtGrabUnresolvedReason.None;

            if (instances == null || instanceCount <= 0 ||
                outResolvedChains == null || outResolvedChains.Length < instanceCount ||
                outResolvedDepths == null || outResolvedDepths.Length < instanceCount)
            {
                unresolvedReason = SkirtGrabUnresolvedReason.GroupDisallowedOrMissing;
                return false;
            }

            int count = Math.Min(instanceCount, instances.Length);
            int aCount = anchors != null ? Math.Min(anchorCount, anchors.Length) : 0;
            for (int i = 0; i < count; i++)
            {
                outResolvedChains[i] = -1;
                outResolvedDepths[i] = depthRatio;
            }

            var mode = ClassifyGrabSlotMode(chainIndex, pickChainIndex, depthRatio, pickDepthRatio, PickDepthEpsilon);
            if (mode == SkirtGrabSlotMode.InvalidChain || mode == SkirtGrabSlotMode.Auto)
            {
                unresolvedReason = SkirtGrabUnresolvedReason.OutOfRangeChain;
                return false;
            }

            resolvedTargetGroupId = ResolveEffectiveTargetGroup(
                explicitTargetGroupId,
                runtimeResolvedGroupId,
                chainIndex,
                pickChainIndex,
                pickOriginSlotKey,
                anchors,
                aCount,
                instances,
                count,
                allowNearestFallback: true,
                out shouldCacheRuntimeGroup,
                out unresolvedReason);

            if (string.IsNullOrEmpty(resolvedTargetGroupId) || unresolvedReason != SkirtGrabUnresolvedReason.None)
            {
                if (unresolvedReason == SkirtGrabUnresolvedReason.None)
                    unresolvedReason = SkirtGrabUnresolvedReason.GroupDisallowedOrMissing;
                return false;
            }

            // グループ内の合併・逆分割不整合を全モード共通で先に検査する（R06）。
            int repIndex = SelectRepresentativeInstance(
                resolvedTargetGroupId,
                chainIndex,
                pickChainIndex,
                depthRatio,
                pickDepthRatio,
                pickOriginSlotKey,
                anchors,
                aCount,
                instances,
                count,
                activeOrLockedInstanceIndex: activeInstance,
                forUiPreview: false,
                out unresolvedReason);

            if (repIndex < 0 || unresolvedReason != SkirtGrabUnresolvedReason.None)
            {
                if (unresolvedReason == SkirtGrabUnresolvedReason.None)
                    unresolvedReason = SkirtGrabUnresolvedReason.GroupDisallowedOrMissing;
                return false;
            }

            if (mode == SkirtGrabSlotMode.ExactPickAnchor || mode == SkirtGrabSlotMode.DepthOnlyEdited)
            {
                if (aCount <= 0)
                {
                    unresolvedReason = SkirtGrabUnresolvedReason.OutOfRangeChain;
                    return false;
                }

                // R05: 基準一致・深度のみ変更でも代表元の ChainIndex 自体が代表実体の構築鎖数未満であることを検証する。
                if (chainIndex >= instances[repIndex].BuiltChainCount)
                {
                    unresolvedReason = SkirtGrabUnresolvedReason.OutOfRangeChain;
                    return false;
                }

                int resolvedAny = 0;
                for (int i = 0; i < count; i++)
                {
                    ref SkirtGrabInstanceView inst = ref instances[i];
                    if (!inst.AllowGrab || inst.BuiltChainCount <= 0) continue;
                    if (!string.Equals(inst.PhysicsGroupId, resolvedTargetGroupId, StringComparison.Ordinal)) continue;

                    if (!TryFindUniqueAnchorForInstance(in inst, anchors, aCount, out SkirtGrabAnchorView anchor))
                    {
                        continue;
                    }

                    // R05: 個別アンカーの -1 は解決不能。また構築鎖数以上も丸めず拒否する。
                    if (anchor.ChainIndex < 0 || anchor.ChainIndex > MaxManualChainIndex || anchor.ChainIndex >= inst.BuiltChainCount)
                    {
                        if (i == repIndex)
                        {
                            for (int k = 0; k < count; k++) outResolvedChains[k] = -1;
                            unresolvedReason = SkirtGrabUnresolvedReason.OutOfRangeChain;
                            return false;
                        }
                        continue;
                    }

                    outResolvedChains[i] = anchor.ChainIndex;
                    outResolvedDepths[i] = mode == SkirtGrabSlotMode.ExactPickAnchor ? anchor.DepthRatio : depthRatio;
                    resolvedAny++;
                }

                if (resolvedAny <= 0 || (!string.IsNullOrEmpty(pickOriginSlotKey) && outResolvedChains[repIndex] < 0))
                {
                    for (int k = 0; k < count; k++) outResolvedChains[k] = -1;
                    unresolvedReason = SkirtGrabUnresolvedReason.OutOfRangeChain;
                    return false;
                }

                if (outResolvedChains[repIndex] >= 0)
                {
                    primaryInstanceIndex = repIndex;
                }
                else
                {
                    for (int i = 0; i < count; i++)
                    {
                        if (outResolvedChains[i] >= 0 && (primaryInstanceIndex < 0 ||
                            IsBetterCanonicalCandidate(in instances[i], in instances[primaryInstanceIndex])))
                            primaryInstanceIndex = i;
                    }
                }
                return primaryInstanceIndex >= 0;
            }

            // Mode == ChainEdited: 明示代表元 repIndex から各インスタンスへ毎回写像する。
            ref SkirtGrabInstanceView primary = ref instances[repIndex];
            // R05/C2: 範囲外検証を自己返却より前に置く。
            if (chainIndex < 0 || chainIndex > MaxManualChainIndex || chainIndex >= primary.BuiltChainCount)
            {
                unresolvedReason = SkirtGrabUnresolvedReason.OutOfRangeChain;
                return false;
            }

            bool primaryAngleValid = primary.InitialAnglesValid != null
                && chainIndex < primary.InitialAnglesValid.Length
                && primary.InitialAnglesValid[chainIndex]
                && primary.InitialAnglesRad != null
                && chainIndex < primary.InitialAnglesRad.Length
                && IsFinite(primary.InitialAnglesRad[chainIndex]);
            float primaryAngleRad = primaryAngleValid ? primary.InitialAnglesRad[chainIndex] : float.NaN;

            int mappedCount = 0;
            bool sawDegenerateRingMap = false;
            for (int i = 0; i < count; i++)
            {
                ref SkirtGrabInstanceView inst = ref instances[i];
                if (!inst.AllowGrab || inst.BuiltChainCount <= 0) continue;
                if (!string.Equals(inst.PhysicsGroupId, resolvedTargetGroupId, StringComparison.Ordinal)) continue;

                int mappedChain;
                if (i == repIndex)
                {
                    mappedChain = chainIndex;
                }
                else
                {
                    mappedChain = MapChainAcrossTopology(
                        inst.Topology,
                        chainIndex,
                        primary.BuiltChainCount,
                        inst.BuiltChainCount,
                        inst.InitialAnglesRad,
                        inst.InitialAnglesValid,
                        primaryAngleRad,
                        primaryAngleValid);
                    if (mappedChain < 0 && inst.Topology == SkirtChainTopology.Ring)
                    {
                        sawDegenerateRingMap = true;
                    }
                }

                if (mappedChain < 0 || mappedChain >= inst.BuiltChainCount)
                {
                    continue;
                }

                outResolvedChains[i] = mappedChain;
                outResolvedDepths[i] = depthRatio;
                mappedCount++;
            }

            if (mappedCount <= 0 || outResolvedChains[repIndex] < 0)
            {
                for (int k = 0; k < count; k++) outResolvedChains[k] = -1;
                unresolvedReason = sawDegenerateRingMap
                    ? SkirtGrabUnresolvedReason.DegenerateGeometry
                    : SkirtGrabUnresolvedReason.OutOfRangeChain;
                return false;
            }

            if (sawDegenerateRingMap)
            {
                // 代表実体は有効だが他 Ring 実体が退化で写像不能な場合、退化側には角度 0 を入れず未適用(-1)のまま理由を通知する。
                unresolvedReason = SkirtGrabUnresolvedReason.DegenerateGeometry;
            }

            primaryInstanceIndex = repIndex;
            return true;
        }

        // ---- C3 / R06: 生存中の再構築における原根 Transform 対応での旧番号 → 新番号自動引き直し ----

        /// <summary>
        /// Rebuild 直前のスロット設定を元のチェーン根へ対応付けて採取する。
        /// 基準・現在のチェーン根と全アンカーの対応を確定できた場合だけ <c>HasValidSnapshot</c> が true になる。
        /// </summary>
        /// <param name="activeInstance">現在掴んでいる実体のインデックス（なければ -1）。</param>
        public static SkirtLiveGrabSlotSnapshot<TBone> CaptureLiveGrabSlotSnapshot<TBone>(
            SkirtLiveGrabSlotState slot,
            IList<SkirtLiveInstanceDescriptor<TBone>> oldInstances, int activeInstance = -1)
            where TBone : class
        {
            var snap = new SkirtLiveGrabSlotSnapshot<TBone>();
            if (slot == null || oldInstances == null || oldInstances.Count == 0) return snap;
            if (slot.ChainIndex < 0 && slot.PickChainIndex < 0 && slot.Anchors.Count == 0) return snap;

            int oldCount = oldInstances.Count;
            var views = new SkirtGrabInstanceView[oldCount];
            for (int i = 0; i < oldCount; i++)
            {
                var d = oldInstances[i];
                views[i] = new SkirtGrabInstanceView
                {
                    SlotKey = d != null ? (d.SlotKey ?? string.Empty) : string.Empty,
                    OriginSlotKey = d != null ? (d.OriginSlotKey ?? string.Empty) : string.Empty,
                    SlotKeys = d != null ? d.SlotKeys : null,
                    PhysicsGroupId = d != null ? (d.PhysicsGroupId ?? string.Empty) : string.Empty,
                    AllowGrab = d != null && d.AllowGrab,
                    IsSharedBody = d != null && d.IsSharedBody,
                    NearestPointIndex = i == activeInstance ? 0 : -1,
                    BuiltChainCount = d != null && d.OriginalChainRoots != null ? d.OriginalChainRoots.Length : 0
                };
            }

            var anchorArr = slot.Anchors.ToArray();
            string targetGroup = ResolveEffectiveTargetGroup(
                slot.TargetGroupId,
                string.Empty,
                slot.ChainIndex >= 0 ? slot.ChainIndex : (slot.PickChainIndex >= 0 ? slot.PickChainIndex : 0),
                slot.PickChainIndex,
                slot.PickOriginSlotKey,
                anchorArr,
                anchorArr.Length,
                views,
                oldCount,
                allowNearestFallback: activeInstance >= 0,
                out _,
                out SkirtGrabUnresolvedReason grpFail);

            if (string.IsNullOrEmpty(targetGroup) || grpFail != SkirtGrabUnresolvedReason.None)
                return snap;

            int repIdx = SelectRepresentativeInstance(
                targetGroup,
                slot.ChainIndex >= 0 ? slot.ChainIndex : (slot.PickChainIndex >= 0 ? slot.PickChainIndex : 0),
                slot.PickChainIndex,
                slot.DepthRatio,
                slot.PickDepthRatio,
                slot.PickOriginSlotKey,
                anchorArr,
                anchorArr.Length,
                views,
                oldCount,
                activeOrLockedInstanceIndex: -1,
                forUiPreview: false,
                out SkirtGrabUnresolvedReason repFail);

            if (repFail != SkirtGrabUnresolvedReason.None || repIdx < 0) return snap;
            // 旧版の表示用代表を実際に Pick した代表として保存しない。
            if (string.IsNullOrEmpty(slot.PickOriginSlotKey) && anchorArr.Length > 1)
            {
                int candidates = 0;
                for (int a = 0; a < anchorArr.Length; a++)
                    if (anchorArr[a].ChainIndex == slot.PickChainIndex &&
                        Math.Abs(anchorArr[a].DepthRatio - slot.PickDepthRatio) < PickDepthEpsilon) candidates++;
                if (candidates != 1) return snap;
            }

            snap.PhysicsGroupId = targetGroup;
            snap.CapturedChainIndex = slot.ChainIndex;
            snap.CapturedPickIndex = slot.PickChainIndex;
            snap.CapturedOriginKey = slot.PickOriginSlotKey;
            snap.CapturedTargetGroup = slot.TargetGroupId;
            snap.CapturedDepthRatio = slot.DepthRatio;
            snap.CapturedPickDepthRatio = slot.PickDepthRatio;
            var roots = oldInstances[repIdx].OriginalChainRoots;
            if (IsValidManualChainDomain(slot.PickChainIndex) && slot.PickChainIndex < roots.Length)
                snap.PickOriginBone = roots[slot.PickChainIndex];
            if (IsValidManualChainDomain(slot.ChainIndex) && slot.ChainIndex < roots.Length)
                snap.CurrentChainBone = roots[slot.ChainIndex];
            if ((slot.PickChainIndex >= 0 && snap.PickOriginBone == null) ||
                (slot.ChainIndex >= 0 && snap.CurrentChainBone == null)) return snap;

            for (int i = 0; i < oldCount; i++)
            {
                var d = oldInstances[i];
                if (d == null || !d.AllowGrab || !string.Equals(d.PhysicsGroupId, targetGroup, StringComparison.Ordinal))
                    continue;
                if (d.OriginalChainRoots == null) continue;

                if (TryFindUniqueAnchorForInstance(in views[i], anchorArr, anchorArr.Length, out SkirtGrabAnchorView anc))
                {
                    if (anc.ChainIndex >= 0 && anc.ChainIndex < d.OriginalChainRoots.Length && d.OriginalChainRoots[anc.ChainIndex] != null)
                    {
                        var bone = d.OriginalChainRoots[anc.ChainIndex];
                        snap.AnchorBones.Add(bone);
                        snap.AnchorDepths.Add(anc.DepthRatio);
                        snap.AnchorSlotKeys.Add(anc.SlotKey);
                        snap.AnchorChainIndices.Add(anc.ChainIndex);
                    }
                }
            }

            snap.HasValidSnapshot = (snap.PickOriginBone != null || snap.CurrentChainBone != null) &&
                snap.AnchorBones.Count == anchorArr.Length;
            return snap;
        }

        /// <summary>
        /// 採取済みの原根スナップショットから、再構築後の新インスタンス群（合併・逆分割後）へ
        /// <c>PickOriginSlotKey</c>・<c>PickChainIndex</c>・<c>ChainIndex</c>・<c>Anchors</c> を自動引き直しする。
        /// </summary>
        public static bool RemapLiveGrabSlotAfterRebuild<TBone>(
            SkirtLiveGrabSlotState slot,
            SkirtLiveGrabSlotSnapshot<TBone> snapshot,
            IList<SkirtLiveInstanceDescriptor<TBone>> newInstances)
            where TBone : class
        {
            if (slot == null || snapshot == null || !snapshot.HasValidSnapshot ||
                newInstances == null || newInstances.Count == 0)
            {
                return false;
            }

            // アクセ待機中の再 Pick や Timeline の新しい値を古いスナップショットで上書きしない。
            if (slot.TargetGroupId != snapshot.CapturedTargetGroup || slot.ChainIndex != snapshot.CapturedChainIndex ||
                slot.PickChainIndex != snapshot.CapturedPickIndex || slot.PickOriginSlotKey != snapshot.CapturedOriginKey)
                return false;

            int pickInst = -1, pickChain = -1, currentInst = -1, currentChain = -1;
            string group = snapshot.PhysicsGroupId;
            if (snapshot.PickOriginBone != null &&
                !TryFindBoneInInstances(newInstances, group, snapshot.PickOriginBone, out pickInst, out pickChain))
                return false;
            if (snapshot.CurrentChainBone != null &&
                !TryFindBoneInInstances(newInstances, group, snapshot.CurrentChainBone, out currentInst, out currentChain))
                return false;

            // 逆分割で編集鎖と基準鎖が別の実体へ分かれると、同一の添字で基準に戻ったと誤認し得る。
            int origin = currentInst >= 0 ? currentInst : pickInst;
            if (origin < 0) return false;
            if (pickInst != origin) pickChain = UnsetPickChainIndex;

            var selected = new int[newInstances.Count];
            var selectedChains = new int[newInstances.Count];
            for (int a = 0; a < snapshot.AnchorBones.Count; a++)
            {
                var bone = snapshot.AnchorBones[a];
                if (!TryFindBoneInInstances(newInstances, group, bone, out int i, out int chain)) return false;
                int prev = selected[i] - 1;
                if (prev < 0 || ReferenceEquals(bone, snapshot.PickOriginBone) ||
                    (!ReferenceEquals(snapshot.AnchorBones[prev], snapshot.PickOriginBone) &&
                     string.CompareOrdinal(snapshot.AnchorSlotKeys[a], snapshot.AnchorSlotKeys[prev]) < 0))
                {
                    selected[i] = a + 1;
                    selectedChains[i] = chain;
                }
            }

            // 全照合の成功後にだけ更新する。未 Pick の Auto 解決先や旧 v14 の推測値は永続化しない。
            if (!string.IsNullOrEmpty(slot.PickOriginSlotKey))
                slot.PickOriginSlotKey = newInstances[origin].OriginSlotKey;
            slot.PickChainIndex = pickChain;
            if (currentInst >= 0) slot.ChainIndex = currentChain;
            slot.Anchors.Clear();
            for (int i = 0; i < selected.Length; i++)
            {
                int a = selected[i] - 1;
                if (a < 0) continue;
                var inst = newInstances[i];
                slot.Anchors.Add(new SkirtGrabAnchorView
                {
                    SlotKey = inst.OriginSlotKey,
                    ChainIndex = selectedChains[i],
                    DepthRatio = snapshot.AnchorDepths[a]
                });
            }
            return true;
        }

        /// <summary>
        /// P1-03 / P2-06: 採取後にスロット設定が置換・編集されたか（入力の陳腐化）を判定する。
        /// true の場合は原根同定の失敗ではないため、保留スナップショットを失効させて通常解決へ流す。
        /// </summary>
        public static bool IsLiveGrabSnapshotInputStale<TBone>(
            SkirtLiveGrabSlotState slot,
            SkirtLiveGrabSlotSnapshot<TBone> snapshot)
            where TBone : class
        {
            if (slot == null || snapshot == null || !snapshot.HasValidSnapshot) return true;
            if (slot.TargetGroupId != snapshot.CapturedTargetGroup ||
                slot.ChainIndex != snapshot.CapturedChainIndex ||
                slot.PickChainIndex != snapshot.CapturedPickIndex ||
                slot.PickOriginSlotKey != snapshot.CapturedOriginKey)
            {
                return true;
            }
            if (Math.Abs(slot.DepthRatio - snapshot.CapturedDepthRatio) > PickDepthEpsilon) return true;
            if (Math.Abs(slot.PickDepthRatio - snapshot.CapturedPickDepthRatio) > PickDepthEpsilon) return true;
            if (slot.Anchors.Count != snapshot.AnchorChainIndices.Count) return true;

            for (int i = 0; i < slot.Anchors.Count; i++)
            {
                var anchor = slot.Anchors[i];
                if (anchor.ChainIndex != snapshot.AnchorChainIndices[i]) return true;
                if (!string.Equals(anchor.SlotKey, snapshot.AnchorSlotKeys[i], StringComparison.Ordinal)) return true;
                if (Math.Abs(anchor.DepthRatio - snapshot.AnchorDepths[i]) > PickDepthEpsilon) return true;
            }
            return false;
        }

        /// <summary>
        /// 指定グループの許可済み実体から、チェーン根が同じ参照のチェーンを探す。
        /// 複数箇所で見つかった場合や、チェーン番号が手動指定の範囲外の場合は失敗とする。
        /// </summary>
        private static bool TryFindBoneInInstances<TBone>(
            IList<SkirtLiveInstanceDescriptor<TBone>> instances, string group, TBone bone,
            out int instanceIndex, out int chainIndex) where TBone : class
        {
            instanceIndex = chainIndex = -1;
            for (int i = 0; i < instances.Count; i++)
            {
                var d = instances[i];
                if (d == null || !d.AllowGrab || d.PhysicsGroupId != group || d.OriginalChainRoots == null) continue;
                for (int j = 0; j < d.OriginalChainRoots.Length; j++)
                {
                    if (!ReferenceEquals(d.OriginalChainRoots[j], bone)) continue;
                    if (instanceIndex >= 0 || !IsValidManualChainDomain(j)) return false;
                    instanceIndex = i;
                    chainIndex = j;
                }
            }
            return instanceIndex >= 0;
        }

        /// <summary>
        /// StudioItem のワールド座標をスケール非依存で算出する:
        /// <c>targetPos + targetRot * localOffset</c>。
        /// </summary>
        public static void ComputeGrabTargetPosition(
            float posX, float posY, float posZ,
            float rotX, float rotY, float rotZ, float rotW,
            float offsetX, float offsetY, float offsetZ,
            out float resultX, out float resultY, out float resultZ)
        {
            float tx = 2f * (rotY * offsetZ - rotZ * offsetY);
            float ty = 2f * (rotZ * offsetX - rotX * offsetZ);
            float tz = 2f * (rotX * offsetY - rotY * offsetX);
            float rx = offsetX + rotW * tx + (rotY * tz - rotZ * ty);
            float ry = offsetY + rotW * ty + (rotZ * tx - rotX * tz);
            float rz = offsetZ + rotW * tz + (rotX * ty - rotY * tx);
            resultX = posX + rx;
            resultY = posY + ry;
            resultZ = posZ + rz;
        }

        /// <summary>
        /// 外部 Grab ターゲットのキャッシュ署名
        /// (TargetType, TargetObjectKey, TargetSubPath, TargetGroupId) が前回から変化したかを値比較する。
        /// </summary>
        public static bool ExternalSignatureChanged(
            int typeA, int keyA, string subPathA, string groupIdA,
            int typeB, int keyB, string subPathB, string groupIdB)
        {
            if (typeA != typeB || keyA != keyB) return true;
            if (!string.Equals(subPathA ?? string.Empty, subPathB ?? string.Empty, StringComparison.Ordinal)) return true;
            if (!string.Equals(groupIdA ?? string.Empty, groupIdB ?? string.Empty, StringComparison.Ordinal)) return true;
            return false;
        }
    }
}
