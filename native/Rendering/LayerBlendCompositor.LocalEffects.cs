using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Vector2D.RenderCore;

namespace VectorAnimationEngine;

internal sealed partial class LayerBlendCompositor
{
    // The parent owns the filter device. This short-lived compositor owns
    // only surfaces sized to a single isolated group, in tile coordinates.
    private LayerBlendCompositor(Size size, LayerBlendCompositor parent)
    {
        Size = size;
        _width = size.Width;
        _height = size.Height;
        FilterPixelScale = parent.FilterPixelScale;
        FiltersEnabled = parent.FiltersEnabled;
        _filterAccelerator = parent._filterAccelerator;
    }

    internal Bitmap RenderIsolatedGroup(VectorScene scene, IReadOnlyList<int>[] tree, int root,
        Rectangle area, Action<Graphics, int> draw, Func<int, Region?>? clip, Func<int, bool> hasContent)
    {
        var local = new LayerBlendCompositor(area.Size, this);
        var tile = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
        try
        {
            local.CompositeChildren(scene, tree, scene.LayerCount, tile, (graphics, layer) =>
            {
                graphics.TranslateTransform(-area.Left, -area.Top);
                draw(graphics, layer);
            }, root, root + 1, createLayerClip: LocalClip, hasContent: hasContent);
            return tile;
        }
        catch { tile.Dispose(); throw; }
        finally { local.ReleaseSurfaces(); }

        Region? LocalClip(int layer)
        {
            var mask = clip?.Invoke(layer);
            mask?.Translate(-area.Left, -area.Top);
            return mask;
        }
    }

    internal static bool IsLocalEffect(SymbolFilters filters)
    {
        if (filters.Shadow.Enabled || filters.HasEdgeEffects) return false;
        bool enabled = filters.Blur.Enabled || filters.Glow.Enabled || filters.AdditionalBlurs?.HasEnabled == true;
        if (filters.FlashFilters is { } stack)
            for (var i = 0; i < stack.Count; i++)
            {
                if (!stack[i].Enabled) continue;
                if (stack[i].Kind is not (SymbolFlashFilterKind.Blur or SymbolFlashFilterKind.Glow)) return false;
                enabled = true;
            }
        return enabled;
    }

    // All rectangles and clips are in stage pixels. The bitmap origin is the
    // scratch corner, including the complete support of every filter in order.
    internal Bitmap RenderLocalEffect(IsolatedPass pass, SymbolFilters filters, Action<Graphics> draw,
        Region? inputMask, Region? groupMask, Region? hostClip)
    {
        var box = pass.Scratch;
        var tile = new Bitmap(box.Width, box.Height, PixelFormat.Format32bppPArgb);
        try
        {
            using (var graphics = Graphics.FromImage(tile))
            {
                ConfigureLayerGraphics(graphics, -box.Left, -box.Top);
                graphics.SetClip(pass.Source, CombineMode.Intersect);
                draw(graphics);
            }
            ClearOutside(inputMask, pass.Source);
            var scan = pass.Source;
            scan.Offset(-box.X, -box.Y);
            SymbolFilterRasterizer.Apply(tile, filters, FilterPixelScale, _filterAccelerator, scan);
            ClearOutside(groupMask, pass.Output);
            ClearOutside(hostClip, pass.Output);
            return tile;
        }
        catch
        {
            tile.Dispose();
            throw;
        }

        void ClearOutside(Region? mask, Rectangle area)
        {
            if (mask is null) return;
            using var graphics = Graphics.FromImage(tile);
            if (mask.IsInfinite(graphics)) return;
            ConfigureLayerGraphics(graphics, -box.Left, -box.Top);
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.SetClip(mask, CombineMode.Exclude);
            graphics.FillRectangle(Brushes.Transparent, area);
        }
    }
}
