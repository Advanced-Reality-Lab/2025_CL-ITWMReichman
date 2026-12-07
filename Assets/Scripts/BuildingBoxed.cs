using UnityEngine;

// Marks a building that is drawn as a painted box (see Tools/Euro Blocks/Bake Building Boxes).
// Remembers which original parts were hidden so Restore can bring them back exactly.
[DisallowMultipleComponent]
public class BuildingBoxed : MonoBehaviour
{
    public GameObject box;
    public GameObject[] hidden;
    public LODGroup lodGroup;
    // Buildings kept as real meshes: the parts whose mesh was swapped for a roof-trimmed copy.
    public MeshFilter[] trimmedFilters;
    public Mesh[] originalMeshes;
}
