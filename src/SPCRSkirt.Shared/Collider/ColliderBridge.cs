using System;
using System.Collections.Generic;
using System.Text;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Deform;
using SPCR;
using UnityEngine;

namespace SPCRSkirt.Collider
{
    /// <summary>
    /// インスタンス単位のコライダー参照（<see cref="CharacterColliderPool"/> を介して共有）。
    ///
    /// 旧実装の「キャラ本体向け DynamicBoneCollider ブリッジ経路」と
    /// 名前文字列による部位判定は完全廃止し、共有プールと
    /// <see cref="BodyColliderPartMask"/> の明示判定のみに統一する。
    /// </summary>
    public class ColliderBridge
    {
        private CharacterColliderPool _pool;

        // 私有バッファ: このインスタンスだけが書き込む（P-3b OFF / 共有スロット溢れ）。
        private SurfaceColliderInfo[] _privateSurfaceColliders = new SurfaceColliderInfo[0];
        private bool[] _privateSurfaceColliderIsLimb = new bool[0];

        // 公開読取参照: 私有バッファまたはプールの確定済み共有スロットを指す。ここを経由した書き込みは禁止。
        private SurfaceColliderInfo[] _publishedSurfaceColliders;
        private bool[] _publishedSurfaceColliderIsLimb;
        private int _publishedSurfaceColliderCount;
        private SurfacePublicationToken _publishedToken;

        /// <summary>
        /// 自分の手を識別する L1 ジョブ用ビットを返す。手以外の部位は 0。
        /// このビットを付与できるのは、そのキャラ自身のプールだけである。外部の手には付与しない。
        /// </summary>
        internal static int SelfHandBit(BodyColliderPartMask part)
        {
            if (part == BodyColliderPartMask.HandL) return SPCRJointDynamicsJob.SelfLeftHand;
            if (part == BodyColliderPartMask.HandR) return SPCRJointDynamicsJob.SelfRightHand;
            return 0;
        }

        /// <summary>このインスタンスが参照する共有プール。</summary>
        public CharacterColliderPool Pool => _pool;

        /// <summary>参照中のプールのエントリ数。プールがなければ 0。</summary>
        public int BridgedCount => _pool != null ? _pool.EntryCount : 0;
        /// <summary>参照中のプールの直近のフィット診断サマリ。プールがなければ空文字。</summary>
        public string LastFitSummary => _pool != null ? _pool.LastFitSummary : string.Empty;

        /// <summary>
        /// 第 2 層（メッシュ変形）用コライダー（自グループ有効部位のみ）を同一スナップショットとして一括取得する。
        /// プール破棄・再初期化・再フィット・次の姿勢更新・共有スロット再利用のいずれかで失効していれば
        /// false を返し、旧値を一切見せない。true かつ 0 件は「有効部位なし」の正常な公開結果。
        /// 返した配列は読み取り専用で、次の同期・姿勢更新を越えて保持してはならない。
        /// </summary>
        public bool TryGetPublishedSurfaceColliders(
            out SurfaceColliderInfo[] colliders, out bool[] isLimb, out int count)
        {
            if (_pool != null && _pool.IsPublicationValid(_publishedToken))
            {
                colliders = _publishedSurfaceColliders;
                isLimb = _publishedSurfaceColliderIsLimb;
                count = _publishedSurfaceColliderCount;
                return true;
            }
            colliders = null;
            isLimb = null;
            count = 0;
            return false;
        }

        /// <summary>
        /// 共有プールへの参照を設定する。プロキシ配列はプール側（全インスタンス共通）。
        /// </summary>
        public void AttachPool(CharacterColliderPool pool)
        {
            _pool = pool;
            ClearPublication();
            EnsurePrivateCapacity();
        }

