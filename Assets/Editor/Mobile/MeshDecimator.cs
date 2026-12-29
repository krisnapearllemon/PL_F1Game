using System;
using System.Collections.Generic;
using UnityEngine;

// Mesh data the mobile tools pass around. Triangles carry the index of the material they use.
public class MeshSoup
{
    public Vector3[] pos; public Vector3[] nrm; public Vector4[] tan; public Vector2[] uv;
    public int[] tri; // 3 per triangle
    public int[] sub; // 1 per triangle
    public int Triangles => sub.Length;
}

// Quadric edge-collapse simplifier. Vertices only ever move onto existing vertices, so UVs, normals and tangents stay
// exact, and hard edges, texture seams, material borders and open edges are respected.
public static class MeshDecimator
{
    struct Quadric
    {
        public double a, b, c, d, e, f, g, h, i, j, w; // symmetric 4x4 + total weight
        public void AddPlane(double nx, double ny, double nz, double nd, double k)
        {
            a += k * nx * nx; b += k * nx * ny; c += k * nx * nz; d += k * nx * nd;
            e += k * ny * ny; f += k * ny * nz; g += k * ny * nd;
            h += k * nz * nz; i += k * nz * nd; j += k * nd * nd; w += k;
        }
        public void Add(in Quadric q) { a += q.a; b += q.b; c += q.c; d += q.d; e += q.e; f += q.f; g += q.g; h += q.h; i += q.i; j += q.j; w += q.w; }
        public double ErrorSqr(Vector3 p)
        {
            double x = p.x, y = p.y, z = p.z;
            double v = a * x * x + e * y * y + h * z * z + 2 * (b * x * y + c * x * z + f * y * z + d * x + g * y + i * z) + j;
            return w > 0 ? Math.Max(0, v / w) : 0;
        }
    }
    struct Entry { public float cost; public int u, v, su, sv; }

    class Heap
    {
        Entry[] _a; int _n;
        public Heap(int cap) { _a = new Entry[Math.Max(16, cap)]; }
        public int Count => _n;
        public void Push(Entry e)
        {
            if (_n == _a.Length) Array.Resize(ref _a, _n * 2);
            int i = _n++;
            while (i > 0) { int p = (i - 1) >> 1; if (_a[p].cost <= e.cost) break; _a[i] = _a[p]; i = p; }
            _a[i] = e;
        }
        public Entry Pop()
        {
            var r = _a[0]; var e = _a[--_n]; int i = 0;
            while (true) { int c = 2 * i + 1; if (c >= _n) break; if (c + 1 < _n && _a[c + 1].cost < _a[c].cost) c++; if (_a[c].cost >= e.cost) break; _a[i] = _a[c]; i = c; }
            _a[i] = e; return r;
        }
    }

    // Collapses edges while the shape changes by less than maxError (in the mesh's units), and keeps going past that
    // until at most capTriangles are left. Never goes below floorTriangles on purpose.
    public static MeshSoup Decimate(MeshSoup m, float maxError, int floorTriangles, int capTriangles)
    {
        var r = Run(m, maxError, floorTriangles, capTriangles, false);
        if (r.Triangles > capTriangles * 1.3f) r = Run(r, maxError, floorTriangles, capTriangles, true);
        return r;
    }

