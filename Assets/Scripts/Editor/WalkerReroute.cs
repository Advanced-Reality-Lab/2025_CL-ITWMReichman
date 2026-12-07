using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Tools/Euro Blocks/Reroute Walkers Around Buildings
// Walking loops were laid out before the empty lots were filled and the buildings were boxed, so some
// loops cut through buildings. This replaces every stretch of a loop that passes through a building with
// the shortest way around it (A* on a 0.5 m grid, then straightened). Only CityWalker loops change;
// people sitting or standing (CityPerson) are left alone. People walking together share one detour.
// The previous paths are written to _backup_<date>/walker_paths.json first; Restore puts them back.
public static class WalkerReroute
{
    const int Layer = 31;          // temporary colliders for the building walls live on this layer
    const float Cell = 0.5f;       // grid step for the detours
    const float BodyRadius = 0.35f;
    const float Window = 90f;      // how far a detour may wander from the blocked stretch
    const float Hug = 0.6f;        // extra cost per metre away from the original stretch
    static readonly string BackupPath = "_backup_2026-12-07/walker_paths_v2.json";

    [System.Serializable] class Entry { public string id; public Vector3[] path; }
    [System.Serializable] class Backup { public List<Entry> walkers = new List<Entry>(); }

    // Hierarchy path with the sibling index at every level (many pedestrians share a name and parent).
    static string Id(Transform t)
    {
        var s = t.name + "#" + t.GetSiblingIndex();
        while (t.parent != null) { t = t.parent; s = t.name + "#" + t.GetSiblingIndex() + "/" + s; }
        return s;
    }

    [MenuItem("Tools/Euro Blocks/Reroute Walkers Around Buildings")]
    public static void RerouteMenu() { Debug.Log(Reroute()); }

    [MenuItem("Tools/Euro Blocks/Restore Walker Paths")]
    public static void RestoreMenu() { Debug.Log(Restore()); }

    public static string Restore()
    {
        if (!File.Exists(BackupPath)) return "WalkerReroute: no backup at " + BackupPath;
        var b = JsonUtility.FromJson<Backup>(File.ReadAllText(BackupPath));
        var map = b.walkers.ToDictionary(e => e.id, e => e.path);
        int n = 0;
        foreach (var w in Object.FindObjectsOfType<CityWalker>(true))
        {
            Vector3[] p;
            if (!map.TryGetValue(Id(w.transform), out p)) continue;
            Undo.RecordObject(w, "Restore walker paths");
            w.path = p; PrefabUtility.RecordPrefabInstancePropertyModifications(w); n++;
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkAllScenesDirty();
        return "WalkerReroute: restored " + n + " walker paths";
    }

    // ---------- obstacles ----------

    static List<Renderer> BuildingRenderers()
    {
        var list = new List<Renderer>();
        foreach (var bb in Object.FindObjectsOfType<BuildingBoxed>())
        {
            if (bb.box != null && bb.box.activeInHierarchy)
                list.AddRange(bb.box.GetComponentsInChildren<MeshRenderer>());
            if (bb.trimmedFilters != null)
                foreach (var f in bb.trimmedFilters)
                    if (f != null && f.gameObject.activeInHierarchy) { var r = f.GetComponent<MeshRenderer>(); if (r != null && r.enabled) list.Add(r); }
        }
        var el = GameObject.Find("EmptyLotBuildings");
        if (el != null) list.AddRange(el.GetComponentsInChildren<MeshRenderer>());
        // Only things big enough to be a building or a wall of one.
        return list.Distinct().Where(r => r.enabled && r.bounds.size.y > 2.5f && r.bounds.size.x * r.bounds.size.z > 3f).ToList();
    }

    static List<GameObject> MakeColliders(List<Renderer> rs, Dictionary<Collider, int> owner)
    {
        var made = new List<GameObject>();
        int id = 0;
        foreach (var r in rs)
        {
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            var go = new GameObject("_walkerRerouteCollider") { hideFlags = HideFlags.HideAndDontSave, layer = Layer };
            go.transform.SetParent(r.transform, false);
            Collider c;
            bool isBox = r.GetComponentInParent<BuildingBoxed>() != null && r.GetComponentInParent<BuildingBoxed>().box != null
                         && r.transform.IsChildOf(r.GetComponentInParent<BuildingBoxed>().box.transform);
            if (isBox) { var bc = go.AddComponent<BoxCollider>(); bc.center = mf.sharedMesh.bounds.center; bc.size = mf.sharedMesh.bounds.size; c = bc; }
            else { var mc = go.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; c = mc; }
            owner[c] = id++;
            made.Add(go);
        }
        Physics.SyncTransforms();
        return made;
    }

    // A point is blocked if a body there would touch a wall, or if walls surround it on all four sides
    // (inside a roofless building's shell or a box).
    static bool Blocked(Vector3 p, float radius, Dictionary<Collider, int> owner)
    {
        int mask = 1 << Layer;
        var a = p + Vector3.up * (0.3f + radius);
        var b = p + Vector3.up * Mathf.Max(0.3f + radius, 1.7f - radius);
        if (Physics.CheckCapsule(a, b, radius, mask, QueryTriggerInteraction.Collide)) return true;
        var o = p + Vector3.up * 1.0f;
        int first = -1;
        var dirs = new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right };
        foreach (var d in dirs)
        {
            RaycastHit h;
            if (!Physics.Raycast(o, d, out h, 60f, mask, QueryTriggerInteraction.Collide)) return false;
            int who; owner.TryGetValue(h.collider, out who);
            if (first < 0) first = who; else if (who != first) return false;
        }
        return true;
    }