        /// <summary>
        /// このインスタンスのグループ設定に合わせてコライダーを同期する。
        /// C# 側のジオメトリ計算はプールが 1 回だけ行う（重複計算の排除）。
        /// </summary>
        /// <param name="controller">L1 のコライダー設定を配布するコントローラ。</param>
        /// <param name="config">キャラ全体の設定。</param>
        /// <param name="groupMask">グループで有効なコライダー部位のマスク。</param>
        /// <param name="groupEnableSurfaceDeform">グループ設定で L2 が有効か。</param>
        /// <param name="useHandArmOuterPusher">手・前腕の押し込み（OuterPusher）を L2 が使うか。</param>
        /// <param name="hasSurfaceConsumer">L2 コライダーを利用するデフォーマが存在するか。</param>
        /// <param name="timing">処理時間の計測結果。診断が有効な場合だけ加算する。</param>
        public void SyncEveryFrame(
            SPCRJointDynamicsController controller,
            SPCRSkirtConfig config,
            BodyColliderPartMask groupMask,
            bool groupEnableSurfaceDeform,
            bool useHandArmOuterPusher,
            bool hasSurfaceConsumer,
            ref Layer2ColliderSyncTiming timing)
        {
            if (_pool == null || controller == null || config == null) return;

            // P-3a: 消費者がいない場合は、検索や構築を始める前に公開結果を空にする。
            bool buildSurface = SkirtLayer2Diagnostics.ShouldBuildSurfaceColliders(
                SkirtPipelineDiagnostics.SkipUnusedSurfaceBuild, hasSurfaceConsumer);
            ClearPublication();

            float collisionScale = controller.CurrentCollisionScale;
            SurfaceColliderSyncResult result;
            _pool.SyncToInstance(
                controller, config, groupMask,
                groupEnableSurfaceDeform, useHandArmOuterPusher,
                collisionScale, buildSurface, SkirtPipelineDiagnostics.ShareSurfaceColliderCache,
                ref timing, out result);
            // 未公開 = 消費者なし（P-3a）またはジオメトリ未完了（N09）。公開参照は空のまま残す。
            if (!result.Token.IsPublished) return;

            if (result.Token.IsShared)
            {
                Publish(result.Colliders, result.IsLimb, result.Count, result.Token);
                return;
            }

            bool record = SkirtPipelineDiagnostics.Enabled;
            long mark = record ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;

            // プールの作業配列は次のグループの構築で上書きされるため、私有バッファへ複写してから公開する。
            EnsurePrivateCapacity();
            System.Array.Copy(result.Colliders, _privateSurfaceColliders, result.Count);
            System.Array.Copy(result.IsLimb, _privateSurfaceColliderIsLimb, result.Count);
            Publish(_privateSurfaceColliders, _privateSurfaceColliderIsLimb, result.Count, result.Token);

            if (record)
            {
                timing.SurfaceCopy += System.Diagnostics.Stopwatch.GetTimestamp() - mark;
                SkirtLayer2Diagnostics.Recorder.Count(Layer2Counter.SurfaceCopyCount);
            }
        }

        /// <summary>公開読取参照とトークンを一括で差し替える。</summary>
        private void Publish(
            SurfaceColliderInfo[] colliders, bool[] isLimb, int count, SurfacePublicationToken token)
        {
            _publishedSurfaceColliders = colliders;
            _publishedSurfaceColliderIsLimb = isLimb;
            _publishedSurfaceColliderCount = count;
            _publishedToken = token;
        }

        /// <summary>公開読取参照を空にし、未公開の状態へ戻す。</summary>
        private void ClearPublication()
        {
            Publish(null, null, 0, default(SurfacePublicationToken));
        }

        /// <summary>私有バッファの長さをプールのエントリ数に合わせる。</summary>
        private void EnsurePrivateCapacity()
        {
            int needed = _pool != null ? _pool.EntryCount : 0;
            if (_privateSurfaceColliders.Length != needed)
            {
                _privateSurfaceColliders = new SurfaceColliderInfo[needed];
                _privateSurfaceColliderIsLimb = new bool[needed];
            }
        }

