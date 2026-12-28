using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Serialization;
using SPCR;
using SPCRSkirt.Compat;
using SPCRSkirt.Core;
using UnityEngine;

namespace SPCRSkirt.Config
{
    /// <summary>チェーン同士を輪としてつなぐかの指定。</summary>
    public enum SkirtLoopMode
    {
        /// <summary>検出結果に従う。</summary>
        Auto,
        /// <summary>常に輪としてつなぐ。</summary>
        ForceLoop,
        /// <summary>常に開いた形として扱う。</summary>
        ForceOpen
    }

    /// <summary>Grab スロットがスカートを引き寄せる対象の種別。値は XML に保存される。</summary>
    public enum SkirtGrabTargetType
    {
        /// <summary>対象なし。</summary>
        None = 0,
        /// <summary>自分の左手。</summary>
        SelfLeftHand = 1,
        /// <summary>自分の右手。</summary>
        SelfRightHand = 2,
        /// <summary>他キャラの左手。</summary>
        OtherCharaLeftHand = 3,
        /// <summary>他キャラの右手。</summary>
        OtherCharaRightHand = 4,
        /// <summary>Studio のアイテム（その FK ボーンなどの子要素を含む）。</summary>
        StudioItem = 5
    }

    /// <summary>グループ内インスタンスの物理実行順。</summary>
    public enum SkirtExecutionOrder
    {
        /// <summary>通常の順序で実行する。</summary>
        Default = 0,
        /// <summary>通常の順序のグループが終わった後に実行する。</summary>
        AfterDefault = 1
    }

    /// <summary>物理グループの安定識別子（既定 "skirt"）。</summary>
    public static class PhysicsGroupIds
    {
        /// <summary>既定グループの ID。</summary>
        public const string Default = "skirt";
    }

    /// <summary>Grab スロットが 1 つのインスタンス（スロット）内で掴む位置。Pick 時にインスタンスごとに保存する。</summary>
    [Serializable]
    public class GrabInstanceAnchor
    {
        /// <summary>掴むスロットのキー。</summary>
        public string SlotKey = string.Empty;
        /// <summary>掴むチェーンの番号。-1 は解決不能。</summary>
        public int ChainIndex = -1;
        /// <summary>チェーン上の深度比。0 = ルート直下の点、1 = 先端。</summary>
        public float DepthRatio = 0.85f;

        /// <summary>値を正規化した複製を作る。範囲外のチェーン番号は解決不能（-1）にする。</summary>
        public GrabInstanceAnchor Clone()
        {
            return new GrabInstanceAnchor
            {
                SlotKey = SlotKey ?? string.Empty,
                ChainIndex = SkirtGrabMath.NormalizeAnchorChainIndex(ChainIndex),
                DepthRatio = DepthRatio
            };
        }
    }

    /// <summary>Grab スロット 1 個分の設定。</summary>
    [Serializable]
    public class SkirtGrabSlotConfig
    {
        /// <summary>スロットが有効か。</summary>
        public bool Enabled = false;
        /// <summary>引き寄せる対象の種別。</summary>
        public SkirtGrabTargetType TargetType = SkirtGrabTargetType.None;
        /// <summary>外部対象（他キャラ・Studio アイテム）の Studio シーン内 ID。-1 は未指定。</summary>
        public int TargetObjectKey = -1;
        /// <summary>Studio アイテム内の子要素へのパス。空文字はアイテムのルート。</summary>
        public string TargetSubPath = string.Empty;

        /// <summary>
        /// Grab 対象グループの安定識別子。空文字 "" = Auto（AllowGrab == true の全グループから探索）。
        /// Auto 解決結果はこのフィールドへ書き戻さず、ランタイム volatile 配列でのみ保持する。
        /// </summary>
        public string TargetGroupId = string.Empty;

        /// <summary>掴むチェーンの番号。-1 = Auto、0〜63 = 手動指定。</summary>
        public int ChainIndex = -1;
        /// <summary>Pick 実行時の代表チェーン index（Pick 基準値。-1 = 未 Pick）。</summary>
        public int PickChainIndex = -1;
        /// <summary>Pick 実行時の代表元スロット識別子（空文字 "" = 不明／旧 v14 互換。合併成分は決定論的複合キー）。</summary>
        public string PickOriginSlotKey = string.Empty;
        /// <summary>Pick 実行時の代表深度比（Pick 基準値）。</summary>
        public float PickDepthRatio = 0.85f;
        /// <summary>チェーン上の掴む位置の深度比。0 = ルート直下の点、1 = 先端。</summary>
        public float DepthRatio = 0.85f;
        /// <summary>Grab の強さ（0〜1）。1 で完全に固定し、0 では作用しない。</summary>
        public float Weight = 1.00f;
        /// <summary>対象の向きを基準とした、掴む位置のオフセット（m、各軸 ±0.30）。</summary>
        public Vector3Dto LocalOffset = new Vector3Dto(0f, 0f, 0f);
        /// <summary>L2 のメッシュを対象へつまみ寄せる強さ（0〜1）。0 ではつまみ変形を行わない。</summary>
        public float PinchSharpness = 0.70f;

        // NOTE: このリストを宣言時に初期化しないこと。XmlSerializer は null でないコレクションに
        // 読み込んだ要素を追加するため、既定値が重複してしまう。
        // 代わりに Normalize() で遅延生成する。
        /// <summary>Pick 時に保存した、インスタンスごとの掴む位置。</summary>
        [XmlArray("Anchors")]
        [XmlArrayItem("Anchor")]
        public List<GrabInstanceAnchor> Anchors;

        /// <summary>スロット番号に応じた既定の対象種別を返す。0 = 自分の左手、1 = 自分の右手、それ以外 = なし。</summary>
        public static SkirtGrabTargetType GetDefaultTargetType(int slotIndex)
        {
            return slotIndex == 0 ? SkirtGrabTargetType.SelfLeftHand
                : slotIndex == 1 ? SkirtGrabTargetType.SelfRightHand
                : SkirtGrabTargetType.None;
        }

        /// <summary>スロット番号に応じた既定の設定を作る。</summary>
        public static SkirtGrabSlotConfig CreateDefault(int slotIndex)
        {
            return new SkirtGrabSlotConfig
            {
                TargetType = GetDefaultTargetType(slotIndex)
            };
        }

        /// <summary>ユーザーが設定を変更したスロットか。有効化、既定以外の対象、チェーンやグループの指定、アンカーの有無で判定する。</summary>
        public bool HasConfiguredState(int slotIndex)
        {
            var defaultTarget = GetDefaultTargetType(slotIndex);
            return Enabled
                || (TargetType != SkirtGrabTargetType.None && TargetType != defaultTarget)
                || ChainIndex >= 0
                || !string.IsNullOrEmpty(TargetGroupId)
                || (Anchors != null && Anchors.Count > 0);
        }

        /// <summary>アンカーも含めて複製する。チェーン番号は複製時に検査する。</summary>
        public SkirtGrabSlotConfig Clone()
        {
            return new SkirtGrabSlotConfig
            {
                Enabled = Enabled,
                TargetType = TargetType,
                TargetObjectKey = TargetObjectKey,
                TargetSubPath = TargetSubPath ?? string.Empty,
                TargetGroupId = TargetGroupId ?? string.Empty,
                ChainIndex = SkirtGrabMath.NormalizeSlotChainIndex(ChainIndex),
                PickChainIndex = SkirtGrabMath.NormalizePickChainIndex(PickChainIndex),
                PickOriginSlotKey = PickOriginSlotKey ?? string.Empty,
                PickDepthRatio = PickDepthRatio,
                DepthRatio = DepthRatio,
                Weight = Weight,
                LocalOffset = LocalOffset != null ? LocalOffset.Clone() : new Vector3Dto(0f, 0f, 0f),
                PinchSharpness = PinchSharpness,
                Anchors = CloneAnchors(Anchors)
            };
        }

        /// <summary>アンカーの一覧を複製する。null の要素は取り除く。</summary>
        private static List<GrabInstanceAnchor> CloneAnchors(List<GrabInstanceAnchor> src)
        {
            var list = new List<GrabInstanceAnchor>();
            if (src == null) return list;
            for (int i = 0; i < src.Count; i++)
            {
                if (src[i] != null) list.Add(src[i].Clone());
            }
            return list;
        }

        /// <summary>保存値を有効な範囲に正規化する。null の補完、外部対象以外でのシーン参照の消去、チェーン番号の検査を行う。</summary>
        public void Normalize()
        {
            // enum 定義外の保存値（破損／将来 XML）は None へフォールバック。
            if (TargetType < SkirtGrabTargetType.None || TargetType > SkirtGrabTargetType.StudioItem)
            {
                TargetType = SkirtGrabTargetType.None;
            }

            if (TargetSubPath == null) TargetSubPath = string.Empty;
            if (TargetGroupId == null) TargetGroupId = string.Empty;
            if (PickOriginSlotKey == null) PickOriginSlotKey = string.Empty;

            // 外部ターゲット（他キャラ手・Studio アイテム/FK）でないスロットはシーン参照 ID /
            // FK サブパスを使わない。XML へ旧シーン ID が残らないよう正規化する。
            if (!SPCRSkirtConfig.IsExternalGrabTargetType(TargetType))
            {
                TargetObjectKey = -1;
                TargetSubPath = string.Empty;
            }
            // R05: [-1, 63] クランプ前に元値を検査し、64->63 化けや -2->-1(Auto) 化けを遮断する。
            ChainIndex = SkirtGrabMath.NormalizeSlotChainIndex(ChainIndex);
            PickChainIndex = SkirtGrabMath.NormalizePickChainIndex(PickChainIndex);
            PickDepthRatio = Mathf.Clamp(PickDepthRatio, 0.00f, 1.00f);
            DepthRatio = Mathf.Clamp(DepthRatio, 0.00f, 1.00f);
            Weight = Mathf.Clamp01(Weight);
            PinchSharpness = Mathf.Clamp01(PinchSharpness);
            if (LocalOffset == null) LocalOffset = new Vector3Dto(0f, 0f, 0f);
            LocalOffset.X = Mathf.Clamp(LocalOffset.X, -0.30f, 0.30f);
            LocalOffset.Y = Mathf.Clamp(LocalOffset.Y, -0.30f, 0.30f);
            LocalOffset.Z = Mathf.Clamp(LocalOffset.Z, -0.30f, 0.30f);
            if (Anchors == null) Anchors = new List<GrabInstanceAnchor>();
            else
            {
                for (int i = Anchors.Count - 1; i >= 0; i--)
                {
                    if (Anchors[i] == null) Anchors.RemoveAt(i);
                    else
                    {
                        if (Anchors[i].SlotKey == null) Anchors[i].SlotKey = string.Empty;
                        Anchors[i].ChainIndex = SkirtGrabMath.NormalizeAnchorChainIndex(Anchors[i].ChainIndex);
                        Anchors[i].DepthRatio = Mathf.Clamp(Anchors[i].DepthRatio, 0.00f, 1.00f);
                    }
                }
            }
        }
    }

    /// <summary>
    /// ユーザー管理の物理グループ（統合単位）。未所属スロットは OFF として扱われる。
    /// </summary>
    [Serializable]
    public class PhysicsGroupConfig
    {
        /// <summary>グループを識別する ID。</summary>
        public string GroupId = PhysicsGroupIds.Default;
        /// <summary>UI に表示するグループ名。</summary>
        public string DisplayName = string.Empty;
        /// <summary>参照するプリセットの名前。空文字ならキャラ共通の物理設定を使う。</summary>
        public string PresetName = string.Empty;

        /// <summary>
        /// 遅延生成のグループ固有物理スナップショット。null の間は <see cref="PresetName"/> か
        /// キャラ共通物理を参照し、ユーザーが実編集した瞬間のみ生成する。
        /// </summary>
        public SPCRSkirtConfig CustomPhysics = null;

        /// <summary>このグループを Grab の対象にするか。</summary>
        public bool AllowGrab = false;
        /// <summary>このグループで Surface Deform（L2）を使うか。</summary>
        public bool EnableSurfaceDeform = false;
        /// <summary>衝突させる体の部位。キャラ全体で無効にした部位は除外される。</summary>
        public BodyColliderPartMask ColliderMask = BodyColliderPartMask.None;
        /// <summary>L2 の稼働中に、手と前腕を L1 のコライダーではなく L2 の一方向の押し込みで処理するか。</summary>
        public bool UseHandArmOuterPusher = true;
        /// <summary>各点が元のアニメーション位置から離れられる最大距離（m）。-1 は無制限。</summary>
        public float MovableLimitRadius = -1f;
        /// <summary>物理の実行順。値は <see cref="SkirtExecutionOrder"/> に対応する。</summary>
        public int ExecutionOrder = 0;
        /// <summary>スカートの頂点に残る体ボーンのウェイトを減らす強さ（0〜1）。0 は無効。</summary>
        public float WeightCleanupStrength = 0.0f;

        /// <summary>固有の物理設定も含めて複製する。</summary>
        public PhysicsGroupConfig Clone()
        {
            return new PhysicsGroupConfig
            {
                GroupId = GroupId ?? string.Empty,
                DisplayName = DisplayName ?? string.Empty,
                PresetName = PresetName ?? string.Empty,
                CustomPhysics = CustomPhysics != null ? CustomPhysics.ClonePhysicsSnapshot() : null,
                AllowGrab = AllowGrab,
                EnableSurfaceDeform = EnableSurfaceDeform,
                ColliderMask = ColliderMask,
                UseHandArmOuterPusher = UseHandArmOuterPusher,
                MovableLimitRadius = MovableLimitRadius,
                ExecutionOrder = ExecutionOrder,
                WeightCleanupStrength = WeightCleanupStrength
            };
        }

        /// <summary>null を補い、可動半径、実行順、ウェイト整理の強さを有効な範囲に正規化する。</summary>
        public void Normalize()
        {
            if (GroupId == null) GroupId = string.Empty;
            if (DisplayName == null) DisplayName = string.Empty;
            if (PresetName == null) PresetName = string.Empty;
            if (MovableLimitRadius < 0f) MovableLimitRadius = -1f;
            else if (MovableLimitRadius > 0.50f) MovableLimitRadius = 0.50f;
            else if (MovableLimitRadius < 0.01f) MovableLimitRadius = 0.01f;
            if (ExecutionOrder != 1) ExecutionOrder = 0;
            if (float.IsNaN(WeightCleanupStrength) || float.IsInfinity(WeightCleanupStrength)) WeightCleanupStrength = 0f;
            else WeightCleanupStrength = Mathf.Clamp01(WeightCleanupStrength);
        }
    }

    /// <summary>スロット（経路ベース一意キー）の所属グループと深度上限。</summary>
    [Serializable]
    public class SlotGroupAssignment
    {
        /// <summary>Auto（自動深度）を表す MaxDepth 値。</summary>
        public const int AutoDepth = 0;
        /// <summary>手動指定の最小深度。0=Auto、1 は異常値として 2 へ正規化される。</summary>
        public const int MinManualDepth = 2;
        /// <summary>手動指定の最大深度（旧上限 6 から 16 へ拡張）。</summary>
        public const int MaxExplicitDepth = 16;

        /// <summary>スロットのキー。</summary>
        public string SlotKey = string.Empty;
        /// <summary>所属先グループ ID。空文字 "" = 明示的 OFF（未所属）。</summary>
        public string GroupId = string.Empty;
        /// <summary>ルートを含むチェーンのボーン数の上限。<see cref="AutoDepth"/> は自動。</summary>
        public int MaxDepth = 0;

        /// <summary>同じ内容の複製を作る。</summary>
        public SlotGroupAssignment Clone()
        {
            return new SlotGroupAssignment
            {
                SlotKey = SlotKey ?? string.Empty,
                GroupId = GroupId ?? string.Empty,
                MaxDepth = MaxDepth
            };
        }

        /// <summary>null を補い、深度の上限を <see cref="AutoDepth"/> または手動指定の範囲に正規化する。</summary>
        public void Normalize()
        {
            if (SlotKey == null) SlotKey = string.Empty;
            if (GroupId == null) GroupId = string.Empty;
            if (MaxDepth < 0) MaxDepth = AutoDepth;
            else if (MaxDepth == 1) MaxDepth = MinManualDepth;
            else if (MaxDepth > MaxExplicitDepth) MaxDepth = MaxExplicitDepth;
        }
    }

    /// <summary>1 部位（または左右対称ペア）分のコライダー形状・位置微調整パラメータ。</summary>
    [Serializable]
    public class ColliderPartTuning
    {
        /// <summary>半径の倍率。</summary>
        public float RadiusScale = 1.0f;
        /// <summary>半径に加えるオフセット（m）。</summary>
        public float RadiusOffset = 0.0f;
        /// <summary>長さの倍率。</summary>
        public float LengthScale = 1.0f;
        /// <summary>位置のオフセット（m）。</summary>
        public Vector3Dto PositionOffset = new Vector3Dto(0f, 0f, 0f);

        /// <summary>同じ内容の複製を作る。</summary>
        public ColliderPartTuning Clone()
        {
            return new ColliderPartTuning
            {
                RadiusScale = RadiusScale,
                RadiusOffset = RadiusOffset,
                LengthScale = LengthScale,
                PositionOffset = PositionOffset != null ? PositionOffset.Clone() : new Vector3Dto(0f, 0f, 0f)
            };
        }

        /// <summary>各値を有効な範囲に制限する。</summary>
        public void Normalize()
        {
            RadiusScale = Mathf.Clamp(RadiusScale, 0.1f, 3.0f);
            RadiusOffset = Mathf.Clamp(RadiusOffset, -0.20f, 0.20f);
            LengthScale = Mathf.Clamp(LengthScale, 0.0f, 3.0f);
            if (PositionOffset == null) PositionOffset = new Vector3Dto(0f, 0f, 0f);
            PositionOffset.X = Mathf.Clamp(PositionOffset.X, -0.15f, 0.15f);
            PositionOffset.Y = Mathf.Clamp(PositionOffset.Y, -0.15f, 0.15f);
            PositionOffset.Z = Mathf.Clamp(PositionOffset.Z, -0.15f, 0.15f);
        }
    }

    /// <summary>キャラ共通 BodyMesh コライダーの形状パラメータ（部位別 14 系統・左右対称ミラー）。</summary>
    [Serializable]
    public class CharacterColliderConfig
    {
        /// <summary>全部位に共通する半径の倍率。</summary>
        public float GlobalRadiusScale = 1.0f;
        /// <summary>全部位に共通する半径のオフセット（m）。</summary>
        public float GlobalRadiusOffset = 0.0f;
        /// <summary>全部位に共通する長さの倍率。</summary>
        public float GlobalLengthScale = 1.0f;
        /// <summary>体のコライダーに触れた点へ与える摩擦（0〜1）。点側の <see cref="SPCRSkirtConfig.FrictionCurve"/> が掛かる。</summary>
        public float ColliderFriction = 0.12f;
        /// <summary>面衝突で食い込んだときの、押し出し方向の強制方法。</summary>
        public SPCRJointDynamicsCollider.ColliderForce SurfaceColliderForce = SPCRJointDynamicsCollider.ColliderForce.Off;

        /// <summary>頭の調整値。</summary>
        public ColliderPartTuning Head = new ColliderPartTuning();
        /// <summary>首の調整値。</summary>
        public ColliderPartTuning Neck = new ColliderPartTuning();
        /// <summary>胸部の調整値。</summary>
        public ColliderPartTuning Chest = new ColliderPartTuning();
        /// <summary>バストの調整値（左右共通）。</summary>
        public ColliderPartTuning Bust = new ColliderPartTuning();
        /// <summary>上腰部の調整値。</summary>
        public ColliderPartTuning UpperWaist = new ColliderPartTuning();
        /// <summary>腰の調整値。</summary>
        public ColliderPartTuning Waist = new ColliderPartTuning();
        /// <summary>骨盤の調整値。</summary>
        public ColliderPartTuning Pelvis = new ColliderPartTuning();
        /// <summary>尻の調整値（左右共通）。</summary>
        public ColliderPartTuning Butt = new ColliderPartTuning();
        /// <summary>肩の調整値（左右共通）。</summary>
        public ColliderPartTuning Shoulder = new ColliderPartTuning();
        /// <summary>上腕の調整値（左右共通）。</summary>
        public ColliderPartTuning UpperArm = new ColliderPartTuning();
        /// <summary>前腕の調整値（左右共通）。</summary>
        public ColliderPartTuning Forearm = new ColliderPartTuning();
        /// <summary>手の調整値（左右共通）。</summary>
        public ColliderPartTuning Hand = new ColliderPartTuning();
        /// <summary>太ももの調整値（左右共通）。</summary>
        public ColliderPartTuning Thigh = new ColliderPartTuning();
        /// <summary>ふくらはぎの調整値（左右共通）。</summary>
        public ColliderPartTuning Calf = new ColliderPartTuning();

