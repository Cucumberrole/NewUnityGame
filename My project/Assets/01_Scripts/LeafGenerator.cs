using UnityEngine;

// 葉っぱの形状を保持・描画するために必要なコンポーネントを自動追加する。
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class LeafGenerator : MonoBehaviour
{
    [Header("葉っぱの形状設定")]
    // 根元から先端までの長さ。
    [SerializeField, Min(0.01f)] private float _leafLength = 0.4f;

    // 葉っぱの最も広い部分の幅。
    [SerializeField, Min(0.01f)] private float _leafWidth = 0.2f;

    // 長さ方向の分割数。増やすほど輪郭が滑らかになる。
    [SerializeField, Range(2, 64)] private int _segments = 12;

    [Header("葉っぱの湾曲設定")]
    // 長さ方向に湾曲させ、平面ではなく立体的な形状にする。
    [SerializeField] private float _bendAmount = 0.08f;

    // 中央を盛り上げ、葉脈に沿った折れ曲がりを表現する。
    [SerializeField, Min(0f)] private float _ridgeHeight = 0.025f;

    // 各断面には左側・中央・右側の3頂点を配置する。
    private const int VerticesPerSection = 3;

    private MeshFilter _meshFilter;
    private Mesh _generatedMesh;

    private void Awake()
    {
        _meshFilter = GetComponent<MeshFilter>();
        GenerateLeaf();
    }

    private void GenerateLeaf()
    {
        // 根元と先端は各1頂点とし、その間だけ3頂点の断面を作る。
        // 同じ位置に頂点が重なり、面積がゼロの三角形になることを防ぐ。
        int vertexCount = (_segments - 1) * VerticesPerSection + 2;

        Vector3[] vertices = new Vector3[vertexCount];
        Vector2[] uv = new Vector2[vertexCount];

        // 根元を原点にすることで、将来の成長演出を根元から行える。
        vertices[0] = Vector3.zero;
        uv[0] = new Vector2(0.5f, 0f);

        for (int segment = 1; segment < _segments; segment++)
        {
            // 葉っぱの根元から先端までの位置を0～1に正規化する。
            float progress = (float)segment / _segments;

            // Sinは0からπまで変化させると、0→1→0になる。
            // この性質を利用して、中央が広く両端が細い輪郭を作る。
            float widthFactor = Mathf.Sin(progress * Mathf.PI);
            float halfWidth = _leafWidth * 0.5f * widthFactor;

            // Z軸を葉っぱが伸びる方向として使用する。
            float lengthPosition = _leafLength * progress;

            // 進捗率の2乗を使うことで、先端に近づくほど湾曲を強くする。
            float bend = progress * progress * _bendAmount;

            // 中央の盛り上がりも両端に近づくほど小さくする。
            float ridge = _ridgeHeight * widthFactor;

            int index = 1 + (segment - 1) * VerticesPerSection;

            // 左右の頂点より中央を高くすることで、葉っぱの立体感を表現する。
            vertices[index] = new Vector3(-halfWidth, bend, lengthPosition);
            vertices[index + 1] = new Vector3(0f, bend + ridge, lengthPosition);
            vertices[index + 2] = new Vector3(halfWidth, bend, lengthPosition);

            // 将来、葉脈などのテクスチャを貼れるようにUV座標も設定する。
            uv[index] = new Vector2(0f, progress);
            uv[index + 1] = new Vector2(0.5f, progress);
            uv[index + 2] = new Vector2(1f, progress);
        }

        int tipIndex = vertexCount - 1;

        vertices[tipIndex] = new Vector3(0f, _bendAmount, _leafLength);
        uv[tipIndex] = new Vector2(0.5f, 1f);

        int[] triangles = CreateTriangles(tipIndex);

        // 計算した頂点・面・UVをUnityのメッシュとして登録する。
        _generatedMesh = new Mesh();
        _generatedMesh.name = "GeneratedLeaf";
        _generatedMesh.vertices = vertices;
        _generatedMesh.triangles = triangles;
        _generatedMesh.uv = uv;

        // 形状に合った光の当たり方と描画範囲を計算する。
        _generatedMesh.RecalculateNormals();
        _generatedMesh.RecalculateBounds();

        _meshFilter.sharedMesh = _generatedMesh;
    }

    private int[] CreateTriangles(int tipIndex)
    {
        // 根元と先端にはそれぞれ2枚、断面間には4枚の三角形が必要になる。
        int triangleCount = 4 + (_segments - 2) * 4;
        int[] triangles = new int[triangleCount * 3];

        int triangleIndex = 0;

        // 根元の1頂点から最初の断面へ面を広げる。
        triangles[triangleIndex++] = 0;
        triangles[triangleIndex++] = 1;
        triangles[triangleIndex++] = 2;

        triangles[triangleIndex++] = 0;
        triangles[triangleIndex++] = 2;
        triangles[triangleIndex++] = 3;

        for (int segment = 0; segment < _segments - 2; segment++)
        {
            int current = 1 + segment * VerticesPerSection;
            int next = current + VerticesPerSection;

            // 左側と右側の四角形を、それぞれ2枚の三角形に分割する。
            for (int side = 0; side < VerticesPerSection - 1; side++)
            {
                triangles[triangleIndex++] = current + side;
                triangles[triangleIndex++] = next + side;
                triangles[triangleIndex++] = current + side + 1;

                triangles[triangleIndex++] = current + side + 1;
                triangles[triangleIndex++] = next + side;
                triangles[triangleIndex++] = next + side + 1;
            }
        }

        int lastSection = tipIndex - VerticesPerSection;

        // 最後の断面を先端の1頂点に接続し、尖った輪郭を作る。
        triangles[triangleIndex++] = lastSection;
        triangles[triangleIndex++] = tipIndex;
        triangles[triangleIndex++] = lastSection + 1;

        triangles[triangleIndex++] = lastSection + 1;
        triangles[triangleIndex++] = tipIndex;
        triangles[triangleIndex] = lastSection + 2;

        return triangles;
    }

    private void OnDestroy()
    {
        // 実行時に生成したMeshがメモリに残り続けることを防ぐ。
        if (_generatedMesh != null)
        {
            Destroy(_generatedMesh);
        }
    }
}