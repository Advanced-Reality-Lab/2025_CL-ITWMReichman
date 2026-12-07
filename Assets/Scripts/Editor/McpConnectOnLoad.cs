using UnityEditor;
using UnityEngine;

// Connects the MCP for Unity bridge after each script reload and turns on its own auto-start,
// so Claude can reach the editor without clicking Start Session. Safe to delete.
[InitializeOnLoad]
static class McpConnectOnLoad
{
    static McpConnectOnLoad()
    {
        EditorApplication.delayCall += () =>
        {
            EditorPrefs.SetBool("MCPForUnity.AutoStartOnLoad", true);
            var locator = System.Type.GetType("MCPForUnity.Editor.Services.MCPServiceLocator, MCPForUnity.Editor");
            if (locator == null)
                foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
                    if ((locator = asm.GetType("MCPForUnity.Editor.Services.MCPServiceLocator")) != null) break;
            var bridge = locator == null ? null : locator.GetProperty("Bridge").GetValue(null);
            if (bridge == null) { Debug.LogWarning("[McpConnectOnLoad] MCP for Unity not found"); return; }
            bridge.GetType().GetMethod("StartAsync").Invoke(bridge, null);
            Debug.Log("[McpConnectOnLoad] starting MCP session");
        };
    }
}