        /// <summary>マスターミュート（キャラ全体の部位一括 OFF）。</summary>
        public BodyColliderPartMask DisabledParts = BodyColliderPartMask.None;

        /// <summary>部位に対応する調整値を返す。左右の部位は同じ調整値を共有する。対応する調整値がなければ null。</summary>
        /// <param name="part">対象の部位（単一のビット）。</param>
        /// <param name="mirrorLeftX">左側の部位で、位置オフセットの X を反転する必要があるか。</param>
        public ColliderPartTuning GetPartTuning(BodyColliderPartMask part, out bool mirrorLeftX)
        {
            mirrorLeftX = false;
            switch (part)
            {
                case BodyColliderPartMask.Head: return Head;
                case BodyColliderPartMask.Neck: return Neck;
                case BodyColliderPartMask.Chest: return Chest;
                case BodyColliderPartMask.BustL: mirrorLeftX = true; return Bust;
                case BodyColliderPartMask.BustR: return Bust;
                case BodyColliderPartMask.UpperWaist: return UpperWaist;
                case BodyColliderPartMask.Waist: return Waist;
                case BodyColliderPartMask.Pelvis: return Pelvis;
                case BodyColliderPartMask.ButtL: mirrorLeftX = true; return Butt;
                case BodyColliderPartMask.ButtR: return Butt;
                case BodyColliderPartMask.ShoulderL: mirrorLeftX = true; return Shoulder;
                case BodyColliderPartMask.ShoulderR: return Shoulder;
                case BodyColliderPartMask.UpperArmL: mirrorLeftX = true; return UpperArm;
                case BodyColliderPartMask.UpperArmR: return UpperArm;
                case BodyColliderPartMask.ForearmL: mirrorLeftX = true; return Forearm;
                case BodyColliderPartMask.ForearmR: return Forearm;
                case BodyColliderPartMask.HandL: mirrorLeftX = true; return Hand;
                case BodyColliderPartMask.HandR: return Hand;
                case BodyColliderPartMask.ThighL: mirrorLeftX = true; return Thigh;
                case BodyColliderPartMask.ThighR: return Thigh;
                case BodyColliderPartMask.CalfL: mirrorLeftX = true; return Calf;
                case BodyColliderPartMask.CalfR: return Calf;
                default: return null;
            }
        }

        private static ColliderPartTuning ClonePart(ColliderPartTuning p)
        {
            return p != null ? p.Clone() : new ColliderPartTuning();
        }

        private static ColliderPartTuning NormalizePart(ColliderPartTuning p)
        {
            if (p == null) p = new ColliderPartTuning();
            p.Normalize();
            return p;
        }

        /// <summary>全部位の調整値を含めて複製する。</summary>
        public CharacterColliderConfig Clone()
        {
            return new CharacterColliderConfig
            {
                GlobalRadiusScale = GlobalRadiusScale,
                GlobalRadiusOffset = GlobalRadiusOffset,
                GlobalLengthScale = GlobalLengthScale,
                ColliderFriction = ColliderFriction,
                SurfaceColliderForce = SurfaceColliderForce,
                Head = ClonePart(Head),
                Neck = ClonePart(Neck),
                Chest = ClonePart(Chest),
                Bust = ClonePart(Bust),
                UpperWaist = ClonePart(UpperWaist),
                Waist = ClonePart(Waist),
                Pelvis = ClonePart(Pelvis),
                Butt = ClonePart(Butt),
                Shoulder = ClonePart(Shoulder),
                UpperArm = ClonePart(UpperArm),
                Forearm = ClonePart(Forearm),
                Hand = ClonePart(Hand),
                Thigh = ClonePart(Thigh),
                Calf = ClonePart(Calf),
                DisabledParts = DisabledParts
            };
        }

        /// <summary>共通値と全部位の調整値を有効な範囲に制限する。欠けている部位は既定値で補う。</summary>
        public void Normalize()
        {
            GlobalRadiusScale = Mathf.Clamp(GlobalRadiusScale, 0.1f, 3.0f);
            GlobalRadiusOffset = Mathf.Clamp(GlobalRadiusOffset, -0.20f, 0.20f);
            GlobalLengthScale = Mathf.Clamp(GlobalLengthScale, 0.1f, 3.0f);
            ColliderFriction = Mathf.Clamp(ColliderFriction, 0f, 1f);

            Head = NormalizePart(Head);
            Neck = NormalizePart(Neck);
            Chest = NormalizePart(Chest);
            Bust = NormalizePart(Bust);
            UpperWaist = NormalizePart(UpperWaist);
            Waist = NormalizePart(Waist);
            Pelvis = NormalizePart(Pelvis);
            Butt = NormalizePart(Butt);
            Shoulder = NormalizePart(Shoulder);
            UpperArm = NormalizePart(UpperArm);
            Forearm = NormalizePart(Forearm);
            Hand = NormalizePart(Hand);
            Thigh = NormalizePart(Thigh);
            Calf = NormalizePart(Calf);
        }
    }

    /// <summary>
    /// SPCRSkirt の設定本体。キャラごとの設定、グループ固有の物理設定、プリセットに共通で使い、XML として保存する。
    /// 読み込めるのは <see cref="SchemaVersion"/> が現行版と完全に一致するデータだけで、それ以外は保護対象として拒否する。
    /// </summary>
    [Serializable]
    [XmlRoot("SPCRSkirtConfig")]
    public class SPCRSkirtConfig
    {
        /// <summary>現行の保存形式のバージョン。</summary>
        public const int CurrentSchemaVersion = 14;
        /// <summary>Grab スロットの数。</summary>
        public const int MaxGrabSlots = 4;

        /// <summary>この設定の保存形式のバージョン。</summary>
        public int SchemaVersion = CurrentSchemaVersion;
        /// <summary>このキャラで SPCR 物理を有効にするか。</summary>
        public bool Enabled = false;
        /// <summary>適用中のプリセット名。</summary>
        public string PresetName = "MMDD_PleatedSkirt";

        // 検出
        /// <summary>トップスのスカートを対象にするか。</summary>
        public bool IncludeTopClothes = true;
        /// <summary>ボトムスのスカートを対象にするか。</summary>
        public bool IncludeBotClothes = true;
        /// <summary>アクセサリのスカートを対象にするか。</summary>
        public bool IncludeAccessorySkirts = true;
        /// <summary>体の共通スカート以外（MOD 衣装など）のスロットも、構造から判定して既定で有効にするか。</summary>
        public bool EnableModHeuristic = true;
        /// <summary>自動深度のとき、ウェイトを持つ最も深いボーンでチェーンを打ち切るか。</summary>
        public bool AutoTrimUnweightedTail = true;
        /// <summary>親ボーンや体型の編集に合わせて、拘束の長さやコライダーを更新するか。</summary>
        public bool AutoTrackParentBoneEdits = true;
        /// <summary>MOD のスロットを既定で有効にするために必要な、最小のチェーン数。</summary>
        public int ModMinRadialChains = 4;
        /// <summary>検出から除外するボーン名のキーワード（部分一致。大文字と小文字は区別しない）。</summary>
        [XmlArray("ExcludedBoneKeywords")]
        [XmlArrayItem("Keyword")]
        public List<string> ExcludedBoneKeywords = new List<string>(); // 既定は空（誤検出防止は構造判定へ一本化。ユーザー手動除外用に機能は存置）

        // ソルバーと安定性
        /// <summary>基準フレームあたりのサブステップ数。</summary>
        public int SubSteps = 2;
        /// <summary>サブステップあたりの拘束計算の反復回数。</summary>
        public int Relaxation = 3;
        /// <summary>サブステップの長さを決める基準フレームレート（FPS）。</summary>
        public int StabilizationFrameRate = 60;
        /// <summary>1 フレームで処理できるサブステップの上限を、<see cref="SubSteps"/> の倍数で指定する。上限を超える分は回数を増やさずサブステップ幅を広げて処理し、それでも残る時間は切り捨てる。</summary>
        public int MaxLoopCount = 2;
        /// <summary>1 フレームで進める物理時間の上限（秒）。</summary>
        public float MaxDeltaTime = 0.05f;
        /// <summary>固定フレームレートでのキャプチャ中に、1 フレーム分の時間を正確に進めるか。</summary>
        public bool UseExactCaptureStep = true;
        /// <summary>元のアニメーション姿勢とのブレンド率。0 = 物理のみ、1 = アニメーションのみ。</summary>
        public float BlendRatio = 0.0f;
        /// <summary>慣性として反映するルート移動の速さの上限（m/s）。負の値は無制限。</summary>
        public float RootSlideLimit = 2.0f;
        /// <summary>慣性として反映するルート回転の速さの上限（度/s）。負の値は無制限。</summary>
        public float RootRotateLimit = 360.0f;
        /// <summary>各点の衝突半径（m）。</summary>
        public float PointRadius = 0.008f;
        /// <summary>有効化やリセットの後、物理を再開するまでの待ち時間（秒）。</summary>
        public float ResetDelaySeconds = 0.0f;

