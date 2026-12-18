using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace DeskOrganizer.Services;

public sealed class WpfModel3DService
{
    public readonly record struct Tri(Vector3 A, Vector3 B, Vector3 C);
    public sealed class MeshData { public required List<Tri> Tris { get; init; } public int TotalTris { get; init; } }

    public static bool Is3D(string ext) => ext is ".stl" or ".obj" or ".3mf";

    public MeshData? Load(string path, int maxTris = 12000)
    {
        if (!File.Exists(path)) return null;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var raw = ext switch { ".stl" => LoadStl(path), ".obj" => LoadObj(path), ".3mf" => Load3mf(path), _ => null };
        if (raw is null || raw.Count == 0) return null;
        var total = raw.Count;
        var tris = raw;
        if (raw.Count > maxTris)
        {
            var step = Math.Max(1, raw.Count / maxTris);
            tris = new List<Tri>(maxTris);
            for (var i = 0; i < raw.Count; i += step) tris.Add(raw[i]);
        }
        Normalize(tris);
        return new MeshData { Tris = tris, TotalTris = total };
    }

    public static BitmapSource Render(MeshData mesh, int w, int h, float yaw, float pitch, float zoom)
    {
        var pixels = new byte[w * h * 4];
        var zbuf = new float[w * h];
        Array.Fill(zbuf, float.NegativeInfinity);
        var rot = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateRotationX(pitch);
        var light = Vector3.Normalize(new Vector3(0.45f, 0.7f, 0.85f));
        var scale = Math.Min(w, h) * 0.42f * Math.Clamp(zoom, 0.35f, 4f);
        var cx = w * 0.5f; var cy = h * 0.5f;

        foreach (var t in mesh.Tris)
        {
            var a = Vector3.Transform(t.A, rot); var b = Vector3.Transform(t.B, rot); var c = Vector3.Transform(t.C, rot);
            var n = Vector3.Cross(b - a, c - a); var len = n.Length(); if (len < 1e-6f) continue; n /= len;
            var shade = 0.22f + 0.78f * Math.Abs(Vector3.Dot(n, light));
            var r = (byte)Math.Clamp(85 * shade + 12, 0, 255); var g = (byte)Math.Clamp(178 * shade + 18, 0, 255); var bl = (byte)Math.Clamp(238 * shade + 22, 0, 255);
            Rasterize(pixels, zbuf, w, h, cx + a.X * scale, cy - a.Y * scale, a.Z, cx + b.X * scale, cy - b.Y * scale, b.Z, cx + c.X * scale, cy - c.Y * scale, c.Z, bl, g, r);
        }
        return BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
    }