    static MeshSoup Run(MeshSoup m, float maxError, int floorTris, int cap, bool ignoreSeams)
    {
        int nt = m.Triangles, nv = m.pos.Length;
        // Weld by position; "w" is an original vertex, "p" a welded position.
        var ids = new Dictionary<Vector3, int>(nv); var pid = new int[nv]; var P = new List<Vector3>(nv);
        for (int i = 0; i < nv; i++) { var k = m.pos[i]; if (!ids.TryGetValue(k, out int id)) { id = P.Count; ids[k] = id; P.Add(k); } pid[i] = id; }
        int np = P.Count; var tri = (int[])m.tri.Clone(); var dead = new bool[nt]; int live = nt;
        var fan = new List<int>[np]; for (int i = 0; i < np; i++) fan[i] = new List<int>(6);
        var Q = new Quadric[np]; var borders = new Dictionary<(int, int, int), int>(nt * 2);
        for (int t = 0; t < nt; t++)
        {
            int a = pid[tri[3 * t]], b = pid[tri[3 * t + 1]], c = pid[tri[3 * t + 2]];
            if (a == b || b == c || a == c) { dead[t] = true; live--; continue; }
            fan[a].Add(t); fan[b].Add(t); fan[c].Add(t);
            var n = Vector3.Cross((P[b] - P[a]) * 100f, (P[c] - P[a]) * 100f); double area = n.magnitude * 0.5e-4;
            if (area > 1e-14) { n.Normalize(); double d = -((double)n.x * P[a].x + (double)n.y * P[a].y + (double)n.z * P[a].z); Q[a].AddPlane(n.x, n.y, n.z, d, area); Q[b].AddPlane(n.x, n.y, n.z, d, area); Q[c].AddPlane(n.x, n.y, n.z, d, area); }
            for (int k = 0; k < 3; k++) { int x = pid[tri[3 * t + k]], y = pid[tri[3 * t + (k + 1) % 3]]; var key = (Math.Min(x, y), Math.Max(x, y), m.sub[t]); borders[key] = borders.TryGetValue(key, out int cnt) ? cnt + 1 : 1; }
        }
        for (int t = 0; t < nt; t++)
        {
            if (dead[t]) continue;
            for (int k = 0; k < 3; k++)
            {
                int x = pid[tri[3 * t + k]], y = pid[tri[3 * t + (k + 1) % 3]], z = pid[tri[3 * t + (k + 2) % 3]];
                if (borders[(Math.Min(x, y), Math.Max(x, y), m.sub[t])] != 1) continue;
                var e = P[y] - P[x]; var fn = Vector3.Cross(e.normalized, (P[z] - P[x]).normalized); var n = Vector3.Cross(e.normalized, fn.normalized);
                if (n.sqrMagnitude < 0.5f) continue;
                double d = -((double)n.x * P[x].x + (double)n.y * P[x].y + (double)n.z * P[x].z), kw = e.sqrMagnitude * 2.0;
                Q[x].AddPlane(n.x, n.y, n.z, d, kw); Q[y].AddPlane(n.x, n.y, n.z, d, kw);
            }
        }

        var ver = new int[np]; var gone = new bool[np]; var heap = new Heap(nt * 2);
        void PushEdge(int x, int y)
        {
            // Tiny length term: among equally good collapses take the shortest edge first.
            float len = (P[x] - P[y]).sqrMagnitude * 1e-6f;
            float cx = (float)Q[x].ErrorSqr(P[y]) + len, cy = (float)Q[y].ErrorSqr(P[x]) + len;
            heap.Push(new Entry { cost = cx, u = x, v = y, su = ver[x], sv = ver[y] });
            heap.Push(new Entry { cost = cy, u = y, v = x, su = ver[y], sv = ver[x] });
        }
        foreach (var key in borders.Keys) PushEdge(key.Item1, key.Item2);

        var map = new List<(int from, int to)>(8); var seen = new HashSet<int>(); float limit = maxError * maxError;
        while (heap.Count > 0 && live > floorTris)
        {
            var e = heap.Pop(); int u = e.u, v = e.v;
            if (gone[u] || gone[v] || ver[u] != e.su || ver[v] != e.sv) continue;
            if (e.cost > limit && live <= cap) break;
            map.Clear(); int anyV = -1; bool ok = true;
            foreach (int t in fan[u])
            {
                if (dead[t]) continue; int wu = -1, wv = -1;
                for (int k = 0; k < 3; k++) { int w = tri[3 * t + k]; if (pid[w] == u) wu = w; else if (pid[w] == v) wv = w; }
                if (wv >= 0) { map.Add((wu, wv)); anyV = wv; }
            }
            if (anyV < 0) continue;
            foreach (int t in fan[u])
            {
                if (dead[t]) continue; int iu = -1; bool shared = false;
                for (int k = 0; k < 3; k++) { int q = pid[tri[3 * t + k]]; if (q == u) iu = k; else if (q == v) shared = true; }
                if (shared) continue;
                if (!ignoreSeams && Find(map, tri[3 * t + iu]) < 0) { ok = false; break; }
                Vector3 pb = P[pid[tri[3 * t + (iu + 1) % 3]]], pc = P[pid[tri[3 * t + (iu + 2) % 3]]];
                var n0 = Vector3.Cross((pb - P[u]) * 100f, (pc - P[u]) * 100f); var n1 = Vector3.Cross((pb - P[v]) * 100f, (pc - P[v]) * 100f);
                float l = n0.magnitude * n1.magnitude;
                if (n1.sqrMagnitude < 1e-12f || (l > 0 && Vector3.Dot(n0, n1) < 0.25f * l)) { ok = false; break; }
            }
            if (!ok) continue;
            foreach (int t in fan[u])
            {
                if (dead[t]) continue; int iu = -1; bool shared = false;
                for (int k = 0; k < 3; k++) { int q = pid[tri[3 * t + k]]; if (q == u) iu = k; else if (q == v) shared = true; }
                if (shared) { dead[t] = true; live--; continue; }
                int to = Find(map, tri[3 * t + iu]);
                if (to < 0) to = Closest(m, map, tri[3 * t + iu]);
                tri[3 * t + iu] = to; fan[v].Add(t);
            }
            fan[u] = null; gone[u] = true; Q[v].Add(Q[u]); ver[v]++;
            fan[v].RemoveAll(t => dead[t]);
            seen.Clear();
            foreach (int t in fan[v]) for (int k = 0; k < 3; k++) { int q = pid[tri[3 * t + k]]; if (q != v && seen.Add(q)) PushEdge(v, q); }
        }

        var remap = new int[nv]; for (int i = 0; i < nv; i++) remap[i] = -1;
        var keep = new List<int>(); var ot = new List<int>(live * 3); var os = new List<int>(live);
        for (int t = 0; t < nt; t++)
        {
            if (dead[t]) continue; os.Add(m.sub[t]);
            for (int k = 0; k < 3; k++) { int w = tri[3 * t + k]; if (remap[w] < 0) { remap[w] = keep.Count; keep.Add(w); } ot.Add(remap[w]); }
        }
        var o = new MeshSoup { tri = ot.ToArray(), sub = os.ToArray(), pos = Pick(m.pos, keep), nrm = Pick(m.nrm, keep), tan = Pick(m.tan, keep), uv = Pick(m.uv, keep) };
        return o;
    }

