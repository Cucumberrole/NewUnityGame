using System.Collections;
using System.Collections.Generic;
using UnityEngine;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public class PipePuzzleController : MonoBehaviour
{
    // 盤面サイズと成長段階の境界値を共通化し、判定とUIの表示がずれないようにする。
    private const int GridSize = 3;
    private const int MaxPlantGrowth = 100;
    private const int FirstGrowthThreshold = 30;
    private const int SecondGrowthThreshold = 60;
    private const int FinalGrowthThreshold = 90;
    private const int FirstPlantStageIndex = 1;
    private const int SecondPlantStageIndex = 2;
    private const int FinalPlantStageIndex = 3;
    private const int PlantStageCount = FinalPlantStageIndex + 1;
    private const float TileRotationAngle = 90f;
    private const int RotationDirectionCount = 4;
    private const float MinimumRotationDuration = 0.01f;
    private const float MinimumEffectDuration = 0.1f;
    private const float MinimumFlowSpeed = 0.05f;
    private const float MinimumFlowDuration = 0.0001f;
    private const float MinimumWaterHeadSize = 0.01f;
    private const float MinimumWaterLineWidth = 0.001f;
    private const int WaterLineRounding = 4;
    private const string TileNamePrefix = "Tile_R";
    private const string StraightPipePrefix = "Pipe_Straight";
    private const string HorizontalPipePrefix = "Pipe_Horizontal";
    private const string VerticalPipePrefix = "Pipe_Vertical";
    private const string LegacyVerticalPipePrefix = "Pipe_Vartical";

    // OnGUIの位置・大きさをまとめ、見た目の調整箇所を分かりやすくする。
    private const float GrowthBarX = 20f;
    private const float GrowthBarY = 48f;
    private const float GrowthBarWidth = 264f;
    private const float GrowthBarHeight = 28f;
    private const float GrowthBarBorder = 2f;
    private const int GrowthLabelFontSize = 18;
    private const float GrowthLabelY = 15f;
    private const float GrowthLabelWidth = 280f;
    private const float GrowthLabelHeight = 30f;
    private const int ClearLabelFontSize = 48;
    private const float ClearLabelHeight = 80f;

    [Header("カメラ設定")]
    // Raycastによる入力とカメラシェイクに同じカメラを使用する。
    [SerializeField] private Camera _mainCamera;

    [Header("回転設定")]
    [SerializeField] private float _rotationDuration = 0.25f;

    [Header("植物の成長設定")]
    [SerializeField, Min(1)] private int _growthPerRotation = 10;
    // 配列の番号を成長段階に対応させ、同時に複数のモデルが表示されないようにする。
    [SerializeField] private GameObject[] _plantStages = new GameObject[PlantStageCount];

    [Header("進捗バー点滅設定")]
    [Tooltip("成長度90%以上で点滅する速さ")]
    [SerializeField, Min(0f)] private float _blinkSpeed = 3f;

    [Tooltip("点滅時に最も暗くなる透明度")]
    [SerializeField, Range(0f, 1f)] private float _blinkMinAlpha = 0.3f;

    [Header("最大成長演出設定")]
    [Tooltip("カメラが揺れる時間")]
    [SerializeField, Min(0.1f)] private float _cameraShakeDuration = 1.2f;

    [Tooltip("カメラの揺れの強さ")]
    [SerializeField, Min(0f)] private float _cameraShakeStrength = 0.25f;

    [Tooltip("植物が巨大化する時間")]
    [SerializeField, Min(0.1f)] private float _plantScaleDuration = 3f;

    [Tooltip("植物の最終的な大きさ")]
    [SerializeField, Min(1f)] private float _plantScaleMultiplier = 2.5f;

    [Header("ツタの侵食演出設定")]
    // 部屋全体に侵食を広げられるよう、複数のツタをInspectorから登録する。
    [SerializeField] private VineGenerator[] _vineGenerators;

    [Header("通水演出設定")]
    [Tooltip("クリア判定が出たときに水を流すか")]
    [SerializeField] private bool _playFlowOnClear = true;

    [Tooltip("水が進む速さ（1秒あたりに進む距離。1タイル=1の想定）")]
    [SerializeField, Min(0.05f)] private float _waterFlowSpeed = 4f;

    [Tooltip("ゴール到達後に水を残す時間")]
    [SerializeField, Min(0f)] private float _waterFlowHold = 0.15f;

    [Tooltip("水流ラインの太さ")]
    [SerializeField, Min(0f)] private float _waterLineWidth = 0.12f;

    [Tooltip("水の先頭（水滴）の大きさ")]
    [SerializeField, Min(0f)] private float _waterHeadSize = 0.18f;

    [SerializeField] private Color _waterColor = new Color(0.25f, 0.8f, 1f, 1f);
    [SerializeField] private Color _waterEmissionColor = new Color(0.2f, 0.7f, 1f, 1f);
    [SerializeField, Min(0f)] private float _waterEmissionIntensity = 2f;

    [Tooltip("水が満ちたタイルを水色に寄せる強さ（0で色は変えない）")]
    [SerializeField, Range(0f, 1f)] private float _waterTint = 0.6f;

    // 回転や通水が重ならないように、操作できる状態かどうかを管理する。
    private bool _isRotating = false;
    private bool _isClear = false;
    private bool _isBoardReady = false;
    private bool _isFlowing = false;
    // 最大成長演出はゲーム中に一度だけ再生する。
    private bool _hasPlayedMaxGrowthEffect = false;

    // 回転数はクリア時の記録用、成長度は植物とUIの共通の判定値。
    private int _rotationCount = 0;
    private int _plantGrowth = 0;

    private float _blinkAlpha = 1f;
    private Vector3 _cameraInitialLocalPosition;
    private Vector3 _plantInitialLocalScale;

    private enum PipeType
    {
        Straight,
        Corner
    }

    // 各方向に異なるビットを割り当て、複数の開口を1つの値で管理する。
    [System.Flags]
    private enum Direction
    {
        None = 0,
        North = 1,
        East = 2,
        South = 4,
        West = 8
    }

    // 行・列でタイルとパイプの種類を対応付け、検索結果を再利用する。
    private readonly Transform[,] _tiles = new Transform[GridSize, GridSize];
    private readonly PipeType[,] _pipeTypes = new PipeType[GridSize, GridSize];

    // 通水中の繰り返し取得を避けるため、Rendererと元の色を保持する。
    private List<Renderer>[,] _tileRenderers;
    private List<Color>[,] _tileBaseColors;
    private MaterialPropertyBlock _propertyBlock;

    private GameObject _waterHead;
    private LineRenderer _waterLine;

    // 実行時に作成したマテリアルだけを保持し、シーン破棄時に解放する。
    private Material _waterHeadMaterial;
    private Material _waterLineMaterial;

    // シェーダーのプロパティ名をIDに変換し、更新ごとの文字列検索を避ける。
    private static readonly int _fillId = Shader.PropertyToID("_Fill");
    private static readonly int _baseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int _colorId = Shader.PropertyToID("_Color");
    private static readonly int _emissionColorId = Shader.PropertyToID("_EmissionColor");

    // 入力や演出に必要な参照を最初に取得し、毎フレームの検索を避ける。
    private void Start()
    {
        // 既存シーンとの互換性のため、Inspectorが未設定の場合だけMainCameraタグから取得する。
        if (_mainCamera == null)
        {
            _mainCamera = Camera.main;
        }

        // 揺れによる座標の累積を防ぐため、基準位置を記憶する。
        if (_mainCamera != null)
        {
            _cameraInitialLocalPosition = _mainCamera.transform.localPosition;
        }

        // 巨大化倍率を元のサイズに対して適用できるようにする。
        if (HasFinalPlant())
        {
            _plantInitialLocalScale = _plantStages[FinalPlantStageIndex].transform.localScale;
        }

        UpdatePlantVisual();

        _isBoardReady = LoadTiles();

        if (_isBoardReady)
        {
            CacheTileRenderers();
            CheckPuzzleClear();
        }
    }

    // シーン上の命名規則を利用し、開始時に一度だけ3×3のタイルを取得する。
    private bool LoadTiles()
    {
        for (int row = 0; row < GridSize; row++)
        {
            for (int column = 0; column < GridSize; column++)
            {
                string tileName = $"{TileNamePrefix}{row + 1}_C{column + 1}";
                Transform tile = transform.Find(tileName);

                if (tile == null)
                {
                    Debug.LogError($"{tileName} が見つかりません！");
                    return false;
                }

                _tiles[row, column] = tile;

                bool hasStraightPipe = false;
                bool hasHorizontalPipe = false;
                bool hasVerticalPipe = false;

                // 非表示の子も含めてパイプの形状を判定し、元のシーン構造を利用する。
                foreach (Transform child in tile.GetComponentsInChildren<Transform>(true))
                {
                    if (child == tile)
                    {
                        continue;
                    }

                    string childName = child.name.Trim();

                    if (childName.StartsWith(StraightPipePrefix))
                    {
                        hasStraightPipe = true;
                    }

                    if (childName.StartsWith(HorizontalPipePrefix))
                    {
                        hasHorizontalPipe = true;
                    }

                    // 既存シーンの綴り違いにも対応し、アセット名の変更を不要にする。
                    if (childName.StartsWith(VerticalPipePrefix) || childName.StartsWith(LegacyVerticalPipePrefix))
                    {
                        hasVerticalPipe = true;
                    }
                }

                if (hasHorizontalPipe && hasVerticalPipe && !hasStraightPipe)
                {
                    _pipeTypes[row, column] = PipeType.Corner;
                }
                else if (hasStraightPipe && !hasHorizontalPipe && !hasVerticalPipe)
                {
                    _pipeTypes[row, column] = PipeType.Straight;
                }
                else
                {
                    Debug.LogError($"{tileName} のパイプが不明です！");
                    return false;
                }
            }
        }

        Debug.Log("パズルの読み込み完了！");
        return true;
    }

    // Updateには毎フレーム必要な処理の呼び出しだけを残す。
    private void Update()
    {
        UpdateBlinkEffect();
        HandleTileInput();
    }

    // クリア後・回転中・通水中は入力を受け付けず、回転処理の重複を防ぐ。
    private void HandleTileInput()
    {
        if (!_isBoardReady || _isClear || _isRotating || _isFlowing || _mainCamera == null)
        {
            return;
        }

        if (!GetMouseClick(out Vector2 mousePosition))
        {
            return;
        }

        // マウスの画面座標をカメラから伸びる3D空間のRayに変換する。
        Ray ray = _mainCamera.ScreenPointToRay(mousePosition);

        if (Physics.Raycast(ray, out RaycastHit hit))
        {
            Transform clickedObject = hit.collider.transform;

            // パイプの子Colliderをクリックしても、盤面直下のタイルを回転させられるようにする。
            while (clickedObject != null && clickedObject.parent != transform)
            {
                clickedObject = clickedObject.parent;
            }

            if (clickedObject == null || !clickedObject.name.StartsWith(TileNamePrefix))
            {
                return;
            }

            StartCoroutine(RotateTile(clickedObject));
        }
    }

    // 最終成長段階ではSinで透明度を周期的に変え、危険度を伝える。
    private void UpdateBlinkEffect()
    {
        if (_plantGrowth >= FinalGrowthThreshold)
        {
            // Sinの-1〜1を0〜1に変換し、設定した最小透明度と1の間を補間する。
            float blinkValue = (Mathf.Sin(Time.time * _blinkSpeed) + 1f) / 2f;
            _blinkAlpha = Mathf.Lerp(_blinkMinAlpha, 1f, blinkValue);
        }
        else
        {
            _blinkAlpha = 1f;
        }
    }

    // コンパイル時の入力システム設定に合わせ、利用できるAPIだけを呼び出す。
    private bool GetMouseClick(out Vector2 mousePosition)
    {
#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
        {
            mousePosition = Mouse.current.position.ReadValue();
            return true;
        }
#elif ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetMouseButtonDown(0))
        {
            Vector3 position = Input.mousePosition;
            mousePosition = new Vector2(position.x, position.y);
            return true;
        }
#endif

        mousePosition = Vector2.zero;
        return false;
    }

    // コルーチンで複数フレームに分け、回転アニメーション中の再入力を防ぐ。
    private IEnumerator RotateTile(Transform tile)
    {
        _isRotating = true;

        ClearFlowVisual();

        // Y軸を90度回転させる目標姿勢を決め、Quaternionで滑らかに補間する。
        Quaternion startRotation = tile.localRotation;
        Quaternion targetRotation = Quaternion.Euler(tile.localEulerAngles + new Vector3(0f, TileRotationAngle, 0f));

        float elapsedTime = 0f;
        float duration = Mathf.Max(MinimumRotationDuration, _rotationDuration);

        while (elapsedTime < duration)
        {
            elapsedTime += Time.deltaTime;

            // 加速・減速を付けるため、経過時間の割合をSmoothStepで補間する。
            float progress = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsedTime / duration));

            tile.localRotation = Quaternion.Slerp(startRotation, targetRotation, progress);

            yield return null;
        }

        // 補間の誤差が残らないよう、終了時に正確な目標角度を代入する。
        tile.localRotation = targetRotation;
        _rotationCount++;

        Debug.Log($"{tile.name} 回転終了 累計：{_rotationCount}回");

        GrowPlant();
        CheckPuzzleClear();

        _isRotating = false;
    }

    // 回転回数に応じて成長度を増やし、最大値に達したときだけ侵食演出を開始する。
    private void GrowPlant()
    {
        // Clampで成長度を0〜100に制限し、バーの範囲を超えないようにする。
        _plantGrowth = Mathf.Clamp(_plantGrowth + _growthPerRotation, 0, MaxPlantGrowth);

        Debug.Log($"植物の成長度：{_plantGrowth}%");

        UpdatePlantVisual();

        if (_plantGrowth >= MaxPlantGrowth && !_hasPlayedMaxGrowthEffect)
        {
            // 演出開始前にフラグを立て、100%以降の回転による二重再生を防ぐ。
            _hasPlayedMaxGrowthEffect = true;
            PlayMaxGrowthEffect();
        }
    }

    // 最大成長時の複数の演出をまとめて呼び出し、各演出の実装を独立させる。
    private void PlayMaxGrowthEffect()
    {
        if (_mainCamera != null)
        {
            StartCoroutine(ShakeCamera());
        }

        if (HasFinalPlant())
        {
            StartCoroutine(EnlargePlant());
        }

        // カメラシェイクや巨大化の完了を待たず、同時にツタの侵食を開始する。
        PlayVineGrowth();
    }

    // 最終段階が未登録でも、カメラやツタの演出を実行できるようにする。
    private bool HasFinalPlant()
    {
        return _plantStages != null && _plantStages.Length > FinalPlantStageIndex && _plantStages[FinalPlantStageIndex] != null;
    }

    // メッシュの生成や成長の時間管理はVineGeneratorに任せる。
    private void PlayVineGrowth()
    {
        if (_vineGenerators == null)
        {
            return;
        }

        foreach (VineGenerator vineGenerator in _vineGenerators)
        {
            // 未登録の要素があっても、登録済みのツタの成長を妨げない。
            if (vineGenerator == null)
            {
                continue;
            }

            vineGenerator.PlayGrowth();
        }
    }

    // 最初のカメラ位置を基準に揺らし、終了時には元の位置へ戻す。
    private IEnumerator ShakeCamera()
    {
        if (_mainCamera == null)
        {
            yield break;
        }

        float elapsedTime = 0f;
        float duration = Mathf.Max(MinimumEffectDuration, _cameraShakeDuration);

        while (elapsedTime < duration)
        {
            elapsedTime += Time.deltaTime;

            float progress = Mathf.Clamp01(elapsedTime / duration);
            // 時間経過に応じて揺れ幅を小さくし、最後は静止するようにする。
            float strength = _cameraShakeStrength * (1f - progress);
            Vector2 shakeOffset = Random.insideUnitCircle * strength;

            // 毎回元の座標にオフセットを加えることで、カメラが徐々にずれるのを防ぐ。
            _mainCamera.transform.localPosition = _cameraInitialLocalPosition
                + new Vector3(shakeOffset.x, shakeOffset.y, 0f);

            yield return null;
        }

        _mainCamera.transform.localPosition = _cameraInitialLocalPosition;
    }

    // 元のスケールと目標スケールを補間し、植物を指定時間で巨大化させる。
    private IEnumerator EnlargePlant()
    {
        GameObject finalPlant = _plantStages[FinalPlantStageIndex];

        if (finalPlant == null)
        {
            yield break;
        }

        Vector3 startScale = _plantInitialLocalScale;
        Vector3 targetScale = _plantInitialLocalScale * _plantScaleMultiplier;

        float elapsedTime = 0f;
        float duration = Mathf.Max(MinimumEffectDuration, _plantScaleDuration);

        while (elapsedTime < duration)
        {
            elapsedTime += Time.deltaTime;

            float progress = Mathf.Clamp01(elapsedTime / duration);
            float smoothProgress = Mathf.SmoothStep(0f, 1f, progress);

            finalPlant.transform.localScale = Vector3.Lerp(startScale, targetScale, smoothProgress);

            yield return null;
        }

        finalPlant.transform.localScale = targetScale;
    }

    // 各段階のモデルを作り直さず、対象のGameObjectだけを有効にして切り替える。
    private void UpdatePlantVisual()
    {
        if (_plantStages == null || _plantStages.Length == 0)
        {
            return;
        }

        int stage = 0;

        if (_plantGrowth >= FinalGrowthThreshold)
        {
            stage = FinalPlantStageIndex;
        }
        else if (_plantGrowth >= SecondGrowthThreshold)
        {
            stage = SecondPlantStageIndex;
        }
        else if (_plantGrowth >= FirstGrowthThreshold)
        {
            stage = FirstPlantStageIndex;
        }

        for (int i = 0; i < _plantStages.Length; i++)
        {
            if (_plantStages[i] != null)
            {
                _plantStages[i].SetActive(i == stage);
            }
        }

        Debug.Log($"植物の成長段階：Stage{stage}");
    }

    // タイルのY軸回転から現在の向きを求め、パイプの開口方向をビットフラグで表す。
    private Direction GetOpenDirections(int row, int column)
    {
        // 一周で4方向に戻るため、回転回数の余りで向きを判定する。
        int rotation = Mathf.RoundToInt(_tiles[row, column].localEulerAngles.y / TileRotationAngle) % RotationDirectionCount;

        if (_pipeTypes[row, column] == PipeType.Straight)
        {
            return rotation % 2 == 0
                ? Direction.East | Direction.West
                : Direction.North | Direction.South;
        }

        switch (rotation)
        {
            case 0: return Direction.North | Direction.East;
            case 1: return Direction.East | Direction.South;
            case 2: return Direction.South | Direction.West;
            case 3: return Direction.West | Direction.North;
        }

        return Direction.None;
    }

    // ビットANDで必要な方向のフラグが含まれているか調べる。
    private bool HasOpening(Direction openings, Direction direction)
    {
        return (openings & direction) != Direction.None;
    }

    // 隣接タイルの向かい合う開口を調べるため、反対方向を返す。
    private Direction GetOpposite(Direction direction)
    {
        switch (direction)
        {
            case Direction.North: return Direction.South;
            case Direction.East: return Direction.West;
            case Direction.South: return Direction.North;
            case Direction.West: return Direction.East;
        }

        return Direction.None;
    }

    // 経路探索とクリア演出を分離し、通水演出の有無をInspectorで変更できるようにする。
    private void CheckPuzzleClear()
    {
        if (!_isBoardReady || _isClear || _isFlowing)
        {
            return;
        }

        if (!TryGetFlowPath(out List<Vector2Int> path))
        {
            ClearFlowVisual();
            return;
        }

        if (_playFlowOnClear)
        {
            StartCoroutine(PlayWaterFlow(path));
        }
        else
        {
            PuzzleClear();
        }
    }

    /// <summary>
    /// スタート(0,0)の西口からゴール(2,2)の南口までの経路を幅優先探索で求める。
    /// </summary>
    private bool TryGetFlowPath(out List<Vector2Int> path)
    {
        path = null;

        if (!_isBoardReady)
        {
            return false;
        }

        // 探索中に回転角を繰り返し調べずに済むよう、全タイルの開口方向を記憶する。
        Direction[,] openings = new Direction[GridSize, GridSize];

        for (int row = 0; row < GridSize; row++)
        {
            for (int column = 0; column < GridSize; column++)
            {
                openings[row, column] = GetOpenDirections(row, column);
            }
        }

        // 入口が西を向いていなければ、盤面内がつながっていても水は入れない。
        if (!HasOpening(openings[0, 0], Direction.West))
        {
            return false;
        }

        // 訪問済みのマスで循環を防ぎ、親配列で入口までの経路を復元する。
        bool[,] visited = new bool[GridSize, GridSize];
        Vector2Int[,] parents = new Vector2Int[GridSize, GridSize];

        for (int row = 0; row < GridSize; row++)
        {
            for (int column = 0; column < GridSize; column++)
            {
                parents[row, column] = new Vector2Int(-1, -1);
            }
        }

        // FIFOのQueueを使う幅優先探索（BFS）で、入口から近いマスを順に調べる。
        Queue<Vector2Int> queue = new Queue<Vector2Int>();

        queue.Enqueue(new Vector2Int(0, 0));
        visited[0, 0] = true;

        Direction[] directions =
        {
            Direction.North,
            Direction.East,
            Direction.South,
            Direction.West
        };

        // North、East、South、Westの順に対応する行・列の移動量。
        int[] rowOffsets = { -1, 0, 1, 0 };
        int[] columnOffsets = { 0, 1, 0, -1 };

        while (queue.Count > 0)
        {
            Vector2Int current = queue.Dequeue();

            // Vector2Intのxを列、yを行として扱い、配列の行・列の順序と区別する。
            int row = current.y;
            int column = current.x;

            // 右下に到達しても、南向きの出口がなければクリアにならない。
            if (row == GridSize - 1 &&
                column == GridSize - 1 &&
                HasOpening(openings[row, column], Direction.South))
            {
                path = BuildPathFromParents(parents, current);
                return true;
            }

            for (int i = 0; i < directions.Length; i++)
            {
                int nextRow = row + rowOffsets[i];
                int nextColumn = column + columnOffsets[i];

                if (nextRow < 0 || nextRow >= GridSize ||
                    nextColumn < 0 || nextColumn >= GridSize)
                {
                    continue;
                }

                if (visited[nextRow, nextColumn])
                {
                    continue;
                }

                // 現在のマスと隣のマスの開口が向かい合う場合だけ移動できる。
                if (!HasOpening(openings[row, column], directions[i]))
                {
                    continue;
                }

                if (!HasOpening(openings[nextRow, nextColumn], GetOpposite(directions[i])))
                {
                    continue;
                }

                // キューに入れた時点で訪問済みにし、同じマスの重複登録を防ぐ。
                visited[nextRow, nextColumn] = true;
                parents[nextRow, nextColumn] = new Vector2Int(column, row);

                queue.Enqueue(new Vector2Int(nextColumn, nextRow));
            }
        }

        return false;
    }

    // ゴールから親を逆にたどり、最後にReverseして入口から出口の順番に直す。
    private List<Vector2Int> BuildPathFromParents(Vector2Int[,] parents, Vector2Int goal)
    {
        List<Vector2Int> path = new List<Vector2Int>();

        Vector2Int currentCell = goal;
        path.Add(currentCell);

        // 万一親配列が不正でも、無限ループにならないよう上限を設ける。
        int remainingSteps = GridSize * GridSize + 1;

        while ((currentCell.x != 0 || currentCell.y != 0) && remainingSteps-- > 0)
        {
            Vector2Int parent = parents[currentCell.y, currentCell.x];

            if (parent.x < 0 || parent.y < 0)
            {
                break;
            }

            path.Add(parent);
            currentCell = parent;
        }

        path.Reverse();

        return path;
    }

    // 見つかった経路に沿って水滴とLineRendererを動かし、各タイルの色も更新する。
    private IEnumerator PlayWaterFlow(List<Vector2Int> path)
    {
        if (path == null || path.Count < 2)
        {
            PuzzleClear();
            yield break;
        }

        _isFlowing = true;

        ClearTileFill();
        EnsureFlowObjects();

        int pointCount = path.Count;
        Vector3[] points = new Vector3[pointCount];

        for (int i = 0; i < pointCount; i++)
        {
            Transform tile = GetTile(path[i]);

            // 水の表示は盤面の子なので、ワールド座標を盤面基準のローカル座標へ変換する。
            points[i] = tile != null
                ? transform.InverseTransformPoint(tile.position)
                : Vector3.zero;
        }

        _waterHead.SetActive(true);
        _waterHead.transform.localPosition = points[0];

        _waterLine.enabled = true;
        _waterLine.positionCount = 1;
        _waterLine.SetPosition(0, points[0]);

        SetTileFill(path[0], 1f);

        float speed = Mathf.Max(MinimumFlowSpeed, _waterFlowSpeed);

        for (int i = 1; i < pointCount; i++)
        {
            Vector3 startPoint = points[i - 1];
            Vector3 endPoint = points[i];

            float distance = Vector3.Distance(startPoint, endPoint);
            // 距離÷速さで区間の移動時間を計算し、タイル間隔が違っても速度を保つ。
            float duration = Mathf.Max(MinimumFlowDuration, distance / speed);
            float elapsedTime = 0f;

            while (elapsedTime < duration)
            {
                elapsedTime += Time.deltaTime;

                float progress = Mathf.Clamp01(elapsedTime / duration);

                Vector3 headPosition = Vector3.Lerp(startPoint, endPoint, progress);

                _waterHead.transform.localPosition = headPosition;

                // 通過済みの点を残しながら先端だけを動かし、水が伸びるように見せる。
                _waterLine.positionCount = i + 1;
                _waterLine.SetPosition(i, headPosition);

                SetTileFill(path[i], progress);

                yield return null;
            }

            SetTileFill(path[i], 1f);
            _waterLine.SetPosition(i, endPoint);
        }

        _waterHead.SetActive(false);

        if (_waterFlowHold > 0f)
        {
            yield return new WaitForSeconds(_waterFlowHold);
        }

        _isFlowing = false;

        PuzzleClear();
    }

    // クリア状態を保存し、入力処理とCLEAR表示で同じ状態を参照する。
    private void PuzzleClear()
    {
        _isClear = true;

        Debug.Log($"CLEAR！クリアまでの回転数：{_rotationCount}回");
    }

    // 経路座標を配列の範囲内に制限し、不正な参照を防ぐ。
    private Transform GetTile(Vector2Int cell)
    {
        if (cell.x < 0 || cell.x >= GridSize ||
            cell.y < 0 || cell.y >= GridSize)
        {
            return null;
        }

        return _tiles[cell.y, cell.x];
    }

    // 通水中にGetComponentsInChildrenやマテリアルの色取得を繰り返さないよう、開始時にキャッシュする。
    private void CacheTileRenderers()
    {
        _tileRenderers = new List<Renderer>[GridSize, GridSize];
        _tileBaseColors = new List<Color>[GridSize, GridSize];

        _propertyBlock = new MaterialPropertyBlock();

        for (int row = 0; row < GridSize; row++)
        {
            for (int column = 0; column < GridSize; column++)
            {
                List<Renderer> renderers = new List<Renderer>();
                List<Color> colors = new List<Color>();

                Transform tile = _tiles[row, column];

                if (tile != null)
                {
                    foreach (Renderer renderer in tile.GetComponentsInChildren<Renderer>(true))
                    {
                        if (renderer == null)
                        {
                            continue;
                        }

                        renderers.Add(renderer);
                        colors.Add(GetMaterialColor(renderer));
                    }
                }

                _tileRenderers[row, column] = renderers;
                _tileBaseColors[row, column] = colors;
            }
        }
    }

    // URPと従来のシェーダーで色プロパティ名が異なるため、存在する方を参照する。
    private static Color GetMaterialColor(Renderer renderer)
    {
        Material material = renderer.sharedMaterial;

        if (material == null)
        {
            return Color.white;
        }

        if (material.HasProperty(_baseColorId))
        {
            return material.GetColor(_baseColorId);
        }

        if (material.HasProperty(_colorId))
        {
            return material.GetColor(_colorId);
        }

        return Color.white;
    }

    // 通水オブジェクトを必要になったときだけ生成し、以降は再利用する。
    private void EnsureFlowObjects()
    {
        if (_propertyBlock == null)
        {
            _propertyBlock = new MaterialPropertyBlock();
        }

        if (_waterHead == null)
        {
            _waterHead = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _waterHead.name = "WaterHead";

            _waterHead.transform.SetParent(transform, false);
            _waterHead.transform.localScale = Vector3.one * Mathf.Max(MinimumWaterHeadSize, _waterHeadSize);

            Collider collider = _waterHead.GetComponent<Collider>();

            if (collider != null)
            {
                // Destroyはフレーム終了時に処理されるため、先に無効化してRaycastを遮らないようにする。
                collider.enabled = false;
                Destroy(collider);
            }

            _waterHeadMaterial = CreateFlowMaterial(_waterColor);

            Renderer headRenderer = _waterHead.GetComponent<Renderer>();

            if (headRenderer != null && _waterHeadMaterial != null)
            {
                headRenderer.sharedMaterial = _waterHeadMaterial;
            }

            _waterHead.SetActive(false);
        }

        if (_waterLine == null)
        {
            GameObject lineObject = new GameObject("WaterLine");

            lineObject.transform.SetParent(transform, false);

            _waterLine = lineObject.AddComponent<LineRenderer>();
            _waterLine.useWorldSpace = false;
            _waterLine.widthMultiplier = Mathf.Max(MinimumWaterLineWidth, _waterLineWidth);
            _waterLine.numCapVertices = WaterLineRounding;
            _waterLine.numCornerVertices = WaterLineRounding;
            _waterLine.alignment = LineAlignment.View;
            _waterLine.textureMode = LineTextureMode.Stretch;
            _waterLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _waterLine.receiveShadows = false;
            _waterLine.startColor = _waterColor;
            _waterLine.endColor = new Color(_waterColor.r, _waterColor.g, _waterColor.b, 0f);
            _waterLine.positionCount = 0;
            _waterLine.enabled = false;

            _waterLineMaterial = CreateFlowMaterial(_waterColor);

            if (_waterLineMaterial != null)
            {
                _waterLine.sharedMaterial = _waterLineMaterial;
            }
        }
    }

    // 水の色が照明に左右されにくいUnlitシェーダーを優先し、環境に応じて代替を探す。
    private static Material CreateFlowMaterial(Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");

        if (shader == null)
        {
            shader = Shader.Find("Sprites/Default");
        }

        if (shader == null)
        {
            shader = Shader.Find("Unlit/Color");
        }

        if (shader == null)
        {
            return null;
        }

        Material material = new Material(shader);
        material.name = "RuntimeWaterFlow";

        if (material.HasProperty(_baseColorId))
        {
            material.SetColor(_baseColorId, color);
        }

        if (material.HasProperty(_colorId))
        {
            material.SetColor(_colorId, color);
        }

        return material;
    }

    // MaterialPropertyBlockでタイルごとの水量・色を変え、共有マテリアル自体は変更しない。
    private void SetTileFill(Vector2Int cell, float fill)
    {
        if (cell.x < 0 || cell.x >= GridSize ||
            cell.y < 0 || cell.y >= GridSize)
        {
            return;
        }

        if (_tileRenderers == null || _propertyBlock == null)
        {
            return;
        }

        List<Renderer> renderers = _tileRenderers[cell.y, cell.x];
        List<Color> baseColors = _tileBaseColors[cell.y, cell.x];

        if (renderers == null || baseColors == null)
        {
            return;
        }

        float progress = Mathf.Clamp01(fill);

        for (int i = 0; i < renderers.Count; i++)
        {
            Renderer renderer = renderers[i];

            if (renderer == null)
            {
                continue;
            }

            // 水量と色の変化の強さを掛け合わせ、元の色から水色へ補間する。
            Color tintedColor = Color.Lerp(baseColors[i], _waterColor, progress * _waterTint);

            // 別のRendererに前回の設定が混ざらないよう、再利用するブロックを初期化する。
            _propertyBlock.Clear();

            _propertyBlock.SetFloat(_fillId, progress);
            _propertyBlock.SetColor(_baseColorId, tintedColor);
            _propertyBlock.SetColor(_colorId, tintedColor);
            _propertyBlock.SetColor(_emissionColorId, _waterEmissionColor * (_waterEmissionIntensity * progress));

            renderer.SetPropertyBlock(_propertyBlock);
        }
    }

    // 接続が変わったときに、前回の通水による色や水量を残さないようにする。
    private void ClearTileFill()
    {
        for (int row = 0; row < GridSize; row++)
        {
            for (int column = 0; column < GridSize; column++)
            {
                SetTileFill(new Vector2Int(column, row), 0f);
            }
        }
    }

    // 通水表示を非表示にして、次回の通水で同じオブジェクトを利用できるようにする。
    private void ClearFlowVisual()
    {
        ClearTileFill();

        if (_waterLine != null)
        {
            _waterLine.positionCount = 0;
            _waterLine.enabled = false;
        }

        if (_waterHead != null)
        {
            _waterHead.SetActive(false);
        }
    }

    // OnGUIでは同一フレーム内にも複数回呼ばれるため、描画とゲームの状態更新を分離する。
    private void OnGUI()
    {
        DrawGrowthBar();

        if (_isClear)
        {
            DrawClearLabel();
        }
    }

    private void DrawGrowthBar()
    {
        GUIStyle labelStyle = new GUIStyle(GUI.skin.label);
        labelStyle.fontSize = GrowthLabelFontSize;
        labelStyle.normal.textColor = Color.white;
        GUI.Label(new Rect(GrowthBarX, GrowthLabelY, GrowthLabelWidth, GrowthLabelHeight), "植物の成長度", labelStyle);

        // GUI.colorは後続の描画にも影響するため、描画前の値を保存する。
        Color originalColor = GUI.color;
        float innerX = GrowthBarX + GrowthBarBorder;
        float innerY = GrowthBarY + GrowthBarBorder;
        float innerWidth = GrowthBarWidth - GrowthBarBorder * 2f;
        float innerHeight = GrowthBarHeight - GrowthBarBorder * 2f;

        GUI.color = new Color(0.6f, 0.7f, 0.7f, 1f);
        GUI.DrawTexture(new Rect(GrowthBarX, GrowthBarY, GrowthBarWidth, GrowthBarHeight), Texture2D.whiteTexture);
        GUI.color = new Color(0.08f, 0.1f, 0.1f, 1f);
        GUI.DrawTexture(new Rect(innerX, innerY, innerWidth, innerHeight), Texture2D.whiteTexture);

        // 成長度を0〜1に正規化し、バーの最大幅に対する表示幅を求める。
        float progress = Mathf.Clamp01((float)_plantGrowth / MaxPlantGrowth);
        Color barColor = GetGrowthBarColor();
        barColor.a = _blinkAlpha;
        GUI.color = barColor;
        GUI.DrawTexture(new Rect(innerX, innerY, innerWidth * progress, innerHeight), Texture2D.whiteTexture);
        GUI.color = originalColor;
    }

    // 植物の表示段階と同じ境界値を使い、危険度が色でも伝わるようにする。
    private Color GetGrowthBarColor()
    {
        if (_plantGrowth >= FinalGrowthThreshold)
        {
            return new Color(1f, 0.1f, 0.1f, 1f);
        }

        if (_plantGrowth >= SecondGrowthThreshold)
        {
            return new Color(1f, 0.45f, 0.05f, 1f);
        }

        if (_plantGrowth >= FirstGrowthThreshold)
        {
            return new Color(1f, 0.9f, 0.1f, 1f);
        }

        return new Color(0.2f, 1f, 0.55f, 1f);
    }

    // 画面サイズに応じて中央に表示し、解像度が変わっても位置を維持する。
    private void DrawClearLabel()
    {
        GUIStyle clearStyle = new GUIStyle(GUI.skin.label);
        clearStyle.fontSize = ClearLabelFontSize;
        clearStyle.fontStyle = FontStyle.Bold;
        clearStyle.alignment = TextAnchor.MiddleCenter;
        clearStyle.normal.textColor = Color.green;
        GUI.Label(new Rect(0f, (Screen.height - ClearLabelHeight) / 2f, Screen.width, ClearLabelHeight), "CLEAR!", clearStyle);
    }

    // new Materialで生成したリソースは、シーン終了時に明示的に破棄する。
    private void OnDestroy()
    {
        if (_waterHeadMaterial != null)
        {
            Destroy(_waterHeadMaterial);
        }

        if (_waterLineMaterial != null)
        {
            Destroy(_waterLineMaterial);
        }
    }
}
