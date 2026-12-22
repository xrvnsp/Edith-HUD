using UnityEditor;
using UnityEngine;

// Store the pattern in the relaxed hand's coordinates so it bends with the skin.
sealed class WebGloveCoordinates : AssetPostprocessor
{
    const string Models = "Assets/Samples/XR Hands/1.5.0/HandVisualizer/Models/";

    void OnPostprocessModel(GameObject model)
    {
        if (assetPath != Models + "LeftHand.fbx" && assetPath != Models + "RightHand.fbx") return;
        var skin = model.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (skin == null) return;
        string prefix = assetPath.EndsWith("LeftHand.fbx") ? "L_" : "R_";
        var joints = model.GetComponentsInChildren<Transform>(true);
        Transform Bone(string name) => System.Array.Find(joints, t => t.name == prefix + name);
        var wrist = Bone("Wrist");
        var middle = Bone("MiddleProximal");
        var index = Bone("IndexProximal");
        var little = Bone("LittleProximal");
        if (!wrist || !middle || !index || !little) return;

        Vector3 y = (middle.position - wrist.position).normalized;
        Vector3 x = Vector3.ProjectOnPlane(index.position - little.position, y).normalized;
        var mesh = skin.sharedMesh;
        var coords = new Vector2[mesh.vertexCount];
        var vertices = mesh.vertices;
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 p = skin.transform.TransformPoint(vertices[i]) - wrist.position;
            coords[i] = new Vector2(Vector3.Dot(p, x), Vector3.Dot(p, y));
        }
        mesh.uv3 = coords;
    }
}