    // Connected pieces (sharing positions): returns the piece index of every triangle.
    public static int[] Components(MeshSoup m, out int count)
    {
        var ids = new Dictionary<Vector3, int>(m.pos.Length); var pid = new int[m.pos.Length]; var parent = new List<int>();
        for (int i = 0; i < pid.Length; i++) { if (!ids.TryGetValue(m.pos[i], out int id)) { id = parent.Count; ids[m.pos[i]] = id; parent.Add(id); } pid[i] = id; }
        int Root(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
        for (int t = 0; t < m.Triangles; t++) { int a = Root(pid[m.tri[3 * t]]); parent[Root(pid[m.tri[3 * t + 1]])] = a; parent[Root(pid[m.tri[3 * t + 2]])] = Root(a); }
        var index = new Dictionary<int, int>(); var r = new int[m.Triangles];
        for (int t = 0; t < r.Length; t++) { int k = Root(pid[m.tri[3 * t]]); if (!index.TryGetValue(k, out int i)) index[k] = i = index.Count; r[t] = i; }
        count = index.Count; return r;
    }

    static int Find(List<(int from, int to)> map, int w) { for (int i = 0; i < map.Count; i++) if (map[i].from == w) return map[i].to; return -1; }
    static int Closest(MeshSoup m, List<(int from, int to)> map, int w)
    {
        int best = map[0].to; float d = -2f;
        foreach (var e in map) { float k = Vector3.Dot(m.nrm[e.to], m.nrm[w]); if (k > d) { d = k; best = e.to; } }
        return best;
    }
    static T[] Pick<T>(T[] src, List<int> keep) { var r = new T[keep.Count]; for (int i = 0; i < r.Length; i++) r[i] = src[keep[i]]; return r; }
}