        // Settle とポーズの急変
        /// <summary>構築やリセットの直後に Settle を行うか。</summary>
        public bool AutoSettleOnInit = true;
        /// <summary>ワープやポーズの急変を検知したときに Settle を行うか。</summary>
        public bool AutoSettleOnPoseSnap = true;
        /// <summary>Settle の反復回数。</summary>
        public int SettleSteps = 24;
        /// <summary>持ち上げた太ももに埋まった点を、Settle の開始時に追加で持ち上げる角度（度）。</summary>
        public float SettleFlareAngleDeg = 30.0f;
        /// <summary>Settle 中に、1 ステップごとの移動量へ掛ける倍率。</summary>
        public float SettleDamping = 0.82f;
        /// <summary>ポーズの急変とみなす、ルートまたは監視対象コライダーの中心の移動距離（m）。0 は判定しない。</summary>
        public float PoseSnapRootDistance = 0.25f;
        /// <summary>ポーズの急変とみなすルートの回転角（度）。0 は判定しない。</summary>
        public float PoseSnapRootAngleDeg = 50.0f;
        /// <summary>ポーズの急変とみなす、監視対象コライダーの軸の回転角（度）。0 は判定しない。</summary>
        public float PoseSnapColliderAngleDeg = 55.0f;

        // 外力と物理カーブ
        /// <summary>重力加速度（m/s²）。</summary>
        public Vector3Dto Gravity = new Vector3Dto(0.0f, -9.8f, 0.0f);
        /// <summary>風力のベクトル。</summary>
        public Vector3Dto WindForce = new Vector3Dto(0.0f, 0.0f, 0.0f);
        /// <summary>風力の大きさに応じて、アニメーション側へのブレンドを強めるか。</summary>
        public bool EnableWindForcePowerToAnimationBlendRatio = false;
        /// <summary>風力の大きさに対する、アニメーション側への追加ブレンド率のカーブ。</summary>
        public CurveDto WindForcePowerToAnimationBlendRatioCurve = CurveDto.Constant(0.0f);

        /// <summary>根元から先端までの質量の倍率。影響するのは風への反応だけである。</summary>
        public CurveDto MassScaleCurve = CurveDto.Constant(1.0f);
        /// <summary>根元から先端までの重力の倍率。</summary>
        public CurveDto GravityScaleCurve = CurveDto.Constant(1.0f);
        /// <summary>根元から先端までの風力の倍率。深度比も掛かるため、根元は風の影響を受けない。</summary>
        public CurveDto WindForceScaleCurve = CurveDto.Constant(1.0f);
        /// <summary>根元から先端までの速度の減衰。値が大きいほど動きが早く収まる。</summary>
        public CurveDto ResistanceCurve = CurveDto.Linear(1.0f, 5.0f);
        /// <summary>根元から先端までの、元の姿勢へ戻ろうとする強さ。0 は復元なし。</summary>
        public CurveDto HardnessCurve = CurveDto.Linear(3.0f, 0.15f);
        /// <summary>根元から先端までの摩擦の倍率。</summary>
        public CurveDto FrictionCurve = CurveDto.Constant(0.7f);

        // 拘束の構成と計算フラグ
        /// <summary>チェーン同士を輪としてつなぐかの指定。</summary>
        public SkirtLoopMode LoopMode = SkirtLoopMode.Auto;
        /// <summary>親子の点の間隔を保つ、縦方向の拘束を計算するか。</summary>
        public bool IsComputeStructuralVertical = true;
        /// <summary>隣のチェーンとの間隔を保つ、横方向の拘束を計算するか。</summary>
        public bool IsComputeStructuralHorizontal = true;
        /// <summary>斜め方向の拘束を計算するか。</summary>
        public bool IsComputeShear = true;
        /// <summary>輪になったスカート全体のねじれを打ち消す強さ（0〜1）。0 は無効。</summary>
        public float RingAntiTwist = 0.35f;
        /// <summary>縦方向の曲げ拘束を計算するか。</summary>
        public bool IsComputeBendingVertical = true;
        /// <summary>横方向の曲げ拘束を計算するか。</summary>
        public bool IsComputeBendingHorizontal = true;

        /// <summary>横方向の伸びに対する拘束の強さ（0〜1）。</summary>
        public float HorizontalTension = 0.65f;
        /// <summary>横方向の縮みに対する拘束の強さ（0〜1）。</summary>
        public float HorizontalCompression = 0.45f;
        /// <summary>斜め方向の拘束の強さ（0〜1）。</summary>
        public float ShearStiffness = 0.30f;
        /// <summary>縦方向の曲げに対する拘束の強さ（0〜1）。</summary>
        public float BendingVertical = 0.40f;
        /// <summary>横方向の曲げに対する拘束の強さ（0〜1）。</summary>
        public float BendingHorizontal = 0.35f;
        /// <summary>縦方向の長さに対する拘束の強さ（0〜1）。</summary>
        public float VerticalStiffness = 1f;
        /// <summary>横方向の拘束が効き始めるまでに許す伸びの長さ（m）。根元から先端までのカーブで指定する。</summary>
        public CurveDto HorizontalSlackCurve = CurveDto.Linear(0f, 0.015f);
        /// <summary>Grab 中に許す、縦方向の区間の最大伸び率。1 は伸びを許さない。</summary>
        public float GrabMaxReachScale = 1.05f;
        /// <summary>Grab の影響を隣のチェーンへ広げる本数（0〜3）。</summary>
        public int GrabSpreadHops = 2;

        // 衝突フラグ
        /// <summary>縦方向の辺でもコライダーとの接触を判定するか。</summary>
        public bool IsCollideStructuralVertical = true;
        /// <summary>横方向の辺でもコライダーとの接触を判定するか。</summary>
        public bool IsCollideStructuralHorizontal = true;
        /// <summary>斜め方向の辺でもコライダーとの接触を判定するか。</summary>
        public bool IsCollideShear = false;
        /// <summary>布の面でもコライダーとの接触を判定するか。</summary>
        public bool IsEnableSurfaceCollision = true;
        /// <summary>コライダー半径の倍率を戻し始めるブレンド率。現在のブレンド率がこれ未満なら倍率を増やし、以上なら減らす。</summary>
        public float CollisionReturnStart = 0.5f;
        /// <summary>コライダー半径の倍率を変化させる速さ（毎秒）。</summary>
        public float CollisionReturnSpeed = 0.5f;

        // 角度制限
        /// <summary>ボーンの曲がりを制限するか。</summary>
        public bool UseLimitAngles = true;
        /// <summary>曲がりの上限角度（度）。</summary>
        public int LimitAngle = 115;
        /// <summary>角度の基準を、親ボーンの現在の向きではなく元のアニメーション姿勢の向きにするか。</summary>
        public bool LimitFromRoot = true;
        /// <summary>上限を超えた角度を補正する割合のカーブ（根元から先端まで）。0 は補正なし。</summary>
        public CurveDto LimitPowerCurve = CurveDto.Constant(1.0f);

        // 擬似的な波
        /// <summary>先端の点に、擬似的な波の揺れを加えるか。</summary>
        public bool IsFakeWave = false;
        /// <summary>波の位相が進む速さ（rad/s）。点ごとの位相のずれ（rad）は <see cref="FakeWaveFreqCurve"/> で別に決める。</summary>
        public float FakeWaveSpeed = 10.0f;
        /// <summary>波の振幅（m）。</summary>
        public float FakeWavePower = 0.02f;
        /// <summary>深度に応じた波の振幅の倍率。</summary>
        public CurveDto FakeWavePowerCurve = CurveDto.Linear(0.0f, 1.0f);
        /// <summary>深度に応じて、先端の点ごとにずらす波の位相。</summary>
        public CurveDto FakeWaveFreqCurve = CurveDto.Linear(0.0f, 2.0f);

        // コライダーブリッジ（キャラ共通 BodyMesh 形状）
        // NOTE: 旧 ColliderSourceMode / LowerBodyCollidersOnly / IncludeCalfColliders /
        // IncludeWaistUpperColliders / IncludeHandArmColliders / IncludeFloorCollider /
        // ExcludedColliderNames は SchemaVersion 13 クリーンスタートで完全廃止。
        // 部位ごとの有効・無効は Colliders.DisabledParts と各グループの ColliderMask で表現する。
        /// <summary>キャラ共通の体コライダーの設定。</summary>
        public CharacterColliderConfig Colliders = new CharacterColliderConfig();

        // Surface Deform（第 2 層のメッシュ補正）
        /// <summary>キャラ全体で Surface Deform（L2）を有効にするか。</summary>
        public bool EnableSurfaceDeform = false;
        /// <summary>メッシュの頂点とコライダーの間に保つ余白（m）。</summary>
        public float SurfaceDeformMargin = 0.003f;
        /// <summary>L2 が頂点を押し出せる最大距離（m）。</summary>
        public float SurfaceDeformMaxOffset = 0.035f;
        /// <summary>変位を平滑化する回数。</summary>
        public int SurfaceDeformSmoothPasses = 3;
        /// <summary>平滑化 1 回あたりの強さ（0〜1）。</summary>
        public float SurfaceDeformSmoothStrength = 0.50f;
        /// <summary>コライダーが離れた後に変位が元へ戻る速さ。値が大きいほど早く戻る。</summary>
        public float SurfaceDeformReturnSpeed = 12.0f;
        /// <summary>変形したメッシュの接線も更新するか。</summary>
        public bool SurfaceDeformUpdateTangents = false;

        // Skirt Grab（第 1 層のピン + 第 2 層の頂点つまみ）
        // NOTE: このリストを宣言時に初期化しないこと。XmlSerializer は null でないコレクションに
        // 読み込んだ要素を追加するため、既定値が重複し、EnsureGrabSlotsNormalized() が読み込んだ値を
        // 捨ててしまう。初期化は EnsureGrabSlotsNormalized() で行う。
        /// <summary>Grab スロットの一覧。正規化後は常に <see cref="MaxGrabSlots"/> 個になる。</summary>
        [XmlArray("GrabSlots")]
        [XmlArrayItem("GrabSlot")]
        public List<SkirtGrabSlotConfig> GrabSlots;
        /// <summary>Grab の影響を受ける点で、元の姿勢へ戻ろうとする強さに掛ける倍率（0〜1）。</summary>
        public float GrabReleaseHardnessScale = 0.15f;
        /// <summary>Grab 位置の周囲で、手と前腕による L2 の押し込みを無効にする半径（m）。0 は無効化しない。</summary>
        public float GrabExcludePushRadius = 0.06f;
        /// <summary>L2 のつまみ変形で頂点を動かせる最大距離（m）。</summary>
        public float GrabMaxVertexOffset = 0.06f;

