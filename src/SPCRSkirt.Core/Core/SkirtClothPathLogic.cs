using System;

namespace SPCRSkirt.Core
{
    /// <summary>Rest 姿勢の採取時に記録した親・体型の基準値が、現在も使えるかの判定結果。</summary>
    public enum SkirtRestFreshness
    {
        /// <summary>基準値が未記録、世代違い、または監視対象のボーンが欠けていて判定できない。</summary>
        Unknown = 0,
        /// <summary>拘束長の更新が予約されたままで、まだ反映されていない。</summary>
        Pending = 1,
        /// <summary>親または体型が、Rest 姿勢の採取時から変化している。</summary>
        Mismatch = 2,
        /// <summary>採取時と一致し、拘束長を布長の評価に使える。</summary>
        Fresh = 3
    }

    /// <summary>
    /// Rest 姿勢の採取時に、親ボーンと体型ボーンのローカルスケール・ローカル位置を Rest 世代と一緒に保存する。
    /// 周期更新の監視値とは独立しており、Pick 時に現在値と直接比較する。
    /// </summary>
    public sealed class SkirtRestBaseline
    {
        /// <summary>1 ボーンあたりの保存値の数（スケール 3 軸＋位置 3 軸）。</summary>
        private const int Stride = 6;

        /// <summary>変化とみなす差の 2 乗。親ボーン監視の判定と同じ値。</summary>
        private const float ChangeEpsilonSq = 1e-10f;

        private float[] _values;
        private int _boneCount;
        private int _generation;
        private bool _captured;

        /// <summary>基準値の記録を始める。<see cref="Complete"/> を呼ぶまでは不明として扱う。</summary>
        /// <param name="boneCount">記録するボーンの数。</param>
        public void Begin(int boneCount)
        {
            _captured = false;
            _boneCount = Math.Max(0, boneCount);
            if (_values == null || _values.Length != _boneCount * Stride) _values = new float[_boneCount * Stride];
        }

        /// <summary>1 ボーン分のローカルスケール（s）とローカル位置（p）を記録する。</summary>
        public void SetBone(int index, float sx, float sy, float sz, float px, float py, float pz)
        {
            int at = index * Stride;
            _values[at] = sx;
            _values[at + 1] = sy;
            _values[at + 2] = sz;
            _values[at + 3] = px;
            _values[at + 4] = py;
            _values[at + 5] = pz;
        }

        /// <summary>全ボーンの記録を終え、対応する Rest 世代を確定する。</summary>
        public void Complete(int generation)
        {
            _generation = generation;
            _captured = true;
        }

        /// <summary>
        /// ボーンごとの比較に進めるかを判定する。
        /// <see cref="SkirtRestFreshness.Fresh"/> なら、続けて全ボーンを <see cref="MatchesBone"/> で比較する。
        /// </summary>
        /// <param name="refreshPending">拘束長の更新が予約中か。</param>
        /// <param name="generation">現在の Rest 世代。</param>
        /// <param name="boneCount">現在の監視対象ボーンの数。0 の場合は基準不明とする。</param>
        public SkirtRestFreshness CheckCaptured(bool refreshPending, int generation, int boneCount)
        {
            if (refreshPending) return SkirtRestFreshness.Pending;
            return _captured && boneCount > 0 && boneCount == _boneCount && generation == _generation
                ? SkirtRestFreshness.Fresh
                : SkirtRestFreshness.Unknown;
        }

        /// <summary>1 ボーン分の現在値が、記録した基準値と一致するか。非有限値は不一致とする。</summary>
        public bool MatchesBone(int index, float sx, float sy, float sz, float px, float py, float pz)
        {
            int at = index * Stride;
            return DistanceSq(at, sx, sy, sz) <= ChangeEpsilonSq && DistanceSq(at + 3, px, py, pz) <= ChangeEpsilonSq;
        }

        /// <summary>保存値の 3 軸と指定値との差の 2 乗を返す。</summary>
        private float DistanceSq(int at, float x, float y, float z)
        {
            float dx = x - _values[at], dy = y - _values[at + 1], dz = z - _values[at + 2];
            return dx * dx + dy * dy + dz * dz;
        }
    }

