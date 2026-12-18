using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(VineGenerator))]
public class VineSporeEmitter : MonoBehaviour
{
    [Header("胞子の設定")]
    [SerializeField] private ParticleSystem _particleSystem;
    [SerializeField, Range(0f, 60f)] private float _sporesPerSecond = 12f;
    [SerializeField, Min(0f)] private float _riseSpeed = 0.22f;
    [SerializeField, Min(0f)] private float _driftSpeed = 0.12f;
    [SerializeField, Min(0f)] private float _spawnHeight = 0.04f;

    private const int MaxParticlesPerFrame = 4;
    private const float MinRiseRatio = 0.5f;
    private sealed class VineSource
    {
        public MeshFilter Filter { get; }
        public MeshRenderer Renderer { get; }

        public VineSource(MeshFilter filter, MeshRenderer renderer)
        {
            Filter = filter;
            Renderer = renderer;
        }
    }

    private readonly List<VineSource> _sources = new List<VineSource>();
    private readonly List<VineSource> _visibleSources = new List<VineSource>();
    // 頂点取得のたびに配列を生成するとGCが増えるため、同じListを使い回す。
    private readonly List<Vector3> _vertices = new List<Vector3>();
    private float _emissionCredit;

    private void Start()
    {
        if (_particleSystem == null)
        {
            Debug.LogWarning("胞子用のParticle Systemを設定してください。", this);
            enabled = false;
            return;
        }

        CacheSources();
        ConfigureParticleSystem();
    }

    private void CacheSources()
    {
        // VineGeneratorのAwakeで分岐まで生成されるため、Startで取得すると一次・二次分岐も対象にできる。
        foreach (VineGenerator vine in GetComponentsInChildren<VineGenerator>(true))
        {
            MeshFilter filter = vine.GetComponent<MeshFilter>();
            MeshRenderer renderer = vine.GetComponent<MeshRenderer>();
            if (filter != null && renderer != null)
            {
                _sources.Add(new VineSource(filter, renderer));
            }
        }
    }

    private void ConfigureParticleSystem()
    {
        _particleSystem.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = _particleSystem.main;
        // 飛び立った胞子がツタの移動や回転に引っ張られないよう、ワールド座標でシミュレーションする。
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Shape;
        main.loop = true;
        main.playOnAwake = false;
        main.stopAction = ParticleSystemStopAction.None;
        ParticleSystem.ShapeModule shape = _particleSystem.shape;
        shape.enabled = false;
        // 発生位置と個数はコードで指定するため、通常の自動発生を無効にする。
        ParticleSystem.EmissionModule emission = _particleSystem.emission;
        emission.enabled = false;
        _particleSystem.Play(false);
        emission.enabled = false;
    }

    private void LateUpdate()
    {
        if (_particleSystem == null || !_particleSystem.gameObject.activeInHierarchy || _sporesPerSecond <= 0f)
        {
            _emissionCredit = 0f;
            return;
        }

        // VineGeneratorのUpdateで揺れた後の頂点を取得するため、LateUpdateで発生させる。
        // フレーム落ちの直後に大量発生するのを防ぎながら、秒間発生数を維持する。
        _emissionCredit = Mathf.Min(MaxParticlesPerFrame, _emissionCredit + Time.deltaTime * _sporesPerSecond);
        int count = Mathf.FloorToInt(_emissionCredit);
        if (count == 0)
        {
            return;
        }

        _emissionCredit -= count;
        CollectVisibleSources();
        if (_visibleSources.Count == 0)
        {
            // 未成長のツタには胞子を出さず、発生の待ち時間も溜め込まない。
            _emissionCredit = 0f;
            return;
        }

        // Particle Systemを再び有効にした場合も、手動発生を続けられるようにする。
        if (!_particleSystem.isPlaying)
        {
            _particleSystem.Play(false);
            ParticleSystem.EmissionModule emission = _particleSystem.emission;
            emission.enabled = false;
        }

        for (int index = 0; index < count; index++)
        {
            EmitSpore();
        }
    }

    private void CollectVisibleSources()
    {
        _visibleSources.Clear();
        foreach (VineSource source in _sources)
        {
            if (source.Filter == null || source.Renderer == null || !source.Renderer.enabled || !source.Renderer.gameObject.activeInHierarchy)
            {
                continue;
            }

            Mesh mesh = source.Filter.sharedMesh;
            // 未生成のメッシュやCPUから読み取れないメッシュを除外し、安全に頂点を取得する。
            if (mesh != null && mesh.isReadable && mesh.vertexCount > 0)
            {
                _visibleSources.Add(source);
            }
        }
    }

    private void EmitSpore()
    {
        // 主ツタだけに集中しないよう、成長済みの分岐も含めて発生元を選ぶ。
        VineSource source = _visibleSources[Random.Range(0, _visibleSources.Count)];
        source.Filter.sharedMesh.GetVertices(_vertices);
        if (_vertices.Count == 0)
        {
            return;
        }

        Vector3 localPosition = _vertices[Random.Range(0, _vertices.Count)];
        // メッシュの頂点はローカル座標なので、Particle Systemのワールド座標へ変換する。
        Vector3 worldPosition = source.Filter.transform.TransformPoint(localPosition) + Vector3.up * _spawnHeight;
        Vector3 velocity = new Vector3(Random.Range(-_driftSpeed, _driftSpeed), Random.Range(_riseSpeed * MinRiseRatio, _riseSpeed), Random.Range(-_driftSpeed, _driftSpeed));
        ParticleSystem.EmitParams emitParams = new ParticleSystem.EmitParams();
        // 位置と速度だけを上書きし、色・大きさ・寿命はInspectorから調整可能にする。
        emitParams.position = worldPosition;
        emitParams.velocity = velocity;
        _particleSystem.Emit(emitParams, 1);
    }
}
