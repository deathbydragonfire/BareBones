using DicePoker.Unity;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DicePoker.Tests
{
    /// <summary>
    /// Checks the die prefab against its texture: for each value, turn the die to show it, find the mesh face that
    /// points up, and check its UVs land on the part of the texture printed with that number.
    /// </summary>
    public class DiePrefabTests
    {
        const string PrefabPath = "Assets/Prefabs/DicePokerDie.prefab";

        /// <summary>Where each number is printed in initialShadingGroup_Base_color.png, as UV boxes (uMin, uMax, vMin, vMax).</summary>
        static readonly Vector4[] PrintedFace =
        {
            new Vector4(0.4975f, 0.5333f, 0.9224f, 0.9582f), // 1
            new Vector4(0.5333f, 0.5690f, 0.9224f, 0.9582f), // 2
            new Vector4(0.6048f, 0.6405f, 0.9582f, 0.9941f), // 3
            new Vector4(0.6048f, 0.6405f, 0.8869f, 0.9224f), // 4
            new Vector4(0.6048f, 0.6405f, 0.9224f, 0.9582f), // 5
            new Vector4(0.5690f, 0.6048f, 0.9224f, 0.9582f), // 6
        };

        GameObject die;

        [SetUp]
        public void SetUp()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab, "Missing " + PrefabPath);
            die = Object.Instantiate(prefab);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(die);

        [Test]
        public void ModelIsCenteredOnTheRoot()
        {
            var renderer = die.GetComponentInChildren<MeshRenderer>();
            Assert.Less(Vector3.Distance(renderer.bounds.center, die.transform.position), 1e-3f,
                "The die mesh should be centered on the prefab root so it rotates in place.");
        }

        [Test]
        public void EachValueShowsThePrintedNumberFaceUp([Values(1, 2, 3, 4, 5, 6)] int value)
        {
            var view = die.GetComponent<DieView>();
            die.transform.rotation = view.RestRotation(value);
            Assert.AreEqual(value, view.TopValue());

            var filter = die.GetComponentInChildren<MeshFilter>();
            var mesh = filter.sharedMesh;
            var verts = mesh.vertices;
            var uvs = mesh.uv;
            var tris = mesh.triangles;
            var toWorld = filter.transform.localToWorldMatrix;

            float bestUp = float.NegativeInfinity;
            Vector2 topUv = default;
            for (int i = 0; i < tris.Length; i += 3)
            {
                Vector3 a = toWorld.MultiplyPoint3x4(verts[tris[i]]);
                Vector3 b = toWorld.MultiplyPoint3x4(verts[tris[i + 1]]);
                Vector3 c = toWorld.MultiplyPoint3x4(verts[tris[i + 2]]);
                // Unity's triangles wind clockwise seen from the front, so this cross product points outward.
                Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
                float up = Vector3.Dot(normal, Vector3.up);
                if (up > bestUp)
                {
                    bestUp = up;
                    topUv = (uvs[tris[i]] + uvs[tris[i + 1]] + uvs[tris[i + 2]]) / 3f;
                }
            }

            Assert.Greater(bestUp, 0.99f, "No face points straight up.");
            var box = PrintedFace[value - 1];
            bool inBox = topUv.x > box.x && topUv.x < box.y && topUv.y > box.z && topUv.y < box.w;
            Assert.IsTrue(inBox, $"Value {value}: the top face's UV {topUv} isn't on the printed {value}.");
        }
    }
}
