using UnityEngine;

// A paint shade for one building, so copies of the same model don't look identical.
// The building materials are shared, so the shade goes on through a property block,
// which isn't saved with the scene; this component re-applies it whenever it loads.
[ExecuteAlways]
[DisallowMultipleComponent]
public class BuildingTint : MonoBehaviour
{
    public Color tint = Color.white;

    static readonly int BaseColorFactor = Shader.PropertyToID("baseColorFactor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    void OnEnable() { Apply(); }
    void OnValidate() { Apply(); }

    public void Apply()
    {
        var block = new MaterialPropertyBlock();
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                if (m == null) continue;
                block.Clear();
                // multiply onto the material's own colour rather than replacing it
                if (m.HasProperty(BaseColorFactor)) block.SetColor(BaseColorFactor, m.GetColor(BaseColorFactor) * tint);
                if (m.HasProperty(ColorId)) block.SetColor(ColorId, m.GetColor(ColorId) * tint);
                r.SetPropertyBlock(block, i);
            }
        }
    }
}