    // ---------- path search ----------

    // Distance (seen from above) from q to the polyline.
    static float DistTo(List<Vector3> line, Vector3 q)
    {
        float best = float.MaxValue;
        var p = new Vector2(q.x, q.z);
        for (int i = 0; i + 1 < line.Count; i++)
        {
            var a = new Vector2(line[i].x, line[i].z); var b = new Vector2(line[i + 1].x, line[i + 1].z);
            var ab = b - a; float t = ab.sqrMagnitude < 1e-6f ? 0 : Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            best = Mathf.Min(best, Vector2.Distance(p, a + ab * t));
        }
        return best;
    }

    // Shortest way from 'from' to 'to' that avoids the buildings and stays as close as it can to the
    // original stretch 'along' (so the detour hugs the pavement instead of cutting across open ground).
    static List<Vector3> Detour(Vector3 from, Vector3 to, List<Vector3> along, float radius, Dictionary<Collider, int> owner)
    {
        float minX = Mathf.Min(from.x, to.x) - Window, minZ = Mathf.Min(from.z, to.z) - Window;
        int w = Mathf.CeilToInt((Mathf.Abs(from.x - to.x) + 2 * Window) / Cell) + 1;
        int h = Mathf.CeilToInt((Mathf.Abs(from.z - to.z) + 2 * Window) / Cell) + 1;
        var state = new sbyte[w * h];                 // 0 unknown, 1 free, -1 blocked
        System.Func<int, int, float, Vector3> pos = (x, z, y) => new Vector3(minX + x * Cell, y, minZ + z * Cell);
        float y0 = from.y, y1 = to.y, span = Mathf.Max(0.01f, Vector2.Distance(new Vector2(from.x, from.z), new Vector2(to.x, to.z)));
        System.Func<Vector3, float> yAt = q => Mathf.Lerp(y0, y1, Mathf.Clamp01(Vector2.Distance(new Vector2(from.x, from.z), new Vector2(q.x, q.z)) / span));
        System.Func<int, bool> free = i =>
        {
            if (state[i] == 0) { var q = pos(i % w, i / w, 0); q.y = yAt(q); state[i] = (sbyte)(Blocked(q, radius, owner) ? -1 : 1); }
            return state[i] > 0;
        };
        int sx = Mathf.RoundToInt((from.x - minX) / Cell), sz = Mathf.RoundToInt((from.z - minZ) / Cell);
        int tx = Mathf.RoundToInt((to.x - minX) / Cell), tz = Mathf.RoundToInt((to.z - minZ) / Cell);
        int s = sz * w + sx, t = tz * w + tx;
        state[s] = 1; state[t] = 1;
        var g = new float[w * h]; for (int i = 0; i < g.Length; i++) g[i] = float.MaxValue;
        var came = new int[w * h];
        var open = new SortedSet<KeyValuePair<float, int>>(Comparer<KeyValuePair<float, int>>.Create((A, B) => A.Key != B.Key ? A.Key.CompareTo(B.Key) : A.Value.CompareTo(B.Value)));
        var dref = new float[w * h]; for (int i = 0; i < dref.Length; i++) dref[i] = -1;
        System.Func<int, float> dist = i => { if (dref[i] < 0) dref[i] = DistTo(along, pos(i % w, i / w, 0)); return dref[i]; };
        System.Func<int, float> hh = i => Mathf.Sqrt((i % w - tx) * (i % w - tx) + (i / w - tz) * (i / w - tz));
        g[s] = 0; open.Add(new KeyValuePair<float, int>(hh(s), s)); came[s] = -1;
        var closed = new bool[w * h];
        int[] dx = { 1, -1, 0, 0, 1, 1, -1, -1 }, dz = { 0, 0, 1, -1, 1, -1, 1, -1 };
        float[] dc = { 1, 1, 1, 1, 1.4142f, 1.4142f, 1.4142f, 1.4142f };
        bool found = false; int guard = 0;
        while (open.Count > 0 && guard++ < 800000)
        {
            var cur = open.Min; open.Remove(cur);
            int c = cur.Value;
            if (closed[c]) continue;
            closed[c] = true;
            if (c == t) { found = true; break; }
            int cx = c % w, cz = c / w;
            for (int k = 0; k < 8; k++)
            {
                int nx = cx + dx[k], nz = cz + dz[k];
                if (nx < 0 || nz < 0 || nx >= w || nz >= h) continue;
                int n = nz * w + nx;
                if (closed[n] || !free(n)) continue;
                if (k >= 4 && (!free(cz * w + nx) || !free(nz * w + cx))) continue;   // no corner cutting
                float ng = g[c] + dc[k] * (1f + Hug * dist(n));
                if (ng < g[n]) { g[n] = ng; came[n] = c; open.Add(new KeyValuePair<float, int>(ng + hh(n), n)); }
            }
        }
        if (!found) return null;
        var cells = new List<Vector3>();
        for (int c = t; c != -1; c = came[c]) { var q = pos(c % w, c / w, 0); q.y = yAt(q); cells.Add(q); }
        cells.Reverse();
        cells[0] = from; cells[cells.Count - 1] = to;
        // straighten: keep a point only where the straight line to the next kept point would hit a wall
        var outp = new List<Vector3> { from };
        int at = 0;
        while (at < cells.Count - 1)
        {
            int best = at + 1;
            for (int j = cells.Count - 1; j > at + 1; j--)
            {
                // a shortcut may stray from the original stretch only as far as the cells it replaces do
                float allow = 0.75f;
                for (int m = at; m <= j; m++) allow = Mathf.Max(allow, DistTo(along, cells[m]) + 0.75f);
                if (Near(cells[at], cells[j], along, allow) && Clear(cells[at], cells[j], radius, owner)) { best = j; break; }
            }
            outp.Add(cells[best]); at = best;
        }
        return outp;
    }

