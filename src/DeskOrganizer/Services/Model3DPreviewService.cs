using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Xml.Linq;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DeskOrganizer.Services;

/// <summary>
/// Lightweight, zero-dependency software 3D mesh parser and shaded z-buffer renderer
/// for .stl (binary &amp; ASCII), .obj, and .3mf files with orbit/zoom support.
/// </summary>
public sealed class Model3DPreviewService
{
    public readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C);

    public sealed class MeshData
    {
        public required List<Triangle> Triangles { get; init; }
        public int OriginalTriangleCount { get; init; }
    }

    public static bool IsModel3DExtension(string ext) =>
        ext is ".stl" or ".obj" or ".3mf";

    public MeshData? LoadMesh(string path, int maxTriangles = 12000)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;

        var ext = Path.GetExtension(path).ToLowerInvariant();
        List<Triangle>? raw = ext switch
        {
            ".stl" => LoadStl(path),
            ".obj" => LoadObj(path),
            ".3mf" => Load3mf(path),
            _ => null
        };

        if (raw is null || raw.Count == 0) return null;

        var origCount = raw.Count;
        var triangles = raw;
        if (raw.Count > maxTriangles)
        {
            var step = Math.Max(1, raw.Count / maxTriangles);
            triangles = new List<Triangle>(maxTriangles);
            for (var i = 0; i < raw.Count; i += step)
            {
                triangles.Add(raw[i]);
            }
        }

        Normalize(triangles);
        return new MeshData { Triangles = triangles, OriginalTriangleCount = origCount };
    }

    public static byte[] RenderBgra(MeshData mesh, int width, int height, float yaw, float pitch, float zoom)
    {
        var pixels = new byte[width * height * 4];
        var zBuffer = new float[width * height];
        Array.Fill(zBuffer, float.NegativeInfinity);

        var rot = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateRotationX(pitch);
        var lightDir = Vector3.Normalize(new Vector3(0.45f, 0.7f, 0.85f));
        var scale = Math.Min(width, height) * 0.42f * Math.Clamp(zoom, 0.35f, 4.0f);
        var cx = width * 0.5f;
        var cy = height * 0.5f;

        foreach (var tri in mesh.Triangles)
        {
            var a = Vector3.Transform(tri.A, rot);
            var b = Vector3.Transform(tri.B, rot);
            var c = Vector3.Transform(tri.C, rot);

            var normal = Vector3.Cross(b - a, c - a);
            var nLen = normal.Length();
            if (nLen < 1e-6f) continue;
            normal /= nLen;

            // Two-sided Lambertian shading
            var ndl = Math.Abs(Vector3.Dot(normal, lightDir));
            var shade = 0.22f + 0.78f * ndl;
            var r = (byte)Math.Clamp(85 * shade + 12, 0, 255);
            var g = (byte)Math.Clamp(178 * shade + 18, 0, 255);
            var bl = (byte)Math.Clamp(238 * shade + 22, 0, 255);

            var ax = cx + a.X * scale;
            var ay = cy - a.Y * scale;
            var bx = cx + b.X * scale;
            var by = cy - b.Y * scale;
            var cxp = cx + c.X * scale;
            var cyp = cy - c.Y * scale;

            RasterizeTriangle(pixels, zBuffer, width, height,
                ax, ay, a.Z, bx, by, b.Z, cxp, cyp, c.Z,
                bl, g, r);
        }

        return pixels;
    }

    public static WriteableBitmap RenderToBitmap(MeshData mesh, int width, int height, float yaw, float pitch, float zoom)
    {
        var pixels = RenderBgra(mesh, width, height, yaw, pitch, zoom);
        var wb = new WriteableBitmap(width, height);
        using var stream = wb.PixelBuffer.AsStream();
        stream.Write(pixels, 0, pixels.Length);
        return wb;
    }

    private static void RasterizeTriangle(
        byte[] pixels, float[] zBuffer, int width, int height,
        float x0, float y0, float z0,
        float x1, float y1, float z1,
        float x2, float y2, float z2,
        byte b, byte g, byte r)
    {
        var minX = Math.Max(0, (int)MathF.Floor(MathF.Min(x0, MathF.Min(x1, x2))));
        var maxX = Math.Min(width - 1, (int)MathF.Ceiling(MathF.Max(x0, MathF.Max(x1, x2))));
        var minY = Math.Max(0, (int)MathF.Floor(MathF.Min(y0, MathF.Min(y1, y2))));
        var maxY = Math.Min(height - 1, (int)MathF.Ceiling(MathF.Max(y0, MathF.Max(y1, y2))));

        var denom = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2);
        if (MathF.Abs(denom) < 1e-4f) return;
        var invDenom = 1f / denom;

        for (var y = minY; y <= maxY; y++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                var w0 = ((y1 - y2) * (x - x2) + (x2 - x1) * (y - y2)) * invDenom;
                var w1 = ((y2 - y0) * (x - x2) + (x0 - x2) * (y - y2)) * invDenom;
                var w2 = 1f - w0 - w1;
                if (w0 < -0.001f || w1 < -0.001f || w2 < -0.001f) continue;

                var z = w0 * z0 + w1 * z1 + w2 * z2;
                var idx = y * width + x;
                if (z <= zBuffer[idx]) continue;

                zBuffer[idx] = z;
                var p = idx * 4;
                pixels[p] = b;
                pixels[p + 1] = g;
                pixels[p + 2] = r;
                pixels[p + 3] = 255;
            }
        }
    }

    private static void Normalize(List<Triangle> triangles)
    {
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        foreach (var t in triangles)
        {
            min = Vector3.Min(min, Vector3.Min(t.A, Vector3.Min(t.B, t.C)));
            max = Vector3.Max(max, Vector3.Max(t.A, Vector3.Max(t.B, t.C)));
        }

        var center = (min + max) * 0.5f;
        var extent = max - min;
        var maxDim = MathF.Max(extent.X, MathF.Max(extent.Y, extent.Z));
        if (maxDim < 1e-6f) maxDim = 1f;
        var invScale = 2f / maxDim;

        for (var i = 0; i < triangles.Count; i++)
        {
            var t = triangles[i];
            triangles[i] = new Triangle(
                (t.A - center) * invScale,
                (t.B - center) * invScale,
                (t.C - center) * invScale);
        }
    }

    private static List<Triangle> LoadStl(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 84)
        {
            var count = BitConverter.ToUInt32(bytes, 80);
            if (84L + (count * 50L) == bytes.Length)
            {
                var tris = new List<Triangle>((int)Math.Min(count, 200000));
                var offset = 84;
                for (uint i = 0; i < count; i++)
                {
                    offset += 12; // skip normal
                    var a = new Vector3(BitConverter.ToSingle(bytes, offset), BitConverter.ToSingle(bytes, offset + 4), BitConverter.ToSingle(bytes, offset + 8));
                    offset += 12;
                    var b = new Vector3(BitConverter.ToSingle(bytes, offset), BitConverter.ToSingle(bytes, offset + 4), BitConverter.ToSingle(bytes, offset + 8));
                    offset += 12;
                    var c = new Vector3(BitConverter.ToSingle(bytes, offset), BitConverter.ToSingle(bytes, offset + 4), BitConverter.ToSingle(bytes, offset + 8));
                    offset += 14; // skip attr byte count
                    tris.Add(new Triangle(a, b, c));
                }
                return tris;
            }
        }

        // ASCII STL fallback
        var asciiTris = new List<Triangle>();
        var verts = new List<Vector3>(3);
        foreach (var rawLine in File.ReadLines(path))
        {
            var line = rawLine.Trim();
            if (!line.StartsWith("vertex ", StringComparison.OrdinalIgnoreCase)) continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4) continue;
            if (float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
                float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) &&
                float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var z))
            {
                verts.Add(new Vector3(x, y, z));
                if (verts.Count == 3)
                {
                    asciiTris.Add(new Triangle(verts[0], verts[1], verts[2]));
                    verts.Clear();
                }
            }
        }
        return asciiTris;
    }

    private static List<Triangle> LoadObj(string path)
    {
        var vertices = new List<Vector3>();
        var triangles = new List<Triangle>();

        foreach (var rawLine in File.ReadLines(path))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("v ", StringComparison.Ordinal))
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 4 &&
                    float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
                    float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) &&
                    float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var z))
                {
                    vertices.Add(new Vector3(x, y, z));
                }
            }
            else if (line.StartsWith("f ", StringComparison.Ordinal))
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var faceIdx = new List<int>(p.Length - 1);
                for (var i = 1; i < p.Length; i++)
                {
                    var tok = p[i].Split('/')[0];
                    if (int.TryParse(tok, out var idx))
                    {
                        var resolved = idx < 0 ? vertices.Count + idx : idx - 1;
                        if (resolved >= 0 && resolved < vertices.Count) faceIdx.Add(resolved);
                    }
                }
                for (var i = 1; i + 1 < faceIdx.Count; i++)
                {
                    triangles.Add(new Triangle(vertices[faceIdx[0]], vertices[faceIdx[i]], vertices[faceIdx[i + 1]]));
                }
            }
        }
        return triangles;
    }

    private static List<Triangle> Load3mf(string path)
    {
        var triangles = new List<Triangle>();
        using var zip = ZipFile.OpenRead(path);
        foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".model", StringComparison.OrdinalIgnoreCase)))
        {
            using var stream = entry.Open();
            var doc = XDocument.Load(stream);
            foreach (var meshElem in doc.Descendants().Where(x => x.Name.LocalName == "mesh"))
            {
                var verts = new List<Vector3>();
                foreach (var v in meshElem.Descendants().Where(x => x.Name.LocalName == "vertex"))
                {
                    if (float.TryParse(v.Attribute("x")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
                        float.TryParse(v.Attribute("y")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) &&
                        float.TryParse(v.Attribute("z")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var z))
                    {
                        verts.Add(new Vector3(x, y, z));
                    }
                }

                foreach (var t in meshElem.Descendants().Where(x => x.Name.LocalName == "triangle"))
                {
                    if (int.TryParse(t.Attribute("v1")?.Value, out var i1) &&
                        int.TryParse(t.Attribute("v2")?.Value, out var i2) &&
                        int.TryParse(t.Attribute("v3")?.Value, out var i3) &&
                        i1 >= 0 && i2 >= 0 && i3 >= 0 &&
                        i1 < verts.Count && i2 < verts.Count && i3 < verts.Count)
                    {
                        triangles.Add(new Triangle(verts[i1], verts[i2], verts[i3]));
                    }
                }
            }
        }
        return triangles;
    }
}
