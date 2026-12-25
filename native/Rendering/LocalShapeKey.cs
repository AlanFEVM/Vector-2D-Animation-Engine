using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

// This is a rendering identity only. Source IDs, editable nodes and ownership
// remain in the project. Recomposition can replace every array without an edit.
internal static class LocalShapeKey
{
    internal static bool Describe(List<int> words, VectorScene scene, int i, bool stroke,
        float tolerance, float fringe)
    {
        words.Clear();
        words.Add((int)scene.ShapeKind[i]);
        words.Add(stroke ? 1 : 0);
        words.Add(BitConverter.SingleToInt32Bits(tolerance));
        words.Add(BitConverter.SingleToInt32Bits(fringe));
        words.Add(scene.IsPathOpen(i) ? 1 : 0);
        var style = scene.GetSvgStrokeStyle(i);
        if (stroke)
        {
            words.Add(BitConverter.SingleToInt32Bits(scene.Stroke[i]));
            words.Add(style.HasValue ? 1 : 0);
            if (style is { } pen)
            {
                words.Add((int)pen.Cap);
                words.Add((int)pen.Join);
                words.Add(BitConverter.SingleToInt32Bits(pen.MiterLimit));
            }
        }
        if (scene.ShapeKind[i] == ShapeKind.Path)
        {
            if (scene.TryGetPathBezierLocalContours(i, out var curves) && curves.Length != 0)
            {
                words.Add(1);
                foreach (var curve in curves) if (!Append(curve)) return false;
            }
            else if (scene.TryGetPathLocalContours(i, out var polygons))
            {
                words.Add(2);
                foreach (var polygon in polygons) if (!Append(polygon)) return false;
            }
            else return false;
        }
        else if (scene.ShapeKind[i] == ShapeKind.Freeform &&
                 scene.TryGetFreehandLocalPoints(i, out var points) && points.Length > 1)
        {
            if (style.HasValue && scene.TryGetFreehandBezierLocalNodes(i, out var nodes))
            {
                words.Add(3);
                words.Add(BitConverter.SingleToInt32Bits(points[0].X));
                words.Add(BitConverter.SingleToInt32Bits(points[0].Y));
                if (!Append(nodes)) return false;
            }
            else
            {
                words.Add(4);
                if (!Append(points)) return false;
            }
        }
        else return false;
        return true;

        bool Append<T>(T[] data) where T : unmanaged
        {
            var values = MemoryMarshal.Cast<T, int>(data.AsSpan());
            if (values.Length > 1_048_576 - words.Count - 1) return false;
            words.Add(values.Length);
            words.AddRange(values);
            return true;
        }
    }
}