        // NOTE: 次の 2 つのリストを宣言時に初期化しないこと。XmlSerializer は null でないコレクションに
        // 読み込んだ要素を追加するため、既定値が重複し、EnsureGroupsNormalized() が読み込んだ値を
        // 捨ててしまう。代わりに遅延生成する。
        /// <summary>ユーザー管理の物理グループ。正規化後は既定グループが必ず先頭に入る。</summary>
        [XmlArray("Groups")]
        [XmlArrayItem("Group")]
        public List<PhysicsGroupConfig> Groups;

        /// <summary>スロットからグループへの明示的な割り当て。エントリがないスロットだけ、初回に自動で振り分ける。</summary>
        [XmlArray("SlotAssignments")]
        [XmlArrayItem("Assignment")]
        public List<SlotGroupAssignment> SlotAssignments;

        /// <summary>既定値の Grab スロットを <see cref="MaxGrabSlots"/> 個作る。</summary>
        public static List<SkirtGrabSlotConfig> CreateDefaultGrabSlots()
        {
            var slots = new List<SkirtGrabSlotConfig>(MaxGrabSlots);
            for (int i = 0; i < MaxGrabSlots; i++)
                slots.Add(SkirtGrabSlotConfig.CreateDefault(i));
            return slots;
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        /// <summary>Grab の最大伸び率と影響範囲を有効な範囲に正規化する。</summary>
        private void NormalizeGrabTuning()
        {
            GrabMaxReachScale = IsFinite(GrabMaxReachScale) ? Mathf.Clamp(GrabMaxReachScale, 1f, 1.30f) : 1.05f;
            GrabSpreadHops = Mathf.Clamp(GrabSpreadHops, 0, 3);
        }

        /// <summary>カーブの値を範囲内に制限する。キーがない場合や、無効なキーを含む場合は <paramref name="fallback"/> に置き換える。</summary>
        private static void NormalizeCurve(ref CurveDto curve, CurveDto fallback, float minVal, float maxVal)
        {
            var keys = curve?.Keys;
            if (keys != null && keys.Count > 0)
            {
                for (int i = 0; i < keys.Count; ++i)
                {
                    var k = keys[i];
                    if (k == null || !IsFinite(k.Time) || !IsFinite(k.Value) ||
                        !IsFinite(k.InTangent) || !IsFinite(k.OutTangent))
                    {
                        curve = fallback;
                        return;
                    }
                    k.Value = Mathf.Clamp(k.Value, minVal, maxVal);
                }
            }
            else curve = fallback;
        }

        /// <summary>XPBD の拘束の強さと、関連するカーブを有効な範囲に正規化する。</summary>
        private void NormalizeXpbd()
        {
            HorizontalTension = IsFinite(HorizontalTension) ? Mathf.Clamp01(HorizontalTension) : 0.65f;
            HorizontalCompression = IsFinite(HorizontalCompression) ? Mathf.Clamp01(HorizontalCompression) : 0.45f;
            ShearStiffness = IsFinite(ShearStiffness) ? Mathf.Clamp01(ShearStiffness) : 0.30f;
            BendingVertical = IsFinite(BendingVertical) ? Mathf.Clamp01(BendingVertical) : 0.40f;
            BendingHorizontal = IsFinite(BendingHorizontal) ? Mathf.Clamp01(BendingHorizontal) : 0.35f;
            VerticalStiffness = IsFinite(VerticalStiffness) ? Mathf.Clamp01(VerticalStiffness) : 1f;
            RingAntiTwist = IsFinite(RingAntiTwist) ? Mathf.Clamp01(RingAntiTwist) : 0.35f;
            NormalizeCurve(ref HardnessCurve, CurveDto.Linear(3f, 0.15f), 0f, 30f);
            NormalizeCurve(ref ResistanceCurve, CurveDto.Linear(1f, 5f), 0f, 20f);
            NormalizeCurve(ref HorizontalSlackCurve, CurveDto.Linear(0f, 0.015f), 0f, 0.20f);
        }

        /// <summary>Grab スロットを <see cref="MaxGrabSlots"/> 個に揃え、Grab 関連の値を有効な範囲に正規化する。</summary>
        public void EnsureGrabSlotsNormalized()
        {
            NormalizeGrabTuning();
            if (GrabSlots == null) GrabSlots = new List<SkirtGrabSlotConfig>(MaxGrabSlots);
            while (GrabSlots.Count < MaxGrabSlots)
                GrabSlots.Add(SkirtGrabSlotConfig.CreateDefault(GrabSlots.Count));
            while (GrabSlots.Count > MaxGrabSlots)
                GrabSlots.RemoveAt(GrabSlots.Count - 1);
            for (int i = 0; i < GrabSlots.Count; i++)
            {
                if (GrabSlots[i] == null) GrabSlots[i] = SkirtGrabSlotConfig.CreateDefault(i);
                GrabSlots[i].Normalize();
            }
            GrabReleaseHardnessScale = Mathf.Clamp01(GrabReleaseHardnessScale);
            GrabExcludePushRadius = Mathf.Clamp(GrabExcludePushRadius, 0f, 0.30f);
            GrabMaxVertexOffset = Mathf.Clamp(GrabMaxVertexOffset, 0.005f, 0.20f);
        }

        /// <summary>使用中、再アーム待ち、または設定を変更済みの Grab スロットが 1 つでもあるか。</summary>
        /// <param name="slots">調べる Grab スロットの設定。</param>
        /// <param name="grabActive">スロットごとの使用中の状態。null なら調べない。</param>
        /// <param name="grabRearmRequired">スロットごとの再アーム待ちの状態。null なら調べない。</param>
        public static bool HasAnyGrabSlotActivity(
            List<SkirtGrabSlotConfig> slots,
            bool[] grabActive = null,
            bool[] grabRearmRequired = null)
        {
            for (int i = 0; i < MaxGrabSlots; i++)
            {
                if (grabActive != null && i < grabActive.Length && grabActive[i]) return true;
                if (grabRearmRequired != null && i < grabRearmRequired.Length && grabRearmRequired[i]) return true;

                var slot = (slots != null && i < slots.Count) ? slots[i] : null;
                if (slot != null && slot.HasConfiguredState(i)) return true;
            }
            return false;
        }

        /// <summary>外部 Grab ターゲット種別（他キャラ左右手・Studio アイテム/FK）か。</summary>
        public static bool IsExternalGrabTargetType(SkirtGrabTargetType type)
        {
            return type == SkirtGrabTargetType.OtherCharaLeftHand
                || type == SkirtGrabTargetType.OtherCharaRightHand
                || type == SkirtGrabTargetType.StudioItem;
        }

        /// <summary>
        /// カード／コーデ単体読込・手動 XML Import 時に外部シーン参照 ID を孤立値として無効化する（D5/E6）。
        /// 外部 3 種スロットの TargetObjectKey=-1 / TargetSubPath="" のみクリアし、
        /// TargetType・Weight・LocalOffset・PinchSharpness・TargetGroupId・Enabled・Anchors 等は維持する。
        /// クリアしたスロット数を返す。
        /// </summary>
        public int SanitizeOrphanExternalGrabTargets()
        {
            if (GrabSlots == null) return 0;
            int cleared = 0;
            for (int i = 0; i < GrabSlots.Count; i++)
            {
                var s = GrabSlots[i];
                if (s == null || !IsExternalGrabTargetType(s.TargetType)) continue;
                if (s.TargetObjectKey >= 0 || !string.IsNullOrEmpty(s.TargetSubPath))
                {
                    s.TargetObjectKey = -1;
                    s.TargetSubPath = string.Empty;
                    cleared++;
                }
            }
            return cleared;
        }

        /// <summary>
        /// シーン Load/Import/複製で外部ターゲットの dicKey を新シーン ID へ一括リマップする純粋ヘルパー（Studio 非依存）。
        /// resolveNewSceneId: (スロットの TargetType, 旧 dicKey) を受け取りリマップ後の新 SceneId を返す。
        ///   Task 2.2 の OnSceneLoad / OnObjectsCopied では、このデリゲート内で TargetType ごとの
        ///   型整合（OtherChara* は OCIChar / StudioItem は OCIItem・OCIFolder 等）と自己参照チェックを
        ///   1 箇所で行い、解決不能・型不一致・自己参照・欠損なら -1 を返すこと。
        ///   -1 のスロットは Key=-1/SubPath="" へクリアする。
        /// 外部種別で Key>=0 のスロットのみ処理し、リマップ成功時は同一アイテム内 FK パスとして SubPath を維持する。
        /// 処理したスロット数を返す。
        /// </summary>
        public int RemapExternalGrabTargetKeys(Func<SkirtGrabTargetType, int, int> resolveNewSceneId)
        {
            if (GrabSlots == null || resolveNewSceneId == null) return 0;
            int processed = 0;
            for (int i = 0; i < GrabSlots.Count; i++)
            {
                var s = GrabSlots[i];
                if (s == null || !IsExternalGrabTargetType(s.TargetType)) continue;
                if (s.TargetObjectKey < 0) continue;

                int oldKey = s.TargetObjectKey;
                int newKey = resolveNewSceneId(s.TargetType, oldKey);
                if (newKey >= 0)
                {
                    s.TargetObjectKey = newKey;
                }
                else
                {
                    s.TargetObjectKey = -1;
                    s.TargetSubPath = string.Empty;
                }
                processed++;
            }
            return processed;
        }

        /// <summary>
        /// 指定 dicKey を参照する外部 Grab スロットを削除時に即クリアする（D4/E1: dicKey 即再利用による誤吸着防止）。
        /// 一致スロットは Key=-1/SubPath="" になり、onClearedSlot(slotIndex) でランタイムのロック/キャッシュ解放を通知する。
        /// TargetType/Enabled/Weight 等は維持する。クリアした件数を返す。
        /// </summary>
        public int ClearExternalGrabTargetsByKey(int deletedKey, Action<int> onClearedSlot = null)
        {
            if (GrabSlots == null || deletedKey < 0) return 0;
            int cleared = 0;
            for (int i = 0; i < GrabSlots.Count; i++)
            {
                var s = GrabSlots[i];
                if (s == null || !IsExternalGrabTargetType(s.TargetType)) continue;
                if (s.TargetObjectKey != deletedKey) continue;

                s.TargetObjectKey = -1;
                s.TargetSubPath = string.Empty;
                cleared++;
                if (onClearedSlot != null) onClearedSlot(i);
            }
            return cleared;
        }

        /// <summary>
        /// グループコレクションを遅延構築する（null 初期値規約の維持）。
        /// 既定グループ "skirt" は常に先頭で 1 つだけ存在する。
        /// </summary>
        public void EnsureGroupsNormalized()
        {
            if (Groups == null) Groups = new List<PhysicsGroupConfig>();

            for (int i = Groups.Count - 1; i >= 0; i--)
            {
                if (Groups[i] == null) Groups.RemoveAt(i);
            }

            // 既定グループを先頭へ寄せる（削除不可のアンカー）。
            int defaultIndex = -1;
            for (int i = 0; i < Groups.Count; i++)
            {
                if (Groups[i].GroupId == PhysicsGroupIds.Default)
                {
                    defaultIndex = i;
                    break;
                }
            }
            if (defaultIndex < 0)
            {
                Groups.Insert(0, CreateDefaultPhysicsGroup());
            }
            else if (defaultIndex > 0)
            {
                var def = Groups[defaultIndex];
                Groups.RemoveAt(defaultIndex);
                Groups.Insert(0, def);
            }

            // GroupId の重複を除去（後勝ちを保持）。
            // index 0 は既定グループ（削除不可アンカー）。その GroupId を seen へ登録し、
            // index 1 以降にある既定 "skirt" の重複も確実に除去する（監査 CRUX-AUDIT 2-A）。
            var seen = new HashSet<string>(StringComparer.Ordinal);
            seen.Add(Groups[0].GroupId ?? string.Empty);
            for (int i = Groups.Count - 1; i >= 1; i--)
            {
                var g = Groups[i];
                if (g.GroupId == null) g.GroupId = string.Empty;
                if (g.GroupId.Length == 0 || !seen.Add(g.GroupId))
                {
                    Groups.RemoveAt(i);
                }
            }

            for (int i = 0; i < Groups.Count; i++)
            {
                var g = Groups[i];
                g.Normalize();
                if (g.CustomPhysics != null)
                {
                    g.CustomPhysics.EnsureNonNullFields();
                }
            }

            if (SlotAssignments == null) SlotAssignments = new List<SlotGroupAssignment>();
            var seenSlots = new HashSet<string>(StringComparer.Ordinal);
            for (int i = SlotAssignments.Count - 1; i >= 0; i--)
            {
                var a = SlotAssignments[i];
                if (a == null)
                {
                    SlotAssignments.RemoveAt(i);
                    continue;
                }
                a.Normalize();
                if (a.SlotKey.Length == 0 || !seenSlots.Add(a.SlotKey))
                {
                    SlotAssignments.RemoveAt(i);
                }
            }

            if (Colliders == null) Colliders = new CharacterColliderConfig();
            Colliders.Normalize();
        }

        /// <summary>既定グループの初期設定を作る。Grab と L2 を許可し、下半身のコライダーを使う。</summary>
        public static PhysicsGroupConfig CreateDefaultPhysicsGroup()
        {
            return new PhysicsGroupConfig
            {
                GroupId = PhysicsGroupIds.Default,
                DisplayName = "Skirt",
                PresetName = string.Empty,
                AllowGrab = true,
                EnableSurfaceDeform = true,
                ColliderMask = BodyColliderPartMask.LowerBodyPreset,
                UseHandArmOuterPusher = true,
                MovableLimitRadius = -1f,
                ExecutionOrder = 0
            };
        }

        /// <summary>ID が一致するグループを返す。なければ null。</summary>
        public PhysicsGroupConfig FindGroup(string groupId)
        {
            if (string.IsNullOrEmpty(groupId) || Groups == null) return null;
            for (int i = 0; i < Groups.Count; i++)
            {
                var g = Groups[i];
                if (g != null && string.Equals(g.GroupId, groupId, StringComparison.Ordinal))
                    return g;
            }
            return null;
        }

        /// <summary>ID が一致するグループを返す。なければ作成して追加する。</summary>
        public PhysicsGroupConfig GetOrCreateGroup(string groupId)
        {
            EnsureGroupsNormalized();
            var existing = FindGroup(groupId);
            if (existing != null) return existing;
            var created = new PhysicsGroupConfig
            {
                GroupId = groupId ?? string.Empty,
                DisplayName = groupId ?? string.Empty
            };
            Groups.Add(created);
            return created;
        }

        /// <summary>スロットの割り当てを返す。なければ null。</summary>
        public SlotGroupAssignment FindSlotAssignment(string slotKey)
        {
            if (string.IsNullOrEmpty(slotKey) || SlotAssignments == null) return null;
            for (int i = 0; i < SlotAssignments.Count; i++)
            {
                var a = SlotAssignments[i];
                if (a != null && string.Equals(a.SlotKey, slotKey, StringComparison.Ordinal))
                    return a;
            }
            return null;
        }

        /// <summary>スロットの割り当てを返す。なければ未所属の状態で作成して追加する。キーが空なら null。</summary>
        public SlotGroupAssignment GetOrCreateSlotAssignment(string slotKey)
        {
            if (string.IsNullOrEmpty(slotKey)) return null;
            EnsureGroupsNormalized();
            var existing = FindSlotAssignment(slotKey);
            if (existing != null) return existing;
            var created = new SlotGroupAssignment { SlotKey = slotKey };
            SlotAssignments.Add(created);
            return created;
        }

        /// <summary>スロットの所属グループ ID（未所属なら空文字）。</summary>
        public string GetSlotGroupId(string slotKey)
        {
            var a = FindSlotAssignment(slotKey);
            return a != null ? a.GroupId : string.Empty;
        }

        /// <summary>
        /// スロットに割当エントリがあるか（＝ユーザーが所属を変更したか）。
        /// エントリが無いスロットのみ既定グループへの自動振り分けを行う。
        /// </summary>
        public bool HasSlotAssignment(string slotKey)
        {
            return FindSlotAssignment(slotKey) != null;
        }

        /// <summary>
        /// スロットの所属グループ ID を、既定の自動振り分けを含めて解決する。
        /// 割当エントリが無い場合のみ <paramref name="defaultGroupId"/> を採用する。
        /// </summary>
        public string ResolveSlotGroupId(string slotKey, string defaultGroupId)
        {
            var a = FindSlotAssignment(slotKey);
            if (a != null) return a.GroupId ?? string.Empty;
            return defaultGroupId ?? string.Empty;
        }

        /// <summary>スロットの深度の上限を返す。割り当てがなければ自動（0）。</summary>
        public int GetSlotMaxDepth(string slotKey)
        {
            var a = FindSlotAssignment(slotKey);
            return a != null ? a.MaxDepth : 0;
        }

        /// <summary>割り当て済みだが現在のキャラに存在しないスロットのエントリを削除する（掃除ボタン用）。</summary>
        /// <param name="liveSlotKeys">現在のキャラに存在するスロットキー。</param>
        /// <returns>削除した件数。</returns>
        public int RemoveUnusedSlotAssignments(HashSet<string> liveSlotKeys)
        {
            if (SlotAssignments == null || liveSlotKeys == null) return 0;
            int removed = 0;
            for (int i = SlotAssignments.Count - 1; i >= 0; i--)
            {
                var a = SlotAssignments[i];
                if (a == null || !liveSlotKeys.Contains(a.SlotKey))
                {
                    SlotAssignments.RemoveAt(i);
                    removed++;
                }
            }
            return removed;
        }

        /// <summary>
        /// グループ固有物理の遅延生成用スナップショット。グループ割当は含めない。Grab 設定は Clone と同様に保持する。
        /// </summary>
        public SPCRSkirtConfig ClonePhysicsSnapshot()
        {
            var prevGroups = Groups;
            var prevAssignments = SlotAssignments;
            Groups = null;
            SlotAssignments = null;
            try
            {
                var snap = Clone();
                snap.SchemaVersion = CurrentSchemaVersion;
                snap.Groups = null;
                snap.SlotAssignments = null;
                return snap;
            }
            finally
            {
                Groups = prevGroups;
                SlotAssignments = prevAssignments;
            }
        }

        /// <summary>
        /// グループ用プリセットとして保存する設定を作る。
        /// 既定値の設定へ <see cref="CopyPhysicsFrom"/> の対象だけを写すため、Grab、Surface Deform、検出、体コライダーなどの
        /// キャラ共通の値は既定値になる。自身は変更しない。
        /// </summary>
        public SPCRSkirtConfig CreatePhysicsPreset()
        {
            var preset = new SPCRSkirtConfig();
            preset.CopyPhysicsFrom(this);
            return preset;
        }

#if !SPCRSKIRT_OFFLINE_TEST
        /// <summary>
        /// 読み取り専用表示用。グループの CustomPhysics が無ければプリセットまたはキャラ共通を返す
        /// （実体は生成しない）。
        /// </summary>
        public SPCRSkirtConfig GetEditablePhysicsReadOnly(string groupId)
        {
            if (string.IsNullOrEmpty(groupId)) return this;
            var group = FindGroup(groupId);
            if (group == null) return this;
            if (group.CustomPhysics != null) return group.CustomPhysics;
            var preset = !string.IsNullOrEmpty(group.PresetName) ? PresetManager.LoadPreset(group.PresetName) : null;
            return preset ?? this;
        }

        /// <summary>
        /// ユーザーが実際に物理値を編集する瞬間にだけ呼ぶこと。グループ固有 CustomPhysics を遅延生成する。
        /// </summary>
        public SPCRSkirtConfig GetOrCreateEditablePhysics(string groupId)
        {
            if (string.IsNullOrEmpty(groupId)) return this;
            EnsureGroupsNormalized();
            var group = GetOrCreateGroup(groupId);
            if (group.CustomPhysics == null)
            {
                var preset = !string.IsNullOrEmpty(group.PresetName) ? PresetManager.LoadPreset(group.PresetName) : null;
                group.CustomPhysics = (preset ?? this).ClonePhysicsSnapshot();
            }
            group.CustomPhysics.EnsureNonNullFields();
            return group.CustomPhysics;
        }
#endif

        /// <summary>プリセット名と物理設定だけを写す。キャラ共通の設定、Grab、グループの割り当ては変更しない。</summary>
        public void CopyPhysicsFrom(SPCRSkirtConfig src)
        {
            if (src == null) return;
            PresetName = src.PresetName;

            SubSteps = src.SubSteps;
            Relaxation = src.Relaxation;
            StabilizationFrameRate = src.StabilizationFrameRate;
            MaxLoopCount = src.MaxLoopCount;
            MaxDeltaTime = src.MaxDeltaTime;
            BlendRatio = src.BlendRatio;
            RootSlideLimit = src.RootSlideLimit;
            RootRotateLimit = src.RootRotateLimit;
            PointRadius = src.PointRadius;
            ResetDelaySeconds = src.ResetDelaySeconds;

            AutoSettleOnInit = src.AutoSettleOnInit;
            AutoSettleOnPoseSnap = src.AutoSettleOnPoseSnap;
            SettleSteps = src.SettleSteps;
            SettleFlareAngleDeg = src.SettleFlareAngleDeg;
            SettleDamping = src.SettleDamping;
            PoseSnapRootDistance = src.PoseSnapRootDistance;
            PoseSnapRootAngleDeg = src.PoseSnapRootAngleDeg;
            PoseSnapColliderAngleDeg = src.PoseSnapColliderAngleDeg;

            Gravity = src.Gravity != null ? new Vector3Dto(src.Gravity.X, src.Gravity.Y, src.Gravity.Z) : new Vector3Dto(0f, -9.8f, 0f);
            WindForce = src.WindForce != null ? new Vector3Dto(src.WindForce.X, src.WindForce.Y, src.WindForce.Z) : new Vector3Dto(0f, 0f, 0f);
            EnableWindForcePowerToAnimationBlendRatio = src.EnableWindForcePowerToAnimationBlendRatio;
            WindForcePowerToAnimationBlendRatioCurve = src.WindForcePowerToAnimationBlendRatioCurve?.Clone() ?? CurveDto.Constant(0f);

            MassScaleCurve = src.MassScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            GravityScaleCurve = src.GravityScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            WindForceScaleCurve = src.WindForceScaleCurve?.Clone() ?? CurveDto.Constant(1f);
            ResistanceCurve = src.ResistanceCurve?.Clone() ?? CurveDto.Linear(1f, 5f);
            HardnessCurve = src.HardnessCurve?.Clone() ?? CurveDto.Linear(3f, 0.15f);
            FrictionCurve = src.FrictionCurve?.Clone() ?? CurveDto.Constant(0.7f);

            LoopMode = src.LoopMode;
            IsComputeStructuralVertical = src.IsComputeStructuralVertical;
            IsComputeStructuralHorizontal = src.IsComputeStructuralHorizontal;
            IsComputeShear = src.IsComputeShear;
            RingAntiTwist = src.RingAntiTwist;
            IsComputeBendingVertical = src.IsComputeBendingVertical;
            IsComputeBendingHorizontal = src.IsComputeBendingHorizontal;

            HorizontalTension = src.HorizontalTension;
            HorizontalCompression = src.HorizontalCompression;
            ShearStiffness = src.ShearStiffness;
            BendingVertical = src.BendingVertical;
            BendingHorizontal = src.BendingHorizontal;
            VerticalStiffness = src.VerticalStiffness;
            HorizontalSlackCurve = src.HorizontalSlackCurve?.Keys?.Exists(k => k == null) == false
                ? src.HorizontalSlackCurve.Clone() : null;
            NormalizeXpbd();

            IsCollideStructuralVertical = src.IsCollideStructuralVertical;
            IsCollideStructuralHorizontal = src.IsCollideStructuralHorizontal;
            IsCollideShear = src.IsCollideShear;
            IsEnableSurfaceCollision = src.IsEnableSurfaceCollision;
            CollisionReturnStart = src.CollisionReturnStart;
            CollisionReturnSpeed = src.CollisionReturnSpeed;

            UseLimitAngles = src.UseLimitAngles;
            LimitAngle = src.LimitAngle;
            LimitFromRoot = src.LimitFromRoot;
            LimitPowerCurve = src.LimitPowerCurve?.Clone() ?? CurveDto.Constant(1f);

            IsFakeWave = src.IsFakeWave;
            FakeWaveSpeed = src.FakeWaveSpeed;
            FakeWavePower = src.FakeWavePower;
            FakeWavePowerCurve = src.FakeWavePowerCurve?.Clone() ?? CurveDto.Linear(0f, 1f);
            FakeWaveFreqCurve = src.FakeWaveFreqCurve?.Clone() ?? CurveDto.Linear(0f, 2f);
        }

        /// <summary>検出、体コライダー、Surface Deform、Grab など、キャラ共通の設定だけを写す。</summary>
        public void CopyCharacterGlobalFrom(SPCRSkirtConfig src)
        {
            if (src == null) return;
            Colliders = src.Colliders != null ? src.Colliders.Clone() : new CharacterColliderConfig();
            AutoTrimUnweightedTail = src.AutoTrimUnweightedTail;
            AutoTrackParentBoneEdits = src.AutoTrackParentBoneEdits;
            UseExactCaptureStep = src.UseExactCaptureStep;
            IncludeTopClothes = src.IncludeTopClothes;
            IncludeBotClothes = src.IncludeBotClothes;
            IncludeAccessorySkirts = src.IncludeAccessorySkirts;
            EnableModHeuristic = src.EnableModHeuristic;
            ModMinRadialChains = src.ModMinRadialChains;
            ExcludedBoneKeywords = src.ExcludedBoneKeywords != null
                ? new List<string>(src.ExcludedBoneKeywords)
                : new List<string>();

            EnableSurfaceDeform = src.EnableSurfaceDeform;
            SurfaceDeformMargin = src.SurfaceDeformMargin;
            SurfaceDeformMaxOffset = src.SurfaceDeformMaxOffset;
            SurfaceDeformSmoothPasses = src.SurfaceDeformSmoothPasses;
            SurfaceDeformSmoothStrength = src.SurfaceDeformSmoothStrength;
            SurfaceDeformReturnSpeed = src.SurfaceDeformReturnSpeed;
            SurfaceDeformUpdateTangents = src.SurfaceDeformUpdateTangents;

            GrabSlots = CloneGrabSlots(src.GrabSlots);
            GrabReleaseHardnessScale = src.GrabReleaseHardnessScale;
            GrabMaxReachScale = src.GrabMaxReachScale;
            GrabSpreadHops = src.GrabSpreadHops;
            NormalizeGrabTuning();
            GrabExcludePushRadius = src.GrabExcludePushRadius;
            GrabMaxVertexOffset = src.GrabMaxVertexOffset;
        }

        /// <summary>Grab スロットの一覧を複製する。足りないスロットは既定値で補う。</summary>
        private static List<SkirtGrabSlotConfig> CloneGrabSlots(List<SkirtGrabSlotConfig> src)
        {
            var slots = CreateDefaultGrabSlots();
            if (src == null) return slots;
            for (int i = 0; i < slots.Count; i++)
            {
                if (i < src.Count && src[i] != null)
                    slots[i] = src[i].Clone();
            }
            return slots;
        }

        private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(SPCRSkirtConfig));