        /// <summary>
        /// 外部（他キャラ・Studio）の DynamicBoneCollider を第 2 層用に読むための
        /// 最小限のワールド変換ヘルパ。キャラ本体向けのブリッジ経路は廃止し、
        /// このワールド変換だけを独立して残している。
        /// </summary>
        /// <param name="dbc">対象の外部コライダー。</param>
        /// <param name="config">半径と長さの補正に使う設定。null なら補正しない。</param>
        /// <param name="cachedNamePart">名前から事前に分類した部位。</param>
        /// <param name="center">ワールド空間の中心。</param>
        /// <param name="rotation">軸を Y 方向とするワールド回転。</param>
        /// <param name="worldRadius">補正後のワールド半径。Floor には設定による補正を適用しない。</param>
        /// <param name="worldHeight">両端の球の中心間の距離。球とみなす場合は 0。</param>
        /// <param name="resolvedPart">半径による Floor 判定を加えた最終的な部位。</param>
        public static void ComputeExternalDynamicBoneColliderWorldGeometry(
            DynamicBoneCollider dbc,
            SPCRSkirtConfig config,
            BodyColliderPartMask cachedNamePart,
            out Vector3 center,
            out Quaternion rotation,
            out float worldRadius,
            out float worldHeight,
            out BodyColliderPartMask resolvedPart)
        {
            Transform tr = dbc.transform;
            float scaleZ = Mathf.Abs(tr.lossyScale.z);
            resolvedPart = SkirtGroupLogic.ResolveExternalColliderPart(cachedNamePart, dbc.m_Radius);
            BodyMeshColliderFitter.ColliderCategory category = BodyMeshColliderFitter.GetCategory(resolvedPart);
            if (category == BodyMeshColliderFitter.ColliderCategory.Floor)
            {
                worldRadius = Mathf.Max(0.0001f, dbc.m_Radius * scaleZ);
            }
            else
            {
                float regScale = 1.0f;
                float regOffset = 0.0f;
                var cols = config != null ? config.Colliders : null;
                if (cols != null)
                {
                    switch (category)
                    {
                        case BodyMeshColliderFitter.ColliderCategory.Thigh:
                            if (cols.Thigh != null) { regScale = cols.Thigh.RadiusScale; regOffset = cols.Thigh.RadiusOffset; }
                            break;
                        case BodyMeshColliderFitter.ColliderCategory.Butt:
                            if (cols.Butt != null) { regScale = cols.Butt.RadiusScale; regOffset = cols.Butt.RadiusOffset; }
                            break;
                        case BodyMeshColliderFitter.ColliderCategory.Waist:
                            if (cols.Waist != null) { regScale = cols.Waist.RadiusScale; regOffset = cols.Waist.RadiusOffset; }
                            break;
                    }
                }
                float globalScale = cols != null ? cols.GlobalRadiusScale : 1f;
                float globalOffset = cols != null ? cols.GlobalRadiusOffset : 0f;
                worldRadius = Mathf.Max(0.0001f, dbc.m_Radius * scaleZ * globalScale * regScale + globalOffset + regOffset);
            }

            // KKS の DynamicBoneCollider.Collide と同じ式: 半長 = (m_Height - m_Radius) * 0.5f
            float halfLocal = (dbc.m_Height - dbc.m_Radius) * 0.5f;
            if (halfLocal <= 0f)
            {
                center = tr.TransformPoint(dbc.m_Center);
                rotation = tr.rotation;
                worldHeight = 0f;
                return;
            }

            Vector3 axis;
            Quaternion baseRot;
            switch (dbc.m_Direction)
            {
                case DynamicBoneCollider.Direction.X:
                    axis = Vector3.right;
                    baseRot = tr.rotation * Quaternion.Euler(0f, 0f, -90f);
                    break;
                case DynamicBoneCollider.Direction.Y:
                    axis = Vector3.up;
                    baseRot = tr.rotation;
                    break;
                default:
                    axis = Vector3.forward;
                    baseRot = tr.rotation * Quaternion.Euler(90f, 0f, 0f);
                    break;
            }

            Vector3 p0 = tr.TransformPoint(dbc.m_Center - axis * halfLocal);
            Vector3 p1 = tr.TransformPoint(dbc.m_Center + axis * halfLocal);
            Vector3 dir = p1 - p0;
            worldHeight = dir.magnitude;
            if (category != BodyMeshColliderFitter.ColliderCategory.Floor && worldHeight > 0f && config != null && config.Colliders != null)
            {
                worldHeight *= Mathf.Max(0f, config.Colliders.GlobalLengthScale * GetRegionLengthScale(category, config));
            }
            center = (p0 + p1) * 0.5f;
            if (worldHeight > 1e-5f)
            {
                Vector3 baseUp = baseRot * Vector3.up;
                Vector3 alignedDir = (Vector3.Dot(baseUp, dir) < 0f ? -dir : dir) / worldHeight;
                rotation = Quaternion.FromToRotation(baseUp, alignedDir) * baseRot;
            }
            else
            {
                rotation = baseRot;
            }
        }

