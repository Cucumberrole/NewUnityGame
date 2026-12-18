using System.Collections;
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

    [Header("床から壁への侵食設定")]
    // OFFなら従来の床用ツタと同じ向きで生成する。壁用ツタだけ有効にする。
    [SerializeField] private bool _enableWallGrowth;

    // 曲線パラメータのどこから床の法線を壁の法線へ切り替えるか指定する。
    // 制御点の区間を基準とした割合であり、実際の曲線の長さの割合ではない。
    [SerializeField, Range(0f, 1f)] private float _wallTransitionStart = 0.33f;
    [SerializeField, Range(0f, 1f)] private float _wallTransitionEnd = 0.58f;

    // 壁から部屋の内側へ向かう法線をローカル座標で指定する。
    // 奥の壁（+Z側）を登る場合は-Z方向となる。
    [SerializeField] private Vector3 _wallNormal = Vector3.back;

    // 自動生成される枝は、親の発生地点の基準法線を引き継ぐ。
    // 子の座標系は親に対して回転させないため、そのまま同じ法線を利用できる。
    private Vector3 _inheritedSurfaceNormal = Vector3.up;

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

    [Header("二次分岐設定")]
    // 一次分岐の枝1本から生える細い枝の本数。0なら従来の一次分岐だけになる。
    [SerializeField, Range(0, MaxSecondaryBranchCount)] private int _secondaryBranchCount = 2;

    // 一次分岐の根元から先端までの距離に対する二次分岐の長さの上限倍率。
    [SerializeField, Range(0.1f, 1f)] private float _secondaryBranchLengthRatio = 0.55f;

    // 二次分岐の根元の半径を、親の枝の接続地点における完成時の半径から求める。
    [SerializeField, Range(0.1f, 0.8f)] private float _secondaryBranchRadiusRatio = 0.5f;

    // 細く短い枝は一次分岐より短い時間で伸び切るようにする。
    [SerializeField, Min(MinGrowthDuration)] private float _secondaryBranchGrowthDuration = 0.8f;

    // 細い枝に葉が密集しないよう、二次分岐専用の枚数とサイズ倍率を設定する。
    [SerializeField, Range(0, MaxLeafCount)] private int _secondaryLeafCount = 2;
    [SerializeField, Range(0.1f, 1f)] private float _secondaryLeafScaleRatio = 0.65f;

    [Header("葉っぱの自動生成設定")]
    // 葉っぱの形状やマテリアルをPrefabにまとめ、生成処理から分離する。
    [SerializeField] private LeafGenerator _leafPrefab;

    // メインと一次分岐で枚数を分け、細い枝に葉が密集しすぎるのを防ぐ。
    [SerializeField, Range(0, MaxLeafCount)] private int _mainLeafCount = 8;
    [SerializeField, Range(0, MaxLeafCount)] private int _branchLeafCount = 3;

    // Prefabの元のスケールに掛ける倍率。葉の縦横比を保ちながら個体差を作る。
    [SerializeField, Min(MinLeafScaleLimit)] private float _minLeafScale = 0.6f;
    [SerializeField, Min(MinLeafScaleLimit)] private float _maxLeafScale = 1.3f;

    // 接線から左右に振る角度の絶対値。左右の符号は生成順に切り替える。
    [SerializeField, Range(0f, MaxLeafAngleLimit)] private float _minLeafAngle = 35f;
    [SerializeField, Range(0f, MaxLeafAngleLimit)] private float _maxLeafAngle = 75f;

    // 同じSeedで配置を再現できるよう、枝の形状を決める乱数とは分離する。
    [SerializeField] private int _leafSeed = 123;

    [Header("葉っぱの成長アニメーション設定")]
    // 1枚の葉が芽の状態から、ランダムに決めた完成サイズへ成長するまでの時間。
    [SerializeField, Min(MinGrowthDuration)] private float _leafGrowthDuration = 0.65f;

    // 隣り合う葉の成長開始に最低限必要な間隔。
    // 0にすると、ツタの先端が各取り付け地点に到達した時点で成長を開始できる。
    [SerializeField, Min(0f)] private float _leafGrowthInterval = 0.08f;

    private const int MaxLeafCount = 64;
    private const float MinLeafScaleLimit = 0.01f;
    private const float MaxLeafAngleLimit = 90f;
    // 根元と先端を避け、接続部や細い先端に葉が集中するのを抑える。
    private const float LeafStartMin = 0.12f;
    private const float LeafStartMax = 0.9f;
    // 各区間の端を避け、隣接する葉が極端に近づくことを抑える。
    private const float LeafJitterMin = 0.2f;
    private const float LeafJitterMax = 0.8f;

    // 枝の本数が0のメインも存在するため、枝かどうかは別の状態で判定する。
    private bool _isBranch;

    // メインを深さ0、一次分岐を1、二次分岐を2として管理する。
    // 本数が0かどうかとは別に深さを持つことで、再帰的な生成に明確な終了条件を設ける。
    private int _branchDepth;
    private const int MaxBranchDepth = 2;
    private const int MaxSecondaryBranchCount = 4;
    private const float SecondaryMinLengthRatio = 0.6f;
    private const int SeedMultiplier = 397;

    // 葉の根元を断面の内側に少し埋め、接続部に隙間ができにくくする。
    private const float LeafAttachmentRadiusRatio = 0.8f;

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

    // 葉の配置情報を事前に保存することで、成長中に乱数を引き直さないようにする。
    private sealed class LeafPlacement
    {
        public float Progress { get; set; }
        public float Angle { get; set; }
        public float Scale { get; set; }
        public Transform LeafTransform { get; set; }
        public Vector3 Center { get; set; }
        public Vector3 Up { get; set; }
        public Quaternion RestRotation { get; set; }
        public float Phase { get; set; }
    }

    // 配置情報は根元から先端の順番で保存し、まだ生えていない葉だけを順番に確認する。
    private LeafPlacement[] _leafPlacements;
    private int _nextLeafIndex;
    // 葉が同時に密集して成長するのを抑えるため、次の葉までの待機時間を管理する。
    private float _leafStartCooldown;

    [Header("ツタと葉の揺れ")]
    [SerializeField] private bool _enableSway = true;
    [Tooltip("主ツタの先端の最大移動量。ローカル座標で指定します。")]
    [SerializeField, Min(0f)] private float _vineSwayAmount = 0.035f;
    [Tooltip("主な波の速さ。1で毎秒1往復、0でツタの揺れを解除します。")]
    [SerializeField, Min(0f)] private float _vineSwaySpeed = 0.28f;
    [Tooltip("葉の元の向きから左右に振れる最大角度です。")]
    [SerializeField, Range(0f, 30f)] private float _leafSwayAngle = 9f;
    [SerializeField, Min(0f)] private float _leafSwaySpeed = 0.75f;

    private const float FullTurn = 2f * Mathf.PI;
    private const float PhaseSpacing = 2.4f;
    private const float SecondaryFrequency = 1.63f;
    private const float SecondaryWeight = 0.28f;
    private const float BranchDamping = 0.55f;
    private VineGenerator _swayRoot;
    private float _phase;
    private float _vineTime;
    private float _leafTime;
    private bool _wasSwaying;
    private bool _wasBending;
    private Vector3[] _restVertices;
    private Vector3[] _windDirections;
    private Vector3[] _sectionOffsets;
    private Vector3 _branchOrigin;
    private float _attachmentProgress;

    private bool _isGrowthPending;

    // Inspectorから実行し、パズルの開始通知とツタ自身の描画を別々に確認する。
    [ContextMenu("ツタの状態を確認")]
    private void ReportGrowth()
    {
        if (!Application.isPlaying)
        {
            Debug.Log("再生中に実行してください。", this);
            return;
        }
        if (_generatedMesh == null)
        {
            Debug.LogWarning($"[{name}] 未初期化。階層内で有効={gameObject.activeInHierarchy}、開始待ち={_isGrowthPending}。制御点と親の有効状態を確認してください。", this);
            return;
        }
        Vector3 start = transform.TransformPoint(GetCurvePoint(0f));
        Vector3 end = transform.TransformPoint(GetCurvePoint(1f));
        Debug.Log($"[{name}] 開始済み={_hasStarted}、成長率={_growthProgress:P0}、有効={isActiveAndEnabled}、描画設定={_meshRenderer.enabled}、壁設定={_enableWallGrowth}、根元={start}、予定先端={end}、現在の描画範囲={_meshRenderer.bounds}", this);
    }

    [ContextMenu("このツタをテスト再生")]
    private void TestGrowth()
    {
        if (!Application.isPlaying || !isActiveAndEnabled || _hasStarted)
        {
            ReportGrowth();
            return;
        }
        PlayGrowth();
        ReportGrowth();
    }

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

        // 同じ設定のツタを複製しても、全てが同時に往復しないようにする。
        if (!_isBranch)
        {
            _swayRoot = this;
            _phase = (float)new System.Random(GetInstanceID()).NextDouble() * FullTurn;
        }
        InitializeMesh();
        InitializeLeaves();
        InitializeBranches();

        if (_playOnAwake || _isGrowthPending)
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
        else if (_hasStarted && _growthProgress > 0f)
        {
            UpdateSway(false);
        }

        // ツタが伸び切っても、開始間隔の影響で未生成の葉が残る場合がある。
        // メッシュの更新とは独立させ、最後の葉まで生成できるようにする。
        if (_hasStarted && _leafPlacements != null && _nextLeafIndex < _leafPlacements.Length)
        {
            UpdateLeafGrowth();
        }
    }

    // 外部からも成長を開始できるようにする。現在の仕様では1回限り。
    public void PlayGrowth()
    {
        // 初期化失敗時や演出の二重実行時にメッシュを更新しない。
        // 非アクティブな親が有効になる前に届いた開始通知を、Awakeまで保留する。
        if (_generatedMesh == null)
        {
            _isGrowthPending = true;
            return;
        }
        _isGrowthPending = false;
        if (_hasStarted)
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
        // 葉の生成で問題が起きても、先に主ツタの頂点を描画に反映しておく。
        UpdateSway(true);
        // 有効な頂点座標を設定してから描画する。
        _meshRenderer.enabled = true;
        UpdateBranchGrowth();

        // 完成後は曲線と断面の再生成を止め、揺れには保存した頂点を使う。
        if (_growthProgress >= 1f)
        {
            _isGrowing = false;
        }
    }

    // 初期化時に葉の位置・角度・倍率だけを決め、実際のPrefab生成はツタの到達時まで待つ。
    // 枝も同じ処理を利用するため、葉の配置処理を重複させる必要がない。
    private void InitializeLeaves()
    {
        int leafCount = Mathf.Clamp(_isBranch ? _branchLeafCount : _mainLeafCount, 0, MaxLeafCount);
        // Prefabが未設定でもツタや枝の成長を妨げない。0枚なら生成を省略する。
        if (_leafPrefab == null || leafCount == 0)
        {
            return;
        }

        _leafPlacements = new LeafPlacement[leafCount];

        // 最大値が最小値より小さく設定された場合でも、有効な範囲になるように補正する。
        float minScale = Mathf.Max(MinLeafScaleLimit, _minLeafScale);
        float maxScale = Mathf.Max(minScale, _maxLeafScale);
        float minAngle = Mathf.Clamp(_minLeafAngle, 0f, MaxLeafAngleLimit);
        float maxAngle = Mathf.Clamp(_maxLeafAngle, minAngle, MaxLeafAngleLimit);
        // Unity全体の乱数状態や枝の形状に影響しないようにする。
        System.Random random = new System.Random(_leafSeed);
        float sideSign = random.Next(0, 2) == 0 ? -1f : 1f;

        for (int index = 0; index < leafCount; index++)
        {
            // 曲線のパラメータ範囲を枚数で等分し、区間内で位置を少しずらす。
            // 完全なランダム配置と異なり、特定の場所に葉が集中しにくくなる。
            // 曲線の実際の長さではなくパラメータを等分するため、距離は完全な等間隔にはならない。
            float jitter = Mathf.Lerp(LeafJitterMin, LeafJitterMax, (float)random.NextDouble());
            float sectionProgress = (index + jitter) / leafCount;
            float progress = Mathf.Lerp(LeafStartMin, LeafStartMax, sectionProgress);
            float angle = Mathf.Lerp(minAngle, maxAngle, (float)random.NextDouble()) * sideSign;
            float scale = Mathf.Lerp(minScale, maxScale, (float)random.NextDouble());

            _leafPlacements[index] = new LeafPlacement
            {
                Progress = progress,
                Angle = angle,
                Scale = scale
            };
            // 角度の符号を反転させ、次の葉を反対側へ向ける。
            sideSign = -sideSign;
        }
    }

    // ツタの先端が取り付け地点に到達し、開始間隔も満たした葉を生成する。
    private void UpdateLeafGrowth()
    {
        _leafStartCooldown = Mathf.Max(0f, _leafStartCooldown - Time.deltaTime);
        // 間隔が0の場合、1フレームで複数の取り付け地点を通過しても取りこぼさない。
        while (_nextLeafIndex < _leafPlacements.Length && _leafStartCooldown <= 0f)
        {
            LeafPlacement placement = _leafPlacements[_nextLeafIndex];
            // 両方とも曲線全体を0～1で表す値なので、先端が到達したか直接比較できる。
            if (_growthProgress < placement.Progress)
            {
                break;
            }

            if (_leafPrefab != null)
            {
                CreateLeaf(_nextLeafIndex, placement);
            }
            // 開始済みの葉は次回以降調べないことで、重複生成を防ぐ。
            _nextLeafIndex++;
            _leafStartCooldown = Mathf.Max(0f, _leafGrowthInterval);
        }
    }

    // 計算済みの配置情報から葉を1枚生成し、その時点のツタの太さに合わせて接続する。
    private void CreateLeaf(int index, LeafPlacement placement)
    {
        float progress = placement.Progress;
        Vector3 center = GetCurvePoint(progress);

        // 前後の曲線座標の差から接線を近似し、ツタの進行方向を求める。
        Vector3 previous = GetCurvePoint(Mathf.Max(0f, progress - DirectionSampleOffset));
        Vector3 next = GetCurvePoint(Mathf.Min(1f, progress + DirectionSampleOffset));
        Vector3 direction = (next - previous).normalized;
        if (direction.sqrMagnitude < MinimumDirection)
        {
            direction = Vector3.forward;
        }

        // UpdateMeshと同じ基準法線を使うことで、壁では葉の表側を部屋の内側へ向ける。
        Vector3 reference = GetSectionReference(direction, progress);
        Vector3 side = Vector3.Cross(reference, direction).normalized;
        Vector3 up = Vector3.Cross(direction, side).normalized;
        // 葉の根元を追従させる際に曲線と接線を毎フレーム計算し直さないよう、保存する。
        placement.Center = center;
        placement.Up = up;

        // LeafGeneratorではローカルZ軸が根元から先端への方向なので、
        // 接線を断面の上方向を軸に回転させ、LookRotationで葉のZ軸を合わせる。
        Vector3 leafDirection = Quaternion.AngleAxis(placement.Angle, up) * direction;
        Quaternion leafRotation = Quaternion.LookRotation(leafDirection, up);

        // 曲線の座標はローカル座標のため、ツタの子として生成してから位置と回転を設定する。
        LeafGenerator leaf = Instantiate(_leafPrefab, transform, false);
        leaf.gameObject.name = $"VineLeaf_{index + 1:D2}";
        placement.LeafTransform = leaf.transform;
        placement.RestRotation = leafRotation;
        placement.Phase = _phase + index * PhaseSpacing;
        UpdateLeafAttachment(placement);
        // Prefabの元の形状比率と葉ごとのランダムな倍率を、完成時のサイズとして保存する。
        Vector3 targetScale = _leafPrefab.transform.localScale * placement.Scale;
        // 葉のメッシュは根元が原点なので、Scaleを変えてもツタとの接続位置は移動しない。
        leaf.transform.localScale = Vector3.zero;
        // 到達判定と開始間隔はUpdateLeafGrowthで管理するため、ここではすぐ成長を始める。
        StartCoroutine(GrowLeaf(leaf.transform, targetScale));
    }

    // ツタが伸びる間だけ、生成済みの葉の根元を現在の断面の太さに合わせる。
    private void UpdateLeafAttachments()
    {
        if (_leafPlacements == null)
        {
            return;
        }

        for (int index = 0; index < _nextLeafIndex; index++)
        {
            UpdateLeafAttachment(_leafPlacements[index]);
        }
    }

    private void UpdateLeafAttachment(LeafPlacement placement)
    {
        if (placement.LeafTransform == null || _growthProgress <= 0f)
        {
            return;
        }

        // UpdateMeshでは曲線上の進捗率 = 断面の進捗率 × ツタの成長率としている。
        // 逆に取り付け地点の進捗率を成長率で割ると、現在の断面の位置を求められる。
        // 例：地点0.3、成長率0.6なら断面の進捗率は0.5となる。
        float sectionProgress = Mathf.Clamp01(placement.Progress / _growthProgress);
        float radius = Mathf.Lerp(_startRadius, _endRadius, sectionProgress);
        // 現在の半径を基準に葉の根元を少し内側へ埋め、太さの変化による浮きを抑える。
        // 葉の根元を断面に追従させ、毎回元の回転から計算して角度の累積を防ぐ。
        placement.LeafTransform.localPosition = placement.Center + SampleOffset(placement.Progress) + placement.Up * (radius * LeafAttachmentRadiusRatio);
        float angle = _swayRoot._enableSway && _swayRoot._leafSwaySpeed > 0f ? _swayRoot._leafSwayAngle * Wave(_leafTime, placement.Phase) : 0f;
        placement.LeafTransform.localRotation = Quaternion.AngleAxis(angle, placement.Up) * placement.RestRotation;
    }

    // 葉のメッシュを再生成せず、Transformの拡大だけで成長を表現する。
    private IEnumerator GrowLeaf(Transform leafTransform, Vector3 targetScale)
    {
        float elapsedTime = 0f;
        // Inspector以外から0以下が設定されても、除算でエラーが起きないようにする。
        float duration = Mathf.Max(MinGrowthDuration, _leafGrowthDuration);
        while (elapsedTime < duration)
        {
            // 演出中に葉が削除された場合は、存在しないTransformへのアクセスを防ぐ。
            if (leafTransform == null)
            {
                yield break;
            }

            // deltaTimeを加算し、フレームレートではなくゲーム内の経過秒数で成長させる。
            elapsedTime += Time.deltaTime;
            float progress = Mathf.Clamp01(elapsedTime / duration);
            // SmoothStepは開始と終了付近の変化を緩やかにし、急な拡大・停止を避ける。
            float smoothProgress = Mathf.SmoothStep(0f, 1f, progress);
            // 全軸に共通の成長率を掛けることで、葉の縦横比を維持する。
            leafTransform.localScale = Vector3.Lerp(Vector3.zero, targetScale, smoothProgress);
            // 次のフレームまで処理を中断し、他のツタやパズルの処理を止めない。
            yield return null;
        }

        // 最後に完成サイズを直接設定し、フレームの間隔による誤差を残さない。
        if (leafTransform != null)
        {
            leafTransform.localScale = targetScale;
        }
    }

    // 枝ごとに開始地点と形状を一度だけ決め、成長中の乱数計算や生成負荷を避ける。
    private void InitializeBranches()
    {
        // 深さ2に到達したら、設定値にかかわらず新しい枝を作らない。
        // 子のAwakeから同じ処理が呼ばれるため、ここで再帰を止める必要がある。
        int branchCount = _branchDepth >= MaxBranchDepth ? 0 : Mathf.Clamp(_branchCount, 0, MaxBranchCount);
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
        // 子のAwakeより前に親の設定を共有し、実行中の調整を二次分岐にも反映する。
        branch._swayRoot = _swayRoot;
        branch._phase = _phase + (index + 1) * PhaseSpacing;
        branch._branchOrigin = attachmentPoint;
        branch._attachmentProgress = attachmentProgress;
        branch._controlPoints = branchPoints;
        branch._startRadius = branchRadius;
        branch._endRadius = Mathf.Max(MinBranchRadius, Mathf.Min(_endRadius, branchRadius * BranchTipRatio));
        branch._segments = Mathf.Max(2, _branchSegments);
        branch._radialSegments = _radialSegments;
        branch._growthDuration = _branchGrowthDuration;
        branch._playOnAwake = false;
        // 子は親より1段深くなる。設定は有効化してAwakeが呼ばれる前に渡す。
        branch._branchDepth = _branchDepth + 1;
        // 枝が床または壁に沿って広がるよう、発生地点の法線をAwakeより前に渡す。
        // 二次分岐もこの値を引き継ぐため、壁上でも水平面へ戻らない。
        branch._inheritedSurfaceNormal = GetSurfaceNormal(attachmentProgress);
        ConfigureChildBranches(branch, branchPoints, index);

        // 枝が有効化される前に葉の設定を渡し、メインと同じPrefabを再利用する。
        branch._isBranch = true;
        branch._leafPrefab = _leafPrefab;
        // 二次分岐の葉は一次分岐の葉より小さくし、細い枝との見た目のバランスを取る。
        bool isSecondaryBranch = branch._branchDepth == MaxBranchDepth;
        float leafScaleRatio = isSecondaryBranch ? Mathf.Clamp(_secondaryLeafScaleRatio, 0.1f, 1f) : 1f;
        branch._branchLeafCount = isSecondaryBranch ? _secondaryLeafCount : _branchLeafCount;
        branch._minLeafScale = _minLeafScale * leafScaleRatio;
        branch._maxLeafScale = _maxLeafScale * leafScaleRatio;
        branch._minLeafAngle = _minLeafAngle;
        branch._maxLeafAngle = _maxLeafAngle;
        // 枝も親と同じ成長時間・開始間隔を使うよう、Awakeより前に設定を渡す。
        branch._leafGrowthDuration = _leafGrowthDuration;
        branch._leafGrowthInterval = _leafGrowthInterval;
        // 枝ごとに異なるSeedを使い、同じ配置パターンが繰り返されるのを防ぐ。
        // uncheckedにより、Seedがintの上限付近でも加算時に例外が発生しない。
        // 一次分岐では従来のSeedを維持し、二次分岐は親のSeedと番号を組み合わせる。
        branch._leafSeed = isSecondaryBranch ? CreateChildSeed(_leafSeed, index) : unchecked(_leafSeed + index + 1);

        MeshRenderer branchRenderer = branchObject.GetComponent<MeshRenderer>();
        // マテリアルを複製せず、親と同じアセットを共有する。
        branchRenderer.sharedMaterials = _meshRenderer.sharedMaterials;
        branchRenderer.shadowCastingMode = _meshRenderer.shadowCastingMode;
        branchRenderer.receiveShadows = _meshRenderer.receiveShadows;
        // 有効化するとAwakeが実行されるが、PlayGrowthを呼ぶまでは描画されない。
        branchObject.SetActive(true);
        return branch;
    }

    // 一次分岐に二次分岐用の設定を渡すことで、既存の枝生成処理を再利用する。
    private void ConfigureChildBranches(VineGenerator branch, Vector3[] branchPoints, int index)
    {
        // 二次分岐では必ず0本にする。InitializeBranches側でも深さを確認して二重に制限する。
        branch._branchCount = 0;
        if (branch._branchDepth >= MaxBranchDepth)
        {
            return;
        }

        branch._branchCount = Mathf.Clamp(_secondaryBranchCount, 0, MaxSecondaryBranchCount);
        // 生成した一次分岐の根元から先端までの直線距離を基準にする。
        // 曲線の弧長ではないが、親のサイズに応じて自然に長さを変えられる。
        float parentLength = Vector3.Distance(branchPoints[0], branchPoints[branchPoints.Length - 1]);
        float lengthRatio = Mathf.Clamp(_secondaryBranchLengthRatio, 0.1f, 1f);
        branch._maxBranchLength = Mathf.Max(MinBranchLength, parentLength * lengthRatio);
        branch._minBranchLength = Mathf.Max(MinBranchLength, branch._maxBranchLength * SecondaryMinLengthRatio);
        branch._branchRadiusRatio = Mathf.Clamp(_secondaryBranchRadiusRatio, 0.1f, 0.8f);
        branch._branchGrowthDuration = Mathf.Max(MinGrowthDuration, _secondaryBranchGrowthDuration);
        branch._branchSegments = _branchSegments;

        // 親の乱数とは別のSeedを使うことで、二次分岐を増減しても一次分岐の形状を変えない。
        branch._branchSeed = CreateChildSeed(_branchSeed, index);
        // 一次分岐が子を生成するときに、二次分岐の葉専用設定を参照できるようにする。
        branch._secondaryLeafCount = _secondaryLeafCount;
        branch._secondaryLeafScaleRatio = _secondaryLeafScaleRatio;
    }

    // 親のSeedと子の番号を混ぜ、別の親から生える枝に同じ乱数列が繰り返されるのを抑える。
    private static int CreateChildSeed(int parentSeed, int index)
    {
        return unchecked((parentSeed * SeedMultiplier) ^ (index + 1));
    }

    // 発生地点の接線を基準に、床または壁に沿う平面で左右に広がる曲線を作る。
    private Vector3[] CreateBranchPoints(float attachmentProgress, System.Random random)
    {
        Vector3 previous = GetCurvePoint(Mathf.Max(0f, attachmentProgress - DirectionSampleOffset));
        Vector3 next = GetCurvePoint(Mathf.Min(1f, attachmentProgress + DirectionSampleOffset));
        Vector3 surfaceNormal = GetSurfaceNormal(attachmentProgress);
        // 接線から法線方向の成分を除くと、床や壁に沿う進行方向が得られる。
        // これにより、壁上の枝も壁面と平行な方向へ伸びるようになる。
        Vector3 forward = Vector3.ProjectOnPlane(next - previous, surfaceNormal);
        if (forward.sqrMagnitude < MinimumDirection * MinimumDirection)
        {
            // 接線と法線が平行に近い場合でも、面に沿う方向を確保する。
            forward = Vector3.ProjectOnPlane(Vector3.forward, surfaceNormal);
            if (forward.sqrMagnitude < MinimumDirection * MinimumDirection)
            {
                forward = Vector3.ProjectOnPlane(Vector3.right, surfaceNormal);
            }
        }
        forward = forward.normalized;
        float sideSign = random.Next(0, 2) == 0 ? -1f : 1f;
        float angle = Mathf.Lerp(MinBranchAngle, MaxBranchAngle, (float)random.NextDouble()) * sideSign;
        // 法線を回転軸にすることで、床では水平方向、壁では壁面内に枝を振り分ける。
        Vector3 direction = Quaternion.AngleAxis(angle, surfaceNormal) * forward;
        Vector3 side = Vector3.Cross(surfaceNormal, direction).normalized;
        float minLength = Mathf.Max(MinBranchLength, _minBranchLength);
        float maxLength = Mathf.Max(minLength, _maxBranchLength);
        float length = Mathf.Lerp(minLength, maxLength, (float)random.NextDouble());
        float bend = length * Mathf.Lerp(-MaxBranchBendRatio, MaxBranchBendRatio, (float)random.NextDouble());

        // 枝の原点はメイン上の発生地点なので、制御点はそこからの相対座標で指定する。
        // 基準法線に垂直な平面に枝を広げる。床や壁との衝突判定はまだ行わない。
        return new Vector3[]
        {
            Vector3.zero,
            direction * (length * FirstBranchPointRatio),
            direction * (length * SecondBranchPointRatio) + side * bend,
            direction * length + side * (bend * EndBendRatio)
        };
    }

    // 親の成長が発生地点を通過した枝だけを順に開始する。
    // 一次分岐にも同じ判定があるため、二次分岐は一次分岐の成長に合わせて伸びる。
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

    // 進捗率に応じて床から壁へ法線を滑らかに切り替える。
    // 法線は面に垂直な方向であり、枝を広げる平面と葉の表側を決めるために使う。
    private Vector3 GetSurfaceNormal(float progress)
    {
        // 枝は発生地点の面に沿わせる。子の途中で親と同じ進捗率を使うと、
        // 床から壁への切り替えを子ごとに繰り返してしまうため、固定した法線を使う。
        if (_isBranch)
        {
            return _inheritedSurfaceNormal;
        }

        if (!_enableWallGrowth)
        {
            return Vector3.up;
        }

        // 法線がゼロのままでは回転や外積が成立しないため、奥の壁向きの法線を代用する。
        Vector3 wallNormal = _wallNormal.sqrMagnitude < MinimumDirection ? Vector3.back : _wallNormal.normalized;
        float start = Mathf.Clamp01(_wallTransitionStart);
        float end = Mathf.Clamp(_wallTransitionEnd, start, 1f);
        // 開始と終了が同じ場合は補間区間がないため、直接切り替えてゼロ除算を避ける。
        float transition = end <= start ? (progress >= start ? 1f : 0f) : Mathf.InverseLerp(start, end, progress);
        // Slerpは方向を球面上で補間するため、法線を徐々に壁の方向へ回転できる。
        // SmoothStepを併用し、床と壁の切り替え付近で急な変化を抑える。
        float smoothProgress = Mathf.SmoothStep(0f, 1f, transition);
        return Vector3.Slerp(Vector3.up, wallNormal, smoothProgress).normalized;
    }

    // 接線に対して有効な基準軸を選ぶことで、断面の外積がゼロになるのを防ぐ。
    private Vector3 GetSectionReference(Vector3 direction, float progress)
    {
        Vector3 surfaceNormal = GetSurfaceNormal(progress);
        if (Mathf.Abs(Vector3.Dot(direction, surfaceNormal)) <= VerticalThreshold)
        {
            return surfaceNormal;
        }

        // 基準法線と接線が平行に近い場合は、接線と平行でない予備の軸を選ぶ。
        // この切り替えでは断面の向きが急変する可能性があるため、急な曲線は避ける。
        return Mathf.Abs(Vector3.Dot(direction, Vector3.right)) <= VerticalThreshold ? Vector3.right : Vector3.forward;
    }

    // 頂点数、UV、三角形の接続関係は成長中も変わらないため、最初に一度だけ用意する。
    private void InitializeMesh()
    {
        // 断面数は分割数 + 1。初期設定では61断面 x 12頂点 = 732頂点。
        int vertexCount = (_segments + 1) * _radialSegments;
        _vertices = new Vector3[vertexCount];
        _restVertices = new Vector3[vertexCount];
        _windDirections = new Vector3[_segments + 1];
        _sectionOffsets = new Vector3[_segments + 1];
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

            // 床から壁へ移る区間では基準法線も変化させ、断面と葉の向きを揃える。
            // 接線と法線が平行に近いときは、GetSectionReferenceで別の基準軸を選ぶ。
            Vector3 reference = GetSectionReference(direction, curveProgress);
            // 外積（Cross）は2つのベクトルに垂直な方向を求める。
            // sideは断面内の横軸、upは断面内の縦軸。どちらも進行方向に垂直になる。
            // この局所座標系により、曲線の進行方向に合わせて断面を傾けられる。
            Vector3 side = Vector3.Cross(reference, direction).normalized;
            Vector3 up = Vector3.Cross(direction, side).normalized;
            // 線形補間（Lerp）で根元から先端まで半径を小さくし、植物らしい形にする。
            // 成長率ではなく断面の進捗率を使うため、成長途中も先端が細くなる。
            float radius = Mathf.Lerp(_startRadius, _endRadius, segmentProgress);
            // 床と壁に共通する横方向を優先し、面から浮き上がる動きを抑える。
            Vector3 surface = GetSurfaceNormal(curveProgress);
            Vector3 wind = Vector3.ProjectOnPlane(Vector3.right, surface);
            if (wind.sqrMagnitude < MinimumDirection)
            {
                wind = Vector3.ProjectOnPlane(Vector3.forward, surface);
            }
            _windDirections[segment] = wind.normalized;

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
                _restVertices[index] = center + offset * radius;
            }
        }
    }

    // 周期の異なる波を混ぜ、規則的な振り子のように見えにくくする。
    private static float Wave(float time, float phase)
    {
        return Mathf.Lerp(Mathf.Sin(time + phase), Mathf.Sin(time * SecondaryFrequency + phase), SecondaryWeight);
    }

    private void UpdateSway(bool hasGrowthUpdate)
    {
        bool isBending = _swayRoot._enableSway && _swayRoot._vineSwayAmount > 0f && _swayRoot._vineSwaySpeed > 0f;
        bool isFluttering = _swayRoot._enableSway && _swayRoot._leafSwayAngle > 0f && _swayRoot._leafSwaySpeed > 0f;
        bool isSwaying = isBending || isFluttering;
        // OFFに切り替えた瞬間だけ元の姿勢に戻し、停止中の再計算を省く。
        if (!hasGrowthUpdate && !isSwaying && !_wasSwaying)
        {
            return;
        }
        _vineTime += Time.deltaTime * _swayRoot._vineSwaySpeed * FullTurn;
        _leafTime += Time.deltaTime * _swayRoot._leafSwaySpeed * FullTurn;
        if (hasGrowthUpdate || isBending || _wasBending)
        {
            if (isBending)
            {
                ApplyBend();
            }
            else
            {
                // 揺れが無効なら、生成したままの形を直接使えるようにする。
                System.Array.Clear(_sectionOffsets, 0, _sectionOffsets.Length);
                UploadMesh(_restVertices);
            }
            UpdateBranchPositions();
        }
        _wasBending = isBending;
        _wasSwaying = isSwaying;
        UpdateLeafAttachments();
    }

    private void ApplyBend()
    {
        // 短い枝ほど振れ幅を抑え、先端だけが大きく動きすぎるのを防ぐ。
        float amplitude = _swayRoot._vineSwayAmount * Mathf.Pow(BranchDamping, _branchDepth);
        for (int segment = 0; segment <= _segments; segment++)
        {
            float progress = (float)segment / _segments * _growthProgress;
            // 根元では重みが必ず0。先に行くほど波が遅れて届く。
            float weight = Mathf.SmoothStep(0f, 1f, progress);
            float displacement = amplitude * weight * Wave(_vineTime, _phase - progress * FullTurn);
            Vector3 offset = _windDirections[segment] * displacement;
            _sectionOffsets[segment] = offset;
            // 同じ断面の頂点をまとめて動かすと、ツタの太さを維持できる。
            int firstVertex = segment * _radialSegments;
            for (int radial = 0; radial < _radialSegments; radial++)
            {
                int vertexIndex = firstVertex + radial;
                _vertices[vertexIndex] = _restVertices[vertexIndex] + offset;
            }
        }
        UploadMesh(_vertices);
    }

    private void UpdateBranchPositions()
    {
        // 枝の根元は親の移動分だけ動かし、枝自身の揺れはその先から加える。
        for (int index = 0; index < _nextBranchIndex; index++)
        {
            VineGenerator branch = _branches[index];
            if (branch != null)
            {
                branch.transform.localPosition = branch._branchOrigin + SampleOffset(branch._attachmentProgress);
            }
        }
    }

    private void UploadMesh(Vector3[] vertices)
    {
        // 計算済みの頂点座標をMeshへ反映する。UVと三角形の配列は作り直さない。
        _generatedMesh.vertices = vertices;
        // 形状が変わると光の当たり方も変わるため、頂点法線を再計算する。
        _generatedMesh.RecalculateNormals();
        // 変形後のメッシュを囲む範囲を更新し、描画範囲の判定に使えるようにする。
        _generatedMesh.RecalculateBounds();
    }

    // 枝や葉は断面の間にも生えるため、前後の断面の移動量を補間する。
    private Vector3 SampleOffset(float progress)
    {
        float section = Mathf.Clamp01(progress / _growthProgress) * _segments;
        int lower = Mathf.Min(Mathf.FloorToInt(section), _segments - 1);
        return Vector3.Lerp(_sectionOffsets[lower], _sectionOffsets[lower + 1], section - lower);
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