    /// <summary>
    /// 有効な縦・横の構造辺だけで作る、1 実体分の布長グラフ（単位は m）。
    /// せん断・曲げの拘束や、格子を補う仮想の辺は含めない。
    /// </summary>
    public sealed class SkirtClothPathGraph
    {
        /// <summary>構造辺 1 本分の両端と重み。</summary>
        private struct Edge
        {
            /// <summary>両端のポイント番号。</summary>
            public int A, B;
            /// <summary>許容される最大の長さ（m）。</summary>
            public float Weight;
            /// <summary>縦方向の構造辺か。</summary>
            public bool Vertical;
        }

        private Edge[] _edges = new Edge[64];
        private int _edgeCount;
        private bool[] _fixed = new bool[0];
        private int[] _starts;
        private int[] _incident;
        private float[] _heapKeys = new float[64];
        private int[] _heapPoints = new int[64];
        private int _heapCount;

        /// <summary>ポイント数。</summary>
        public int PointCount => _fixed.Length;

        /// <summary>採用した構造辺の数。</summary>
        public int EdgeCount => _edgeCount;

        /// <summary>辺を全て消去し、ポイント数を設定する。</summary>
        public void Reset(int pointCount)
        {
            _edgeCount = 0;
            _fixed = new bool[Math.Max(0, pointCount)];
            _starts = null;
        }

        /// <summary>固定ポイント（根側の支点）として登録する。</summary>
        public void SetFixed(int point)
        {
            if (IsPoint(point)) _fixed[point] = true;
        }

        /// <summary>固定ポイントか。範囲外の番号では false。</summary>
        public bool IsFixed(int point)
        {
            return IsPoint(point) && _fixed[point];
        }

        /// <summary>縦の構造辺を追加する。重みは <c>基準長 × 最大到達倍率</c>（最大重みで掴んだ場合の楽観的な上限）。</summary>
        public void AddVertical(int parent, int child, float length, float maxReachScale)
        {
            Add(parent, child, length * maxReachScale, true);
        }

        /// <summary>横の構造辺を追加する。重みは <c>基準長 + 両端の余裕の平均</c>。</summary>
        public void AddHorizontal(int a, int b, float length, float slackA, float slackB)
        {
            Add(a, b, length + 0.5f * (slackA + slackB), false);
        }

        /// <summary>指定ポイントから各ポイントまでの最短経路長を求める。到達できないポイントは正の無限大とする。</summary>
        /// <param name="source">始点のポイント番号。範囲外なら全ポイントを到達不能とする。</param>
        /// <param name="distances">結果の書き込み先。長さはポイント数以上。</param>
        public void ComputeDistances(int source, float[] distances)
        {
            BeginSearch(distances);
            if (IsPoint(source))
            {
                distances[source] = 0f;
                Push(0f, source);
            }
            Search(distances, null, false);
        }

        /// <summary>縦の構造辺だけをたどり、最も近い固定ポイントとその経路長を全ポイントについて求める。</summary>
        /// <param name="distances">経路長の書き込み先。到達できないポイントは正の無限大とする。</param>
        /// <param name="roots">固定ポイント番号の書き込み先。到達できないポイントは -1 とする。</param>
        public void ComputeRootDistances(float[] distances, int[] roots)
        {
            BeginSearch(distances);
            for (int i = 0; i < PointCount; i++)
            {
                roots[i] = -1;
                if (!_fixed[i]) continue;
                roots[i] = i;
                distances[i] = 0f;
                Push(0f, i);
            }
            Search(distances, roots, true);
        }

        /// <summary>ポイント番号が範囲内か。</summary>
        private bool IsPoint(int point)
        {
            return point >= 0 && point < _fixed.Length;
        }

        /// <summary>両端と重みが有効な辺だけを追加する。</summary>
        private void Add(int a, int b, float weight, bool vertical)
        {
            if (a == b || !IsPoint(a) || !IsPoint(b) || !(weight >= 0f) || float.IsInfinity(weight)) return;
            if (_edgeCount == _edges.Length) Array.Resize(ref _edges, _edgeCount * 2);
            _edges[_edgeCount++] = new Edge { A = a, B = b, Weight = weight, Vertical = vertical };
            _starts = null;
        }

