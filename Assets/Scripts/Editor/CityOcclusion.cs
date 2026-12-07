using UnityEditor;
using UnityEngine;

// Marks the city for an occlusion bake. The bake itself stays a manual step:
// the four photo buildings are still about a million triangles each, and
// computing occlusion on that set is larger than the win from the 32 m cull.
public static class CityOcclusion
{
    [MenuItem("Tools/Euro Blocks/Mark Occlusion Static")]
    public static void Mark()
    {
        int buildings = 0, occludees = 0;
        var renderers = Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r == null) continue;
            if (r.GetComponentInParent<CityWalker>() != null) continue;
            if (r.GetComponentInParent<Terrain>() != null) continue;

            var go = r.gameObject;
            var flags = GameObjectUtility.GetStaticEditorFlags(go);
            var size = r.bounds.size;
            bool shell = size.y > 6f && (size.x > 5f || size.z > 5f)
                && go.name.IndexOf("Playground", System.StringComparison.Ordinal) < 0
                && go.name.IndexOf("Palm", System.StringComparison.Ordinal) < 0
                && go.name.IndexOf("Tree", System.StringComparison.Ordinal) < 0;
            flags |= shell
                ? StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic
                : StaticEditorFlags.OccludeeStatic;
            GameObjectUtility.SetStaticEditorFlags(go, flags);
            if (shell) buildings++;
            else occludees++;
        }

        Debug.Log("Occlusion static: " + buildings + " building shells, " + occludees
            + " occludees. Bake from Window > Rendering > Occlusion Culling after the building meshes are simplified.");
    }
}
