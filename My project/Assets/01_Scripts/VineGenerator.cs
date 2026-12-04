using UnityEngine;

// MeshFilterは生成したメッシュの保持、MeshRendererは描画を担当する。
// 必要なコンポーネントが不足しないよう、RequireComponentで自動追加する。
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class VineGenerator : MonoBehaviour
{
    // Procedural Mesh Generation：制御点を通る曲線に円形断面を並べ、隣接する断面を三角形で接続することでツタを生成する。
    // 成長中は面の接続を変えず、頂点座標だけを動かす。
    [Header("ツタの形状設定")]
    // 制御点はオブジェクトのローカル座標。ツタが通過する経路を決める。
    [SerializeField]
    private Vector3[] _controlPoints =
    {
        new Vector3(0f, 0.15f, 0f),
        new Vector3(0.5f, 0.13f, 0.3f),
        new Vector3(1.2f, 0.1f, 0.1f),
        new Vector3(2f, 0.06f, 0.6f),
        new Vector3(3f, 0.02f, 0.3f)
    };

    [Header("ツタの太さ設定")]
    // 半径で指定するため、実際の直径はこの値の2倍になる。
    [SerializeField, Min(0.001f)] private float _startRadius = 0.12f;
    [SerializeField, Min(0.001f)] private float _endRadius = 0.01f;

    [Header("滑らかさ設定")]
    // 長さ方向の分割数。60区間には始点と終点を含めて61個の断面が必要。
    [SerializeField, Min(2)] private int _segments = 60;

    // 円周方向の頂点数。12なら30度間隔の正十二角形になる。
    [SerializeField, Min(3)] private int _radialSegments = 12;

    [Header("成長アニメーション設定")]
    // 成長率が0から1に達するまでの時間（ゲーム内の経過秒数）。
    [SerializeField, Min(0.01f)] private float _growthDuration = 3f;

    // falseの場合は外部からPlayGrowthを呼び出すまで表示しない。
    [SerializeField] private bool _playOnAwake = true;

    [Header("枝分かれ設定")]
    // 0にすると従来どおりメインのツタだけを生成する。
    [SerializeField, Range(0, 12)] private int _branchCount = 5;
    [SerializeField, Min(0.01f)] private float _minBranchLength = 0.5f;
    [SerializeField, Min(0.01f)] private float _maxBranchLength = 1.2f;
    [SerializeField, Range(0.1f, 0.8f)] private float _branchRadiusRatio = 0.45f;
    [SerializeField, Min(0.01f)] private float _branchGrowthDuration = 1.2f;
    [SerializeField, Min(2)] private int _branchSegments = 24;
    // 同じシードなら同じ形状になるため、見た目を調整するときに再現できる。
    [SerializeField] private int _branchSeed = 123;

    // 根元と先端付近を避け、枝が集中しすぎないようにする。
    private const int MaxBranchCount = 12;
    private const float BranchStartMin = 0.15f;
    private const float BranchStartMax = 0.75f;
    // メインの先端が分岐地点を少し通過してから枝を伸ばす。
    private const float BranchStartDelay = 0.1f;
    private const float MinBranchAngle = 35f;
    private const float MaxBranchAngle = 75f;
    private const float MinBranchRadius = 0.001f;
    private const float BranchTipRatio = 0.2f;
    private const float MinGrowthDuration = 0.01f;
    private const float MinBranchLength = 0.01f;
    private const float FirstBranchPointRatio = 0.3f;
    private const float SecondBranchPointRatio = 0.65f;
    private const float MaxBranchBendRatio = 0.2f;
    private const float EndBendRatio = 0.5f;

    // 接線方向を近似するため、曲線上の少し前と後ろの点を調べる。
    private const float DirectionSampleOffset = 0.001f;

    // 方向がほぼゼロの場合に、外積で断面の向きを作れなくなるのを防ぐ。
    private const float MinimumDirection = 0.000001f;

    // 内積の絶対値がこの値を超えると、進行方向は上下方向に近いと判断する。
    private const float VerticalThreshold = 0.98f;
    private MeshFilter _meshFilter;
    private MeshRenderer _meshRenderer;

    // 実行時に生成したMeshを保持し、成長中は同じインスタンスを再利用する。
    private Mesh _generatedMesh;

    // 各頂点のローカル座標。断面番号と円周上の番号を一次元配列で管理する。
    private Vector3[] _vertices;

    // 各頂点に対応するテクスチャ座標。Uは円周方向、Vは長さ方向。
    private Vector2[] _uv;

    // 3個の頂点番号で1枚の三角形を表す。頂点を共有して側面を作る。
    private int[] _triangles;

    // 0が成長前、1が成長完了。曲線上の表示範囲を制御する。
    private float _growthProgress;

    // 成長中のみメッシュを更新し、完了後の不要な計算を避ける。
    private bool _isGrowing;

    // 成長演出が何度も開始されないようにする。
    private bool _hasStarted;

    // 発生順に枝と開始条件を保存し、成長中に未開始の枝だけを調べる。
    private VineGenerator[] _branches;
    private float[] _branchStartProgress;
    private int _nextBranchIndex;

    private void Awake()
    {
        _meshFilter = GetComponent<MeshFilter>();
        _meshRenderer = GetComponent<MeshRenderer>();
        // 初期状態では頂点がすべて原点にあるため、更新されるまで描画を隠す。
        _meshRenderer.enabled = false;

        // 曲線の区間を作るには最低2つの制御点が必要。
        if (_controlPoints == null || _controlPoints.Length < 2)
        {
            Debug.LogError("ツタの制御点を2つ以上設定してください。", this);
            return;
        }

        InitializeMesh();
        InitializeBranches();

        if (_playOnAwake)
        {
            PlayGrowth();
        }
    }

    private void Update()
    {
        if (_isGrowing)
        {
            UpdateGrowth();
        }
    }

    // 外部からも成長を開始できるようにする。現在の仕様では1回限り。
    public void PlayGrowth()
    {
        // 初期化失敗時や演出の二重実行時にメッシュを更新しない。
        if (_hasStarted || _generatedMesh == null)
        {
            return;
        }

        _hasStarted = true;
        _growthProgress = 0f;
        _isGrowing = true;
    }

    private void UpdateGrowth()
    {
        // 毎秒の増加量を1 / 成長時間とし、deltaTimeでフレームレート差を抑える。
        // MoveTowardsで成長率が1を超えないようにする。
        _growthProgress = Mathf.MoveTowards(_growthProgress, 1f, Time.deltaTime / Mathf.Max(MinGrowthDuration, _growthDuration));
        UpdateMesh(_growthProgress);
        // 有効な頂点座標を設定してから描画する。
        _meshRenderer.enabled = true;
        UpdateBranchGrowth();

        // 完成後は形状を維持したまま、毎フレームの頂点計算を停止する。
        if (_growthProgress >= 1f)
        {
            _isGrowing = false;
        }
    }

    // 枝ごとに開始地点と形状を一度だけ決め、成長中の乱数計算や生成負荷を避ける。
    private void InitializeBranches()
    {
        int branchCount = Mathf.Clamp(_branchCount, 0, MaxBranchCount);
        _branches = new VineGenerator[branchCount];
        _branchStartProgress = new float[branchCount];
        // Unity全体の乱数状態を変更しないため、枝専用の乱数を使用する。
        System.Random random = new System.Random(_branchSeed);
        for (int index = 0; index < branchCount; index++)
        {
            // 曲線のパラメータを等分し、各区間の中で発生位置をランダムにずらす。
            float sectionProgress = (index + (float)random.NextDouble()) / branchCount;
            float attachmentProgress = Mathf.Lerp(BranchStartMin, BranchStartMax, sectionProgress);
            _branchStartProgress[index] = Mathf.Clamp01(attachmentProgress + BranchStartDelay);
            _branches[index] = CreateBranch(index, attachmentProgress, random);
        }
    }

    // メインと同じメッシュ生成処理を再利用し、枝専用の生成処理を重複させない。
    private VineGenerator CreateBranch(int index, float attachmentProgress, System.Random random)
    {
        Vector3 attachmentPoint = GetCurvePoint(attachmentProgress);
        Vector3[] branchPoints = CreateBranchPoints(attachmentProgress, random);
        float parentRadius = Mathf.Lerp(_startRadius, _endRadius, attachmentProgress);
        float branchRadius = Mathf.Max(MinBranchRadius, parentRadius * _branchRadiusRatio);

        GameObject branchObject = new GameObject($"VineBranch_{index + 1:D2}");
        // Awakeより先に設定を渡すため、コンポーネントを追加する前に非アクティブにする。
        branchObject.SetActive(false);
        branchObject.transform.SetParent(transform, false);
        branchObject.transform.localPosition = attachmentPoint;
        branchObject.layer = gameObject.layer;
        VineGenerator branch = branchObject.AddComponent<VineGenerator>();
        branch._controlPoints = branchPoints;
        branch._startRadius = branchRadius;
        branch._endRadius = Mathf.Max(MinBranchRadius, Mathf.Min(_endRadius, branchRadius * BranchTipRatio));
        branch._segments = Mathf.Max(2, _branchSegments);
        branch._radialSegments = _radialSegments;
        branch._growthDuration = _branchGrowthDuration;
        branch._playOnAwake = false;
        // 枝がさらに枝を生成すると無限に増えるため、今回は一段階の分岐に限定する。
        branch._branchCount = 0;

        MeshRenderer branchRenderer = branchObject.GetComponent<MeshRenderer>();
        // マテリアルを複製せず、親と同じアセットを共有する。
        branchRenderer.sharedMaterials = _meshRenderer.sharedMaterials;
        branchRenderer.shadowCastingMode = _meshRenderer.shadowCastingMode;
        branchRenderer.receiveShadows = _meshRenderer.receiveShadows;
        // 有効化するとAwakeが実行されるが、PlayGrowthを呼ぶまでは描画されない。
        branchObject.SetActive(true);
        return branch;
    }

    // 発生地点の接線を基準に、ローカルXZ平面で左右に広がる曲線を作る。
    private Vector3[] CreateBranchPoints(float attachmentProgress, System.Random random)
    {
        Vector3 previous = GetCurvePoint(Mathf.Max(0f, attachmentProgress - DirectionSampleOffset));
        Vector3 next = GetCurvePoint(Mathf.Min(1f, attachmentProgress + DirectionSampleOffset));
        Vector3 forward = Vector3.ProjectOnPlane(next - previous, Vector3.up);
        // 水平方向が求められない場合でも、回転の基準となる方向を確保する。
        if (forward.sqrMagnitude < MinimumDirection * MinimumDirection)
        {
            forward = Vector3.forward;
        }
        forward = forward.normalized;
        float sideSign = random.Next(0, 2) == 0 ? -1f : 1f;
        float angle = Mathf.Lerp(MinBranchAngle, MaxBranchAngle, (float)random.NextDouble()) * sideSign;
        Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * forward;
        Vector3 side = Vector3.Cross(Vector3.up, direction).normalized;
        float minLength = Mathf.Max(MinBranchLength, _minBranchLength);
        float maxLength = Mathf.Max(minLength, _maxBranchLength);
        float length = Mathf.Lerp(minLength, maxLength, (float)random.NextDouble());
        float bend = length * Mathf.Lerp(-MaxBranchBendRatio, MaxBranchBendRatio, (float)random.NextDouble());

        // 枝の原点はメイン上の発生地点なので、制御点はそこからの相対座標で指定する。
        // Yを変えずに横へ広げる。床や壁との衝突判定はまだ行わない。
        return new Vector3[]
        {
            Vector3.zero,
            direction * (length * FirstBranchPointRatio),
            direction * (length * SecondBranchPointRatio) + side * bend,
            direction * length + side * (bend * EndBendRatio)
        };
    }

    // メインの成長が発生地点を通過した枝だけを順に開始する。
    private void UpdateBranchGrowth()
    {
        // 低フレームレートで複数の発生地点を通過しても、whileですべて処理する。
        while (_branches != null && _nextBranchIndex < _branches.Length && _growthProgress >= _branchStartProgress[_nextBranchIndex])
        {
            VineGenerator branch = _branches[_nextBranchIndex];
            _nextBranchIndex++;
            if (branch != null)
            {
                branch.PlayGrowth();
            }
        }
    }

    // 頂点数、UV、三角形の接続関係は成長中も変わらないため、最初に一度だけ用意する。
    private void InitializeMesh()
    {
        // 断面数は分割数 + 1。初期設定では61断面 x 12頂点 = 732頂点。
        int vertexCount = (_segments + 1) * _radialSegments;
        _vertices = new Vector3[vertexCount];
        _uv = new Vector2[vertexCount];

        // 隣接する2断面の間に12面の四角形を作り、各面を2三角形（6頂点番号）で表す。
        // 初期設定では1440三角形、配列の要素数は4320になる。
        _triangles = new int[_segments * _radialSegments * 6];

        for (int segment = 0; segment <= _segments; segment++)
        {
            for (int radial = 0; radial < _radialSegments; radial++)
            {
                // 断面ごとに頂点をまとめて並べるため、断面番号 x 円周分割数 + 円周番号で位置を求める。
                int index = segment * _radialSegments + radial;

                // 整数除算を避けるためfloatに変換する。Vは根元0から先端1まで対応する。
                // Uは0から1未満。継ぎ目用の重複頂点がないため、テクスチャに歪みが出る場合がある。
                _uv[index] = new Vector2((float)radial / _radialSegments, (float)segment / _segments);
            }
        }

        CreateTriangles();

        // 成長中に頂点を更新するため、同じMeshを使い続ける。
        _generatedMesh = new Mesh();
        _generatedMesh.name = "GeneratedVine";

        // 頻繁に頂点が書き換わることをUnityに伝え、動的メッシュ向けの扱いにする。
        _generatedMesh.MarkDynamic();
        _generatedMesh.vertices = _vertices;
        _generatedMesh.uv = _uv;
        _generatedMesh.triangles = _triangles;

        // MeshFilterに生成したMeshを直接割り当て、同じMeshを更新できるようにする。
        _meshFilter.sharedMesh = _generatedMesh;
    }

    // 曲線に沿った筒状メッシュを作る中心処理。成長率に応じて全断面の座標を再計算する。
    // 頂点の追加ではなく既存の頂点を移動するため、三角形の接続情報はそのまま使える。
    private void UpdateMesh(float growthProgress)
    {
        for (int segment = 0; segment <= _segments; segment++)
        {
            // 断面の位置を0から1に正規化する。最初の断面は0、最後の断面は1になる。
            float segmentProgress = (float)segment / _segments;

            // 成長率が0.5なら、すべての断面を曲線パラメータの前半に配置する。
            // 実際の曲線の長さに対する割合ではないため、制御点の間隔によって伸びる速度は変わる。
            float curveProgress = segmentProgress * growthProgress;

            // Catmull-Rom Splineで、円形断面の中心となる曲線上の座標を取得する。
            Vector3 center = GetCurvePoint(curveProgress);

            // 前後の点の差から曲線の接線を近似する（数値微分）。
            // 曲線の範囲外を参照しないよう、0から1に収める。
            Vector3 previous = GetCurvePoint(Mathf.Max(0f, curveProgress - DirectionSampleOffset));
            Vector3 next = GetCurvePoint(Mathf.Min(1f, curveProgress + DirectionSampleOffset));

            // 長さの影響を除くため、進行方向を単位ベクトルにする。
            Vector3 direction = (next - previous).normalized;

            // 前後の点が重なるなどして方向を求められない場合は、仮の進行方向を使う。
            if (direction.sqrMagnitude < MinimumDirection)
            {
                direction = Vector3.forward;
            }

            // 進行方向と基準方向が平行に近いと、外積がほぼゼロになる。
            // 真上・真下に近い場合は基準をY軸からX軸へ切り替えて回避する。
            // ただし基準の切り替え時に断面の向きが急変する可能性がある。
            Vector3 reference = Mathf.Abs(Vector3.Dot(direction, Vector3.up)) > VerticalThreshold ? Vector3.right : Vector3.up;

            // 外積（Cross）は2つのベクトルに垂直な方向を求める。
            // sideは断面内の横軸、upは断面内の縦軸。どちらも進行方向に垂直になる。
            // この局所座標系により、曲線の進行方向に合わせて断面を傾けられる。
            Vector3 side = Vector3.Cross(reference, direction).normalized;
            Vector3 up = Vector3.Cross(direction, side).normalized;

            // 線形補間（Lerp）で根元から先端まで半径を小さくし、植物らしい形にする。
            // 成長率ではなく断面の進捗率を使うため、成長途中も先端が細くなる。
            float radius = Mathf.Lerp(_startRadius, _endRadius, segmentProgress);

            for (int radial = 0; radial < _radialSegments; radial++)
            {
                // 円周上の位置をラジアンで表す。2πが一周（360度）に相当する。
                // 円周分割数が12なら、一周を30度ずつに分ける。
                float angle = (float)radial / _radialSegments * Mathf.PI * 2f;
                // 三角関数で単位円上の方向を求め、sideとupを使って3D空間上の断面に変換する。
                // Cosが横軸成分、Sinが縦軸成分になる。
                Vector3 offset = side * Mathf.Cos(angle) + up * Mathf.Sin(angle);
                int index = segment * _radialSegments + radial;

                // 単位円上の方向に半径を掛けて太さを反映し、中心座標を足して頂点の位置を決める。
                // この計算を全断面の全頂点に繰り返すことで、曲線に沿う筒ができる。
                _vertices[index] = center + offset * radius;
            }
        }

        // 計算済みの頂点座標をMeshへ反映する。UVと三角形の配列は作り直さない。
        _generatedMesh.vertices = _vertices;
        // 形状が変わると光の当たり方も変わるため、頂点法線を再計算する。
        _generatedMesh.RecalculateNormals();
        // 変形後のメッシュを囲む範囲を更新し、描画範囲の判定に使えるようにする。
        _generatedMesh.RecalculateBounds();
    }

    // 隣り合う断面の4頂点を結び、2枚の三角形で四角形の側面を作る。
    // 現在は側面のみを作るため、根元と先端に蓋はない。
    private void CreateTriangles()
    {
        int triangleIndex = 0;

        // 最後の断面には次の断面が存在しないため、segmentは_segments未満までとする。
        for (int segment = 0; segment < _segments; segment++)
        {
            for (int radial = 0; radial < _radialSegments; radial++)
            {
                // currentとnextは現在の断面にある隣接頂点。
                int current = segment * _radialSegments + radial;

                // 剰余演算子で円周の最後の頂点から最初の頂点に戻り、側面の隙間を防ぐ。
                int next = segment * _radialSegments + (radial + 1) % _radialSegments;

                // 次の断面は配列上で円周分割数だけ先にあるため、加算で対応する頂点を取得できる。
                int upper = current + _radialSegments;
                int upperNext = next + _radialSegments;

                // 1枚目の三角形。初期設定の最初の四角形では頂点0、1、12を接続する。
                // 頂点の登録順によって面の表裏が決まるため、順序を揃える。
                _triangles[triangleIndex++] = current;
                _triangles[triangleIndex++] = next;
                _triangles[triangleIndex++] = upper;

                // 2枚目の三角形。頂点1、13、12を接続し、1枚目と合わせて四角形を作る。
                _triangles[triangleIndex++] = next;
                _triangles[triangleIndex++] = upperNext;
                _triangles[triangleIndex++] = upper;
            }
        }
    }

    // Catmull-Rom Spline（等間隔パラメータ）の補間式で曲線上の点を求める。
    // 制御点を通過する曲線を、隣接する4点から区間ごとに計算する。
    private Vector3 GetCurvePoint(float progress)
    {
        // 制御点が5個なら4区間。全体の進捗率を0から4の区間位置に変換する。
        // 例：progressが0.375ならscaledProgressは1.5になり、第2区間の途中を表す。
        float scaledProgress = Mathf.Clamp01(progress) * (_controlPoints.Length - 1);
        // 整数部分から現在の区間を求める。終点では最後の区間を選び、配列の範囲外参照を防ぐ。
        int index = Mathf.Min(Mathf.FloorToInt(scaledProgress), _controlPoints.Length - 2);
        // 小数部分に相当する値を区間内の補間率とする。終点では1になる。
        float time = scaledProgress - index;

        // startとendは前後の制御点で、曲線が区間に入る方向と抜ける方向に影響する。
        // currentとnextは今回の区間の始点と終点で、曲線が必ず通過する点。
        // 端の区間では存在しない前後の点の代わりに端の制御点を再利用する。
        Vector3 start = _controlPoints[Mathf.Max(index - 1, 0)];
        Vector3 current = _controlPoints[index];
        Vector3 next = _controlPoints[index + 1];
        Vector3 end = _controlPoints[Mathf.Min(index + 2, _controlPoints.Length - 1)];

        // 三次多項式に必要なtの2乗と3乗をあらかじめ計算する。
        float squared = time * time;
        float cubed = squared * time;

        // Catmull-Romの三次補間式。t=0でcurrent、t=1でnextと一致する。
        // 一次項は始点側の接線に対応し、二次・三次項が曲がり方を調整する。
        // 各座標成分に同じ補間式を適用することで、3D空間の滑らかな経路を得る。
        return 0.5f * ((2f * current)
            + (-start + next) * time
            + (2f * start - 5f * current + 4f * next - end) * squared
            + (-start + 3f * current - 3f * next + end) * cubed);
    }

    // 実行時にnew Meshで生成したリソースを破棄し、不要なメモリ使用を防ぐ。
    private void OnDestroy()
    {
        if (_generatedMesh != null)
        {
            Destroy(_generatedMesh);
        }
    }
}