        /// <summary>隣接表を用意し、全ポイントを到達不能として探索を始める。</summary>
        private void BeginSearch(float[] distances)
        {
            if (_starts == null) BuildAdjacency();
            for (int i = 0; i < PointCount; i++) distances[i] = float.PositiveInfinity;
            _heapCount = 0;
        }

        /// <summary>各ポイントに接する辺の番号を、開始位置付きの 1 次元配列へまとめる。</summary>
        private void BuildAdjacency()
        {
            var starts = new int[PointCount + 1];
            for (int e = 0; e < _edgeCount; e++)
            {
                starts[_edges[e].A + 1]++;
                starts[_edges[e].B + 1]++;
            }
            for (int i = 0; i < PointCount; i++) starts[i + 1] += starts[i];
            var next = new int[PointCount];
            Array.Copy(starts, next, PointCount);
            _incident = new int[_edgeCount * 2];
            for (int e = 0; e < _edgeCount; e++)
            {
                _incident[next[_edges[e].A]++] = e;
                _incident[next[_edges[e].B]++] = e;
            }
            _starts = starts;
        }

        /// <summary>ダイクストラ法の本体。登録済みの始点から順に最短経路長を確定する。</summary>
        private void Search(float[] distances, int[] roots, bool verticalOnly)
        {
            while (_heapCount > 0)
            {
                float distance = Pop(out int point);
                if (distance > distances[point]) continue;
                for (int k = _starts[point]; k < _starts[point + 1]; k++)
                {
                    var edge = _edges[_incident[k]];
                    if (verticalOnly && !edge.Vertical) continue;
                    int other = edge.A == point ? edge.B : edge.A;
                    float next = distance + edge.Weight;
                    if (!(next < distances[other])) continue;
                    distances[other] = next;
                    if (roots != null) roots[other] = roots[point];
                    Push(next, other);
                }
            }
        }

        /// <summary>二分ヒープへ追加する。</summary>
        private void Push(float key, int point)
        {
            if (_heapCount == _heapKeys.Length)
            {
                Array.Resize(ref _heapKeys, _heapCount * 2);
                Array.Resize(ref _heapPoints, _heapCount * 2);
            }
            int i = _heapCount++;
            while (i > 0)
            {
                int parent = (i - 1) / 2;
                if (_heapKeys[parent] <= key) break;
                _heapKeys[i] = _heapKeys[parent];
                _heapPoints[i] = _heapPoints[parent];
                i = parent;
            }
            _heapKeys[i] = key;
            _heapPoints[i] = point;
        }

        /// <summary>二分ヒープから最小の要素を取り出す。</summary>
        private float Pop(out int point)
        {
            float result = _heapKeys[0];
            point = _heapPoints[0];
            float key = _heapKeys[--_heapCount];
            int last = _heapPoints[_heapCount];
            int i = 0;
            while (true)
            {
                int child = i * 2 + 1;
                if (child >= _heapCount) break;
                if (child + 1 < _heapCount && _heapKeys[child + 1] < _heapKeys[child]) child++;
                if (key <= _heapKeys[child]) break;
                _heapKeys[i] = _heapKeys[child];
                _heapPoints[i] = _heapPoints[child];
                i = child;
            }
            _heapKeys[i] = key;
            _heapPoints[i] = last;
            return result;
        }
    }

    /// <summary>布長の評価に使う、対象実体 1 つ分の入力。</summary>
    public sealed class SkirtClothInstance
    {
        /// <summary>有効な構造辺のグラフ。</summary>
        public SkirtClothPathGraph Graph;

        /// <summary>Pick した枠の目標位置から各固定ポイントまでの直線距離（m）。固定ポイント以外の要素は使わない。</summary>
        public float[] RootRequired;
    }

    /// <summary>布長の評価に使う、相手スロット 1 つ分の入力。</summary>
    public sealed class SkirtClothPartner
    {
        /// <summary>相手スロットの番号（0 始まり）。</summary>
        public int Slot;