        /// <summary><see cref="LoopMode"/> の指定を考慮して、輪としてつなぐかを決める。</summary>
        /// <param name="autoDetectedLoop">自動検出の結果。Auto の場合に使う。</param>
        public bool ResolveIsLoop(bool autoDetectedLoop)
        {
            switch (LoopMode)
            {
                case SkirtLoopMode.ForceLoop: return true;
                case SkirtLoopMode.ForceOpen: return false;
                default: return autoDetectedLoop;
            }
        }

#if !SPCRSKIRT_OFFLINE_TEST
        /// <summary>物理設定を有効な範囲に制限し、コントローラと各点へ反映する。</summary>
        /// <param name="ctrl">反映先のコントローラ。</param>
        /// <param name="resolvedLoop">輪としてつなぐか。</param>
        /// <param name="movableLimitRadius">各点の可動半径（m）。負の値は無制限。</param>
        public void ApplyTo(SPCRJointDynamicsController ctrl, bool resolvedLoop, float movableLimitRadius = -1f)
        {
            if (ctrl == null) return;

            ctrl._SubSteps = Mathf.Max(1, SubSteps);
            ctrl._Relaxation = Mathf.Max(1, Relaxation);
            ctrl._StabilizationFrameRate = Mathf.Max(15, StabilizationFrameRate);
            ctrl._MaxLoopCount = Mathf.Max(1, MaxLoopCount);
            ctrl._MaxDeltaTime = Mathf.Max(0.01f, MaxDeltaTime);
            ctrl._UseExactCaptureStep = UseExactCaptureStep;
            ctrl._BlendRatio = Mathf.Clamp01(BlendRatio);
            ctrl._RootSlideLimit = RootSlideLimit;
            ctrl._RootRotateLimit = RootRotateLimit;
            NormalizeXpbd();
            NormalizeGrabTuning();
            ctrl._ResetDelaySeconds = Mathf.Max(0f, ResetDelaySeconds);
            ctrl._AutoSettleOnPoseSnap = AutoSettleOnPoseSnap;
            ctrl._SettleSteps = Mathf.Clamp(SettleSteps, 1, 60);
            ctrl._SettleFlareAngleDeg = Mathf.Clamp(SettleFlareAngleDeg, 0f, 45f);
            ctrl._SettleDamping = Mathf.Clamp(SettleDamping, 0.3f, 0.98f);
            ctrl._PoseSnapRootDistance = Mathf.Max(0f, PoseSnapRootDistance);
            ctrl._PoseSnapRootAngleDeg = Mathf.Max(0f, PoseSnapRootAngleDeg);
            ctrl._PoseSnapColliderAngleDeg = Mathf.Max(0f, PoseSnapColliderAngleDeg);

            ctrl._Gravity = Gravity != null ? Gravity.ToVector3() : new Vector3(0f, -9.8f, 0f);
            ctrl._WindForce = WindForce != null ? WindForce.ToVector3() : Vector3.zero;
            ctrl._EnableWindForcePowerToAnimationBlendRatio = EnableWindForcePowerToAnimationBlendRatio;
            ctrl._WindForcePowerToAnimationBlendRatioCurve = (WindForcePowerToAnimationBlendRatioCurve ?? CurveDto.Constant(0f)).ToAnimationCurve();

            ctrl._MassScaleCurve = (MassScaleCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();
            ctrl._GravityScaleCurve = (GravityScaleCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();
            ctrl._WindForceScaleCurve = (WindForceScaleCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();
            ctrl._ResistanceCurve = (ResistanceCurve ?? CurveDto.Linear(1f, 5f)).ToAnimationCurve();
            ctrl._HardnessCurve = HardnessCurve.ToAnimationCurve();
            ctrl._FrictionCurve = (FrictionCurve ?? CurveDto.Constant(0.7f)).ToAnimationCurve();

            ctrl._IsLoopRootPoints = resolvedLoop;
            ctrl._IsComputeStructuralVertical = IsComputeStructuralVertical;
            ctrl._IsComputeStructuralHorizontal = IsComputeStructuralHorizontal;
            ctrl._IsComputeShear = IsComputeShear;
            ctrl._RingAntiTwist = Mathf.Clamp01(RingAntiTwist);
            ctrl._IsComputeBendingVertical = IsComputeBendingVertical;
            ctrl._IsComputeBendingHorizontal = IsComputeBendingHorizontal;

            ctrl._HorizontalTension = HorizontalTension;
            ctrl._HorizontalCompression = HorizontalCompression;
            ctrl._ShearStiffness = ShearStiffness;
            ctrl._BendingVertical = BendingVertical;
            ctrl._BendingHorizontal = BendingHorizontal;
            ctrl._VerticalStiffness = VerticalStiffness;
            ctrl._HorizontalSlackCurve = HorizontalSlackCurve.ToAnimationCurve();
            ctrl.SetGrabGlobalTuning(GrabMaxReachScale, GrabSpreadHops);

            ctrl._IsCollideStructuralVertical = IsCollideStructuralVertical;
            ctrl._IsCollideStructuralHorizontal = IsCollideStructuralHorizontal;
            ctrl._IsCollideShear = IsCollideShear;
            ctrl._IsEnableSurfaceCollision = IsEnableSurfaceCollision;
            ctrl._CollisionReturn_Start = CollisionReturnStart;
            ctrl._CollisionReturn_Speed = CollisionReturnSpeed;

            ctrl._UseLimitAngles = UseLimitAngles;
            ctrl._LimitAngle = LimitAngle;
            ctrl._LimitFromRoot = LimitFromRoot;
            ctrl._LimitPowerCurve = (LimitPowerCurve ?? CurveDto.Constant(1f)).ToAnimationCurve();

            ctrl._IsFakeWave = IsFakeWave;
            ctrl._FakeWaveSpeed = FakeWaveSpeed;
            ctrl._FakeWavePower = FakeWavePower;
            ctrl._FakeWavePowerCurve = (FakeWavePowerCurve ?? CurveDto.Linear(0f, 1f)).ToAnimationCurve();
            ctrl._FakeWaveFreqCurve = (FakeWaveFreqCurve ?? CurveDto.Linear(0f, 2f)).ToAnimationCurve();

            if (ctrl.PointTbl != null)
            {
                float limitRadius = movableLimitRadius < 0f ? -1f : movableLimitRadius;
                for (int i = 0; i < ctrl.PointTbl.Length; i++)
                {
                    if (ctrl.PointTbl[i] != null)
                    {
                        ctrl.PointTbl[i]._PointRadius = Mathf.Max(0f, PointRadius);
                        ctrl.PointTbl[i]._MovableLimitRadius = limitRadius;
                    }
                }
            }
        }
#endif

        /// <summary>自身を正規化してから XML に変換する。</summary>
        public string ToXml()
        {
            NormalizeXpbd();
            EnsureGrabSlotsNormalized();
            EnsureGroupsNormalized();

            var settings = new XmlWriterSettings
            {
                Indent = true,
                IndentChars = "  ",
                Encoding = new UTF8Encoding(false),
                OmitXmlDeclaration = false
            };

            using (var ms = new MemoryStream())
            {
                using (var xw = XmlWriter.Create(ms, settings))
                {
                    Serializer.Serialize(xw, this);
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        /// <summary>XML から設定を読み込む。非対応または破損していれば null を返す。</summary>
        public static SPCRSkirtConfig FromXml(string xml)
        {
            TryParseXml(xml, out var config, out _, out _, out _);
            return config;
        }

        /// <summary>XML から設定を読み込む。現行版でないデータや破損したデータは拒否し、理由を返す。</summary>
        /// <param name="xml">読み込む XML。</param>
        /// <param name="config">読み込んだ設定。失敗時は null。</param>
        /// <param name="status">読み取り結果の分類。</param>
        /// <param name="detectedVersion">XML から検出したバージョン。</param>
        /// <param name="failDetail">失敗時の詳細。</param>
        /// <returns>読み込めたら true。</returns>
        public static bool TryParseXml(string xml, out SPCRSkirtConfig config, out XmlReadStatus status,
            out int detectedVersion, out string failDetail)
        {
            config = null;
            status = SkirtPersistenceGuard.Classify(xml, out var document, out detectedVersion, out failDetail);
            if (status != XmlReadStatus.Ok) return false;
            try
            {
                using (var reader = new XmlNodeReader(document))
                {
                    var cfg = (SPCRSkirtConfig)Serializer.Deserialize(reader);
                    if (cfg == null || !cfg.IsSupportedSchema())
                    {
                        status = XmlReadStatus.Malformed;
                        failDetail = "Deserialized schema";
                        return false;
                    }
                    cfg.EnsureNonNullFields();
                    config = cfg;
                    return true;
                }
            }
            catch (Exception ex)
            {
                status = XmlReadStatus.Malformed;
                failDetail = ex.GetBaseException().Message;
                return false;
            }
        }

        /// <summary>グループ固有の物理設定も含めて、すべて現行の保存形式か。</summary>
        private bool IsSupportedSchema()
        {
            if (SchemaVersion != CurrentSchemaVersion) return false;
            if (Groups != null)
                foreach (var group in Groups)
                    if (group?.CustomPhysics != null && !group.CustomPhysics.IsSupportedSchema()) return false;
            return true;
        }

        /// <summary>欠けている項目を既定値で補い、各値を有効な範囲に正規化する。</summary>
        public void EnsureNonNullFields()
        {
            if (ExcludedBoneKeywords == null) ExcludedBoneKeywords = new List<string>();
            EnsureGrabSlotsNormalized();
            EnsureGroupsNormalized();
            DeduplicateIgnoreCase(ExcludedBoneKeywords);
            if (Gravity == null) Gravity = new Vector3Dto(0f, -9.8f, 0f);
            if (WindForce == null) WindForce = new Vector3Dto(0f, 0f, 0f);
            if (WindForcePowerToAnimationBlendRatioCurve == null) WindForcePowerToAnimationBlendRatioCurve = CurveDto.Constant(0f);
            if (MassScaleCurve == null) MassScaleCurve = CurveDto.Constant(1f);
            if (GravityScaleCurve == null) GravityScaleCurve = CurveDto.Constant(1f);
            if (WindForceScaleCurve == null) WindForceScaleCurve = CurveDto.Constant(1f);
            if (ResistanceCurve == null) ResistanceCurve = CurveDto.Linear(1f, 5f);
            NormalizeXpbd();
            if (FrictionCurve == null) FrictionCurve = CurveDto.Constant(0.7f);
            if (LimitPowerCurve == null) LimitPowerCurve = CurveDto.Constant(1f);
            if (FakeWavePowerCurve == null) FakeWavePowerCurve = CurveDto.Linear(0f, 1f);
            if (FakeWaveFreqCurve == null) FakeWaveFreqCurve = CurveDto.Linear(0f, 2f);

            SurfaceDeformMargin = Mathf.Clamp(SurfaceDeformMargin, 0f, 0.015f);
            SurfaceDeformMaxOffset = Mathf.Clamp(SurfaceDeformMaxOffset, 0.005f, 0.08f);
            SurfaceDeformSmoothPasses = Mathf.Clamp(SurfaceDeformSmoothPasses, 1, 6);
            SurfaceDeformSmoothStrength = Mathf.Clamp01(SurfaceDeformSmoothStrength);
            SurfaceDeformReturnSpeed = Mathf.Clamp(SurfaceDeformReturnSpeed, 2f, 30f);
        }

        /// <summary>空の項目と、大文字・小文字だけが異なる重複を取り除く。</summary>
        private static void DeduplicateIgnoreCase(List<string> items)
        {
            if (items == null || items.Count <= 1) return;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < items.Count;)
            {
                string s = items[i];
                if (CompatString.IsNullOrWhiteSpace(s) || !seen.Add(s))
                {
                    items.RemoveAt(i);
                }
                else
                {
                    i++;
                }
            }
        }

        /// <summary>複製した設定とグループ固有の物理設定のバージョンを現行版へ引き上げる。複製専用で、外部 XML には使わない。</summary>
        private void PromoteCloneSchema()
        {
            if (SchemaVersion < CurrentSchemaVersion) SchemaVersion = CurrentSchemaVersion;
            if (Groups == null) return;
            for (int i = 0; i < Groups.Count; i++)
                Groups[i]?.CustomPhysics?.PromoteCloneSchema();
        }

        /// <summary>XML への変換を経由して、設定全体を複製する。複製元も正規化される。</summary>
        public SPCRSkirtConfig Clone()
        {
            // 自身が生成したメモリ内 XML は外部 XML の世代拒否を通さず、クローン側を昇格する。
            using (var reader = new StringReader(ToXml()))
            {
                var clone = (SPCRSkirtConfig)Serializer.Deserialize(reader);
                clone.SchemaVersion = CurrentSchemaVersion;
                clone.PromoteCloneSchema();
                clone.EnsureNonNullFields();
                return clone;
            }
        }
    }
}