    private static void Rasterize(byte[] px, float[] zbuf, int w, int h, float x0, float y0, float z0, float x1, float y1, float z1, float x2, float y2, float z2, byte b, byte g, byte r)
    {
        var minX = Math.Max(0, (int)MathF.Floor(MathF.Min(x0, MathF.Min(x1, x2))));
        var maxX = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(x0, MathF.Max(x1, x2))));
        var minY = Math.Max(0, (int)MathF.Floor(MathF.Min(y0, MathF.Min(y1, y2))));
        var maxY = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(y0, MathF.Max(y1, y2))));
        var d = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2); if (MathF.Abs(d) < 1e-4f) return; var id = 1f / d;
        for (var y = minY; y <= maxY; y++)
            for (var x = minX; x <= maxX; x++)
            {
                var w0 = ((y1 - y2) * (x - x2) + (x2 - x1) * (y - y2)) * id;
                var w1 = ((y2 - y0) * (x - x2) + (x0 - x2) * (y - y2)) * id;
                var w2 = 1f - w0 - w1;
                if (w0 < -0.001f || w1 < -0.001f || w2 < -0.001f) continue;
                var z = w0 * z0 + w1 * z1 + w2 * z2; var idx = y * w + x; if (z <= zbuf[idx]) continue;
                zbuf[idx] = z; var p = idx * 4; px[p] = b; px[p + 1] = g; px[p + 2] = r; px[p + 3] = 255;
            }
    }

    private static void Normalize(List<Tri> tris)
    {
        var min = new Vector3(float.PositiveInfinity); var max = new Vector3(float.NegativeInfinity);
        foreach (var t in tris) { min = Vector3.Min(min, Vector3.Min(t.A, Vector3.Min(t.B, t.C))); max = Vector3.Max(max, Vector3.Max(t.A, Vector3.Max(t.B, t.C))); }
        var c = (min + max) * 0.5f; var e = max - min; var md = MathF.Max(e.X, MathF.Max(e.Y, e.Z)); if (md < 1e-6f) md = 1f; var s = 2f / md;
        for (var i = 0; i < tris.Count; i++) tris[i] = new Tri((tris[i].A - c) * s, (tris[i].B - c) * s, (tris[i].C - c) * s);
    }

    private static List<Tri> LoadStl(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 84)
        {
            var cnt = BitConverter.ToUInt32(bytes, 80);
            if (84L + cnt * 50L == bytes.Length)
            {
                var list = new List<Tri>((int)Math.Min(cnt, 200000)); var o = 84;
                for (uint i = 0; i < cnt; i++) { o += 12; var a = new Vector3(BitConverter.ToSingle(bytes, o), BitConverter.ToSingle(bytes, o + 4), BitConverter.ToSingle(bytes, o + 8)); o += 12; var b = new Vector3(BitConverter.ToSingle(bytes, o), BitConverter.ToSingle(bytes, o + 4), BitConverter.ToSingle(bytes, o + 8)); o += 12; var c = new Vector3(BitConverter.ToSingle(bytes, o), BitConverter.ToSingle(bytes, o + 4), BitConverter.ToSingle(bytes, o + 8)); o += 14; list.Add(new Tri(a, b, c)); }
                return list;
            }
        }
        var ascii = new List<Tri>(); var vs = new List<Vector3>(3);
        foreach (var raw in File.ReadLines(path))
        {
            var l = raw.Trim(); if (!l.StartsWith("vertex ", StringComparison.OrdinalIgnoreCase)) continue;
            var p = l.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length >= 4 && float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) && float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var z))
            { vs.Add(new Vector3(x, y, z)); if (vs.Count == 3) { ascii.Add(new Tri(vs[0], vs[1], vs[2])); vs.Clear(); } }
        }
        return ascii;
    }

    private static List<Tri> LoadObj(string path)
    {
        var vs = new List<Vector3>(); var ts = new List<Tri>();
        foreach (var raw in File.ReadLines(path))
        {
            var l = raw.Trim();
            if (l.StartsWith("v ", StringComparison.Ordinal))
            {
                var p = l.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 4 && float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) && float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var z)) vs.Add(new Vector3(x, y, z));
            }
            else if (l.StartsWith("f ", StringComparison.Ordinal))
            {
                var p = l.Split(' ', StringSplitOptions.RemoveEmptyEntries); var fi = new List<int>(p.Length - 1);
                for (var i = 1; i < p.Length; i++) if (int.TryParse(p[i].Split('/')[0], out var idx)) { var r = idx < 0 ? vs.Count + idx : idx - 1; if (r >= 0 && r < vs.Count) fi.Add(r); }
                for (var i = 1; i + 1 < fi.Count; i++) ts.Add(new Tri(vs[fi[0]], vs[fi[i]], vs[fi[i + 1]]));
            }
        }
        return ts;
    }

    private static List<Tri> Load3mf(string path)
    {
        var ts = new List<Tri>(); using var zip = ZipFile.OpenRead(path);
        foreach (var e in zip.Entries.Where(x => x.FullName.EndsWith(".model", StringComparison.OrdinalIgnoreCase)))
        {
            using var s = e.Open(); var doc = XDocument.Load(s);
            foreach (var m in doc.Descendants().Where(x => x.Name.LocalName == "mesh"))
            {
                var vs = new List<Vector3>();
                foreach (var v in m.Descendants().Where(x => x.Name.LocalName == "vertex"))
                    if (float.TryParse(v.Attribute("x")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && float.TryParse(v.Attribute("y")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) && float.TryParse(v.Attribute("z")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var z)) vs.Add(new Vector3(x, y, z));
                foreach (var t in m.Descendants().Where(x => x.Name.LocalName == "triangle"))
                    if (int.TryParse(t.Attribute("v1")?.Value, out var i1) && int.TryParse(t.Attribute("v2")?.Value, out var i2) && int.TryParse(t.Attribute("v3")?.Value, out var i3) && i1 >= 0 && i2 >= 0 && i3 >= 0 && i1 < vs.Count && i2 < vs.Count && i3 < vs.Count) ts.Add(new Tri(vs[i1], vs[i2], vs[i3]));
            }
        }
        return ts;
    }
}