        /// <summary>相手スロットの重み。</summary>
        public float Weight;

        /// <summary>Pick した枠と相手の目標位置どうしの直線距離（m）。</summary>
        public float RequiredDistance;

        /// <summary>実体ごとに相手が掴むポイントの番号。掴んでいない実体は -1。</summary>
        public int[] Points;
    }

    /// <summary>布長ヒントの種類。</summary>
    public enum SkirtClothHintKind
    {
        /// <summary>案内すべき問題がない。</summary>
        None = 0,
        /// <summary>相手スロットと同じポイントを掴んでいる。</summary>
        SamePointConflict = 1,
        /// <summary>相手スロットとの間の布長が不足している。</summary>
        PartnerShortage = 2,
        /// <summary>自分の根元までの布長が不足している。</summary>
        RootShortage = 3
    }

    /// <summary>Pick 時点の布長評価の結果。長さの単位は m。</summary>
    public struct SkirtClothHintResult
    {
        /// <summary>ヒントの種類。</summary>
        public SkirtClothHintKind Kind;
        /// <summary>関係する相手スロットの番号（0 始まり）。根元の不足では -1。</summary>
        public int PartnerSlot;
        /// <summary>同一ポイントの競合で有効になるスロットの番号（0 始まり）。競合以外では -1。</summary>
        public int WinnerSlot;
        /// <summary>利用できる布長（m）。</summary>
        public float Available;
        /// <summary>必要な距離（m）。</summary>
        public float Required;
        /// <summary>代替候補のチェーン番号。見つからなければ -1。</summary>
        public int CandidateChain;

        /// <summary>不足している距離（m）。</summary>
        public float Shortage => Required - Available;
    }

    /// <summary>
    /// 代表実体のチェーン番号を候補へ変更した場合の、実体ごとのポイント番号を求める。
    /// 現在の掴み状態は変更せず、専用の出力配列だけへ書き込む。
    /// </summary>
    /// <param name="chain">候補となる代表実体のチェーン番号。</param>
    /// <param name="points">実体ごとのポイント番号の書き込み先。解決できない実体は -1 とする。</param>
    /// <returns>写像を実行できた場合は true。一部の実体だけが未解決でも true になり得る。</returns>
    public delegate bool SkirtClothCandidateResolver(int chain, int[] points);

    /// <summary>
    /// 両手で掴むときの利用可能な布長・不足距離・代替チェーンを評価する純 C# ロジック。
    /// 結果は Pick 時点の目安であり、掴み位置の自動補正は行わない。
    /// </summary>
    public static class SkirtClothPathLogic
    {
        /// <summary>布長の不足とみなす下限（m）。この値を超えた場合だけ不足とする。</summary>
        public const float ShortageThreshold = 0.005f;

        /// <summary>横方向の余裕の上限（m）。</summary>
        public const float MaxHorizontalSlack = 0.20f;

        /// <summary>カーブの評価値から、横方向の余裕（m）を決める。物理計算と布長の評価で共用する。</summary>
        /// <param name="evaluated">深さに対するカーブの評価値。非有限なら既定値 <c>0.015 × 深さ</c> を使う。</param>
        /// <param name="rate">ポイントの深さの割合（0..1）。</param>
        public static float ResolveHorizontalSlack(float evaluated, float rate)
        {
            if (float.IsNaN(evaluated) || float.IsInfinity(evaluated)) return 0.015f * rate;
            return evaluated < 0f ? 0f : evaluated > MaxHorizontalSlack ? MaxHorizontalSlack : evaluated;
        }

        /// <summary>構造辺が実際に伸びを制限するか。計算が無効な種別と、引っ張り側の剛性がない種別は経路に使わない。</summary>
        public static bool IsStructuralEdgeEffective(bool compute, float tension)
        {
            return compute && tension > 0f && !float.IsInfinity(tension);
        }

        /// <summary>必要な距離が布長をしきい値より大きく超えているか。到達不能な経路は評価不能であり、不足には含めない。</summary>
        public static bool IsShortage(float available, float required)
        {
            return !float.IsInfinity(available) && required - available > ShortageThreshold;
        }