        /// <summary>
        /// 事前分類マスク無しの後方互換ラッパ。名前分類をその場で 1 回行い、
        /// <c>cachedNamePart</c> 付きのオーバーロードへ委譲する。
        /// 診断ダンプ（DumpDiagnosticsToLog）などホットパス外の呼び出し元専用。
        /// </summary>
        public static void ComputeExternalDynamicBoneColliderWorldGeometry(
            DynamicBoneCollider dbc,
            SPCRSkirtConfig config,
            out Vector3 center,
            out Quaternion rotation,
            out float worldRadius,
            out float worldHeight)
        {
            BodyColliderPartMask namePart = ClassifyPartByName(dbc.gameObject.name);
            ComputeExternalDynamicBoneColliderWorldGeometry(
                dbc, config, namePart,
                out center, out rotation, out worldRadius, out worldHeight, out _);
        }

        /// <summary>部位カテゴリ別の長さ倍率を返す。太ももと腰以外、または設定がない場合は 1。</summary>
        private static float GetRegionLengthScale(BodyMeshColliderFitter.ColliderCategory category, SPCRSkirtConfig config)
        {
            if (config == null || config.Colliders == null) return 1.0f;
            switch (category)
            {
                case BodyMeshColliderFitter.ColliderCategory.Thigh: return config.Colliders.Thigh != null ? config.Colliders.Thigh.LengthScale : 1.0f;
                case BodyMeshColliderFitter.ColliderCategory.Waist: return config.Colliders.Waist != null ? config.Colliders.Waist.LengthScale : 1.0f;
                default: return 1.0f;
            }
        }

        /// <summary>
        /// 外部（他キャラ・Studio）の <see cref="DynamicBoneCollider"/> を部位ビットへ写像する。
        /// 外部コライダーはプールのフィット結果を持たないため、ここだけは名前から写像する。
        /// ただし写像先は必ず <see cref="BodyColliderPartMask"/> とし、
        /// OuterPusher 判定はビット集合で行う（"arm" を含むだけの広域一致は禁止）。
        /// </summary>
        public static BodyColliderPartMask ClassifyPart(DynamicBoneCollider dbc)
        {
            if (dbc == null) return BodyColliderPartMask.None;
            return ClassifyPart(dbc.gameObject.name, dbc.m_Radius);
        }

        /// <summary>名前ベースの部位分類。半径による Floor 判定を含まない（純 C# 側へ委譲）。</summary>
        public static BodyColliderPartMask ClassifyPartByName(string goName)
        {
            return SkirtGroupLogic.ClassifyExternalColliderPartByName(goName);
        }

        /// <summary>GameObject 名で部位を分類し、半径による Floor 判定を加えて最終的な部位を返す。</summary>
        public static BodyColliderPartMask ClassifyPart(string goName, float rawRadius)
        {
            return SkirtGroupLogic.ResolveExternalColliderPart(ClassifyPartByName(goName), rawRadius);
        }

        /// <summary>床として扱うコライダーか。</summary>
        public static bool IsFloorCollider(DynamicBoneCollider dbc)
        {
            if (dbc == null) return false;
            return (ClassifyPart(dbc) & BodyColliderPartMask.Floor) != 0;
        }

        /// <summary>参照中のプールの診断情報を追記する。プールがなければ、その旨を記録する。</summary>
        public void AppendDiagnostics(StringBuilder sb, SPCRSkirtConfig config)
        {
            if (sb == null) return;
            if (_pool != null)
            {
                _pool.AppendDiagnostics(sb, config);
                return;
            }
            sb.AppendLine($"    ColliderBridge: Pool=<none> Count=0");
        }

        /// <summary>プールへの参照と私有バッファを手放し、公開結果を失効させる。</summary>
        public void Dispose()
        {
            // プールは SpcrSkirtCharaController が所有するため、ここでは破棄しない。
            _pool = null;
            ClearPublication();
            _privateSurfaceColliders = new SurfaceColliderInfo[0];
            _privateSurfaceColliderIsLimb = new bool[0];
        }
    }
}