    static bool Near(Vector3 a, Vector3 b, List<Vector3> along, float allow)
    {
        float L = Vector3.Distance(a, b);
        for (float s = 0; s <= L; s += 0.5f) if (DistTo(along, Vector3.Lerp(a, b, L < 1e-4f ? 0 : s / L)) > allow) return false;
        return true;
    }

    static bool Clear(Vector3 a, Vector3 b, float radius, Dictionary<Collider, int> owner)
    {
        float L = Vector3.Distance(a, b);
        for (float s = 0; s <= L; s += 0.25f) if (Blocked(Vector3.Lerp(a, b, s / L), radius, owner)) return false;
        return true;
    }

    // ---------- main ----------

    public static string Reroute()
    {
        var walkers = Object.FindObjectsOfType<CityWalker>(true).Where(w => w.path != null && w.path.Length >= 2 && w.speed > 0.01f).ToList();
        // backup (only once, so re-running never overwrites the original paths)
        if (!File.Exists(BackupPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(BackupPath));
            var b = new Backup();
            foreach (var w in walkers) b.walkers.Add(new Entry { id = Id(w.transform), path = (Vector3[])w.path.Clone() });
            File.WriteAllText(BackupPath, JsonUtility.ToJson(b));
        }

        var owner = new Dictionary<Collider, int>();
        var made = MakeColliders(BuildingRenderers(), owner);
        int groups = 0, changed = 0, walkersChanged = 0, failed = 0;
        var report = new System.Text.StringBuilder();
        try
        {
            // people walking together have identical loops: reroute once per loop
            var byLoop = walkers.GroupBy(w => string.Join(";", w.path.Select(p => p.ToString("F2")).ToArray())).ToList();
            foreach (var grp in byLoop)
            {
                groups++;
                var path = grp.First().path;
                float radius = BodyRadius + grp.Max(w => Mathf.Abs(w.sideOffset));
                bool needed;
                var newPath = Route(path, radius, owner, out needed);
                if (!needed) continue;
                string how = "";
                if (newPath == null)
                {
                    // The loop crosses a closed ring of buildings (part of it runs in the courtyard), so no
                    // detour joins the two sides. Walk the outer pavement instead: the loop's outline,
                    // pushed outward until it clears the buildings.
                    for (float grow = 1f; grow <= 10f && newPath == null; grow += 1f)
                    {
                        bool dummy;
                        newPath = Route(Hull(path, grow), radius, owner, out dummy);
                        if (newPath != null) how = " (moved to the outer pavement, +" + grow + " m)";
                    }
                }
                if (newPath == null) { failed++; report.AppendLine("  no way around for " + grp.First().name + " (" + grp.First().transform.parent.name + ")"); continue; }
                if (how != "") report.AppendLine("  " + grp.First().transform.parent.parent.name + "/" + grp.First().name + how);
                changed++;
                foreach (var w in grp)
                {
                    Undo.RecordObject(w, "Reroute walkers around buildings");
                    w.path = (Vector3[])newPath.Clone();
                    PrefabUtility.RecordPrefabInstancePropertyModifications(w);
                    walkersChanged++;
                }
            }
        }
        finally
        {
            foreach (var go in made) Object.DestroyImmediate(go);
            Physics.SyncTransforms();
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkAllScenesDirty();
        return "WalkerReroute: loops=" + groups + " rerouted=" + changed + " (" + walkersChanged + " walkers) failed=" + failed + "\n" + report;
    }

    // Returns the loop with every blocked stretch replaced by a detour, or null if some stretch has no way
    // around. needed=false when the loop was already clear (returns the input).
    static Vector3[] Route(Vector3[] path, float radius, Dictionary<Collider, int> owner, out bool needed)
    {
        needed = false;
        var dense = new List<Vector3>();
        int n = path.Length;
        for (int i = 0; i < n; i++)
        {
            Vector3 a = path[i], b = path[(i + 1) % n];
            int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a, b) / 1f));
            for (int k = 0; k < steps; k++) dense.Add(Vector3.Lerp(a, b, k / (float)steps));
        }
        var blocked = dense.Select(p => Blocked(p, radius, owner)).ToArray();
        if (!blocked.Any(x => x)) return path;
        needed = true;
        if (blocked.All(x => x)) return null;
        int start = System.Array.FindIndex(blocked, x => !x);   // start the loop on a free point
        var pts = new List<Vector3>(); var blk = new List<bool>();
        for (int k = 0; k < dense.Count; k++) { pts.Add(dense[(start + k) % dense.Count]); blk.Add(blocked[(start + k) % dense.Count]); }
        pts.Add(pts[0]); blk.Add(false);
        var result = new List<Vector3>();
        int idx = 0;
        while (idx < pts.Count - 1)
        {
            if (!blk[idx + 1]) { result.Add(pts[idx]); idx++; continue; }
            int e = idx + 1;
            while (blk[e]) e++;
            var d = Detour(pts[idx], pts[e], pts.GetRange(idx, e - idx + 1), radius, owner);
            if (d == null) return null;
            result.AddRange(d.Take(d.Count - 1));
            idx = e;
        }
        // drop points that lie on a straight line between their neighbours
        var slim = new List<Vector3>();
        for (int k = 0; k < result.Count; k++)
        {
            var prev = result[(k - 1 + result.Count) % result.Count]; var next = result[(k + 1) % result.Count];
            var u = result[k] - prev; var v = next - result[k];
            if (u.sqrMagnitude < 1e-4f) continue;
            if (Vector3.Cross(u.normalized, v.normalized).magnitude > 0.02f || slim.Count == 0) slim.Add(result[k]);
        }
        return slim.ToArray();
    }

    // Convex outline of the loop (seen from above), pushed outward by grow metres. Heights come from the
    // nearest original point.
    static Vector3[] Hull(Vector3[] path, float grow)
    {
        var p = path.OrderBy(q => q.x).ThenBy(q => q.z).ToList();
        System.Func<Vector3, Vector3, Vector3, float> cross = (o, a, b) => (a.x - o.x) * (b.z - o.z) - (a.z - o.z) * (b.x - o.x);
        var h = new List<Vector3>();
        for (int pass = 0; pass < 2; pass++)
        {
            int baseCount = h.Count;
            foreach (var q in (pass == 0 ? p : Enumerable.Reverse(p).ToList()))
            {
                while (h.Count >= baseCount + 2 && cross(h[h.Count - 2], h[h.Count - 1], q) <= 0) h.RemoveAt(h.Count - 1);
                h.Add(q);
            }
            h.RemoveAt(h.Count - 1);
        }
        var c = Vector3.zero; foreach (var q in h) c += q; c /= h.Count;
        var outp = new List<Vector3>();
        for (int i = 0; i < h.Count; i++)
        {
            var d = h[i] - c; d.y = 0;
            var q = h[i] + d.normalized * grow * 1.41f;     // corners move diagonally
            var near = path.OrderBy(r => (r - q).sqrMagnitude).First();
            q.y = near.y;
            outp.Add(q);
        }
        return outp.ToArray();
    }

    // Counts walkers whose loop still passes through a building (for checking).
    public static string Check()
    {
        var owner = new Dictionary<Collider, int>();
        var made = MakeColliders(BuildingRenderers(), owner);
        int bad = 0, total = 0; var sb = new System.Text.StringBuilder();
        try
        {
            foreach (var w in Object.FindObjectsOfType<CityWalker>(true))
            {
                if (w.path == null || w.path.Length < 2 || w.speed <= 0.01f) continue;
                total++;
                float inside = 0; Vector3 at = Vector3.zero;
                int n = w.path.Length;
                for (int i = 0; i < n; i++)
                {
                    Vector3 a = w.path[i], b = w.path[(i + 1) % n];
                    float L = Vector3.Distance(a, b);
                    for (float s = 0; s < L; s += 0.5f)
                        if (Blocked(Vector3.Lerp(a, b, s / L), BodyRadius, owner)) { if (inside == 0) at = Vector3.Lerp(a, b, s / L); inside += 0.5f; }
                }
                if (inside > 0) { bad++; if (bad <= 12) sb.AppendLine("  " + w.name + " (" + w.transform.parent.name + ") " + inside.ToString("F1") + " m at (" + at.x.ToString("F0") + "," + at.z.ToString("F0") + ")"); }
            }
        }
        finally { foreach (var go in made) Object.DestroyImmediate(go); Physics.SyncTransforms(); }
        return "walkers=" + total + " through buildings=" + bad + "\n" + sb;
    }
}