        /// <summary>同じポイントを掴む 2 スロットのうち、a が有効になるか。重みの大きい方、同値なら番号の小さい方を優先する。</summary>
        public static bool IsPinWinner(float weightA, int slotA, float weightB, int slotB)
        {
            return weightA != weightB ? weightA > weightB : slotA < slotB;
        }

        /// <summary>チェーン番号の差を返す。環状なら短い方の周回差とする。</summary>
        public static int ChainDistance(int a, int b, int chainCount, bool loop)
        {
            int distance = Math.Abs(a - b);
            return loop ? Math.Min(distance, chainCount - distance) : distance;
        }

        /// <summary>内部の長さ（m）を表示用の cm へ換算する。</summary>
        public static float ToCentimeters(float meters)
        {
            return meters * 100f;
        }

        /// <summary>
        /// Pick 直後の掴み位置を評価し、問題があれば代替チェーンを探す。
        /// 同一ポイントの競合を最優先とし、次に全実体・全相手・根元のうち最大の不足を選ぶ。
        /// </summary>
        /// <param name="slot">Pick したスロットの番号。</param>
        /// <param name="weight">Pick したスロットの重み。</param>
        /// <param name="points">実体ごとに Pick したスロットが掴むポイント。掴んでいない実体は -1。</param>
        /// <param name="instances">実体ごとの入力。対象グループに含まれない実体は null。</param>
        /// <param name="partners">有効な相手スロット。</param>
        /// <param name="currentChain">代表実体の現在のチェーン番号。</param>
        /// <param name="chainCount">代表実体のチェーン数。</param>
        /// <param name="maxCandidateChain">候補にできるチェーン番号の上限。</param>
        /// <param name="loop">代表実体のチェーンが環状につながっているか。</param>
        /// <param name="resolveCandidate">候補のチェーン番号を実体ごとのポイントへ写像する処理。</param>
        public static SkirtClothHintResult Evaluate(int slot, float weight, int[] points,
            SkirtClothInstance[] instances, SkirtClothPartner[] partners, int currentChain, int chainCount,
            int maxCandidateChain, bool loop, SkirtClothCandidateResolver resolveCandidate)
        {
            var search = new Search(slot, weight, instances, partners);
            search.Evaluate(points, out var result);
            if (result.Kind == SkirtClothHintKind.None || resolveCandidate == null) return result;

            var candidatePoints = new int[instances.Length];
            int bestDistance = int.MaxValue;
            for (int chain = 0; chain < chainCount && chain <= maxCandidateChain; chain++)
            {
                if (chain == currentChain) continue;
                int distance = ChainDistance(chain, currentChain, chainCount, loop);
                if (distance >= bestDistance) continue;
                for (int i = 0; i < candidatePoints.Length; i++) candidatePoints[i] = -1;
                if (!resolveCandidate(chain, candidatePoints) || !search.IsAcceptable(candidatePoints)) continue;
                bestDistance = distance;
                result.CandidateChain = chain;
            }
            return result;
        }

        /// <summary>1 回の Pick で使う最短経路長を保持し、複数の掴み位置を同じ条件で評価する。</summary>
        private sealed class Search
        {
            private readonly int _slot;
            private readonly float _weight;
            private readonly SkirtClothInstance[] _instances;
            private readonly SkirtClothPartner[] _partners;
            private readonly float[][] _rootDistances;
            private readonly int[][] _roots;
            private readonly float[][][] _partnerDistances;

            /// <summary>全ての対象実体について、根元と各相手からの最短経路長を求める。</summary>
            public Search(int slot, float weight, SkirtClothInstance[] instances, SkirtClothPartner[] partners)
            {
                _slot = slot;
                _weight = weight;
                _instances = instances;
                _partners = partners;
                _rootDistances = new float[instances.Length][];
                _roots = new int[instances.Length][];
                _partnerDistances = new float[partners.Length][][];
                for (int p = 0; p < partners.Length; p++) _partnerDistances[p] = new float[instances.Length][];

                for (int i = 0; i < instances.Length; i++)
                {
                    if (instances[i] == null) continue;
                    var graph = instances[i].Graph;
                    _rootDistances[i] = new float[graph.PointCount];
                    _roots[i] = new int[graph.PointCount];
                    graph.ComputeRootDistances(_rootDistances[i], _roots[i]);
                    for (int p = 0; p < partners.Length; p++)
                    {
                        if (partners[p].Points[i] < 0) continue;
                        _partnerDistances[p][i] = new float[graph.PointCount];
                        graph.ComputeDistances(partners[p].Points[i], _partnerDistances[p][i]);
                    }
                }
            }

            /// <summary>全ての対象実体で解決済みで、競合・不足・評価不能のいずれもない掴み位置か。</summary>
            public bool IsAcceptable(int[] points)
            {
                for (int i = 0; i < _instances.Length; i++)
                {
                    if (_instances[i] == null) continue;
                    int point = points[i];
                    if (point < 0 || point >= _instances[i].Graph.PointCount || _instances[i].Graph.IsFixed(point)) return false;
                }
                // 同一ポイントの候補は、布長の判定より前に除外する。
                return FindSamePoint(points) < 0 && Evaluate(points, out var result) &&
                    result.Kind == SkirtClothHintKind.None;
            }

            /// <summary>掴み位置を評価し、最も優先度の高い問題を返す。</summary>
            /// <param name="points">実体ごとのポイント番号。未解決の実体は評価しない。</param>
            /// <param name="result">評価結果。</param>
            /// <returns>全ての経路を評価できた場合は true。非連結の経路が 1 つでもあれば false。</returns>
            public bool Evaluate(int[] points, out SkirtClothHintResult result)
            {
                result = new SkirtClothHintResult { PartnerSlot = -1, WinnerSlot = -1, CandidateChain = -1 };
                int same = FindSamePoint(points);
                if (same >= 0)
                {
                    var partner = _partners[same];
                    result.Kind = SkirtClothHintKind.SamePointConflict;
                    result.PartnerSlot = partner.Slot;
                    result.WinnerSlot = IsPinWinner(_weight, _slot, partner.Weight, partner.Slot) ? _slot : partner.Slot;
                    return true;
                }

                bool evaluable = true;
                for (int i = 0; i < _instances.Length; i++)
                {
                    int point = points[i];
                    if (_instances[i] == null || point < 0) continue;
                    for (int p = 0; p < _partners.Length; p++)
                    {
                        if (_partnerDistances[p][i] == null) continue;
                        evaluable &= Consider(_partnerDistances[p][i][point], _partners[p].RequiredDistance,
                            SkirtClothHintKind.PartnerShortage, _partners[p].Slot, ref result);
                    }
                    int root = _roots[i][point];
                    evaluable &= root >= 0 && Consider(_rootDistances[i][point], _instances[i].RootRequired[root],
                        SkirtClothHintKind.RootShortage, -1, ref result);
                }
                return evaluable;
            }

            /// <summary>同じポイントを掴む相手のうち最も優先度の高いものの添字を返す。なければ -1。</summary>
            private int FindSamePoint(int[] points)
            {
                int best = -1;
                for (int p = 0; p < _partners.Length; p++)
                {
                    for (int i = 0; i < _instances.Length; i++)
                    {
                        if (_instances[i] == null || points[i] < 0 || points[i] != _partners[p].Points[i]) continue;
                        if (best < 0 || IsPinWinner(_partners[p].Weight, _partners[p].Slot,
                                _partners[best].Weight, _partners[best].Slot)) best = p;
                        break;
                    }
                }
                return best;
            }

            /// <summary>1 経路を評価し、これまでより大きな不足なら結果を置き換える。到達不能なら false を返す。</summary>
            private static bool Consider(float available, float required, SkirtClothHintKind kind, int partnerSlot,
                ref SkirtClothHintResult result)
            {
                if (float.IsInfinity(available)) return false;
                if (IsShortage(available, required) &&
                    (result.Kind == SkirtClothHintKind.None || required - available > result.Shortage))
                {
                    result.Kind = kind;
                    result.PartnerSlot = partnerSlot;
                    result.Available = available;
                    result.Required = required;
                }
                return true;
            }
        }
    }
}
