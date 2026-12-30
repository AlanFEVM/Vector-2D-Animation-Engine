using System.Xml.Linq;

namespace VectorAnimationEngine;

internal static partial class FlashDocumentImporter
{
    private static string AnimationMessage(string english, string chinese) =>
        UiLocalization.CurrentLanguage == UiLanguage.SimplifiedChinese ? chinese : english;

    private static SceneCanvasSettings? ReadStageCanvas(XElement document, float width, float height,
        List<FlashImportDiagnostic> diagnostics)
    {
        var settings = new SceneCanvasSettings { Width = (int)MathF.Ceiling(width), Height = (int)MathF.Ceiling(height) };
        if (!settings.IsValid)
        {
            diagnostics.Add(new("stage-size-unmapped", "document", AnimationMessage(
                "Stage dimensions exceed the V2D canvas limit. Check framing before export.",
                "原舞台尺寸超出 V2D 画布上限，请在导出前检查取景。")));
            return null;
        }
        if (document.Attribute("backgroundColor") is { } background)
        {
            var rgb = ColorHex(new XElement("background", new XAttribute("color", background.Value)), "document");
            settings = settings with { BackgroundKind = SceneBackgroundKind.Solid, ColorArgb = ColorTranslator.FromHtml(rgb).ToArgb() };
        }
        return settings;
    }

    // Break Apart wraps geometry failures. Only the known precision reasons
    // qualify for retaining the original vector, never arbitrary SVG errors.
    private static bool IsNativePrecisionFailure(InvalidDataException exception) => exception.GetBaseException().Message is
        "The SVG break-apart result contains no visible geometry at the current object size."
        or "The SVG contains no editable vector geometry."
        or "The SVG contains no editable vector geometry; the original SVG was retained."
        or "An SVG fill collapses at native coordinate precision."
        or "An SVG stroke collapses at native coordinate precision."
        or "An SVG fill contour cannot be preserved as an editable native curve.";

    // Animate's hidden built-in camera is an authoring object, not a referenced
    // library symbol. Accept only the single static pose. A real missing symbol
    // with the same name anywhere else must still fail reference validation.
    private static void PrepareStaticCameraLayer(TimelineSpec spec, List<FlashImportDiagnostic> diagnostics)
    {
        foreach (var layer in Children(Child(spec.Xml, "layers"), "DOMLayer"))
        {
            if (Text(layer, "layerType", "normal") != "camera") continue;
            var frames = Children(Child(layer, "frames"), "DOMFrame").Take(2).ToArray();
            if (frames.Length != 1 || Text(frames[0], "tweenType", "none") is not ("none" or "")) continue;
            var elements = Children(Child(frames[0], "elements")).Take(2).ToArray();
            if (elements.Length != 1) continue;
            var camera = elements[0];
            if (camera.Name.LocalName != "DOMSymbolInstance"
                || Text(camera, "libraryItemName", "") != "__Camera__"
                || Text(camera, "name", "") != "___camera___instance"
                || Boolean(camera, "isVisible", true)) continue;
            var location = spec.Name + "/" + Text(layer, "name", "Camera");
            EnsureChildNames(camera, location, "matrix", "transformationPoint");
            EnsureChildNames(frames[0], location, "elements");
            if (camera.Descendants().Any(node => node.Name.LocalName is not ("matrix" or "Matrix" or "transformationPoint" or "Point")))
                throw Failure(location, "Unexpected content in the Flash camera.");
            RejectVisualEffects(camera, location);
            _ = ReadMatrix(camera);
            camera.Remove();
            layer.SetAttributeValue("layerType", "normal");
            diagnostics.Add(new("static-camera-omitted", location, AnimationMessage(
                "The hidden Animate camera is not imported. Artwork and exposure timing remain in stage coordinates without the camera crop or zoom.",
                "未导入隐藏的 Animate 相机，图稿保留舞台坐标与曝光时序，不套用相机取景和缩放。")));
        }
    }

    private static void PrepareComponentReferences(TimelineSpec spec, List<FlashImportDiagnostic> diagnostics)
    {
        foreach (var instance in spec.Xml.Descendants(spec.Xml.Name.Namespace + "DOMComponentInstance").ToArray())
        {
            var name = Required(instance, "libraryItemName");
            instance.Name = instance.Name.Namespace + "DOMSymbolInstance";
            Child(instance, "parametersAsXML")?.Remove();
            Child(instance, "dataBindingXML")?.Remove();
            diagnostics.Add(new("component-instance-retained", spec.Name + "/" + name, AnimationMessage(
                "Only authored component artwork and placement are imported.",
                "组件实例仅导入设计时图稿和放置状态。")));
        }
    }

    private static void PrepareAnimationTimeline(TimelineSpec spec, Dictionary<string, TimelineSpec> library,
        List<FlashImportDiagnostic> diagnostics, bool allowFallback)
    {
        PrepareAnimationAppearance(spec.Xml, spec.Name, diagnostics, allowFallback);
        foreach (var layer in Children(Child(spec.Xml, "layers"), "DOMLayer"))
        {
            var location = spec.Name + "/" + Text(layer, "name", "Layer");
            PrepareAnimationAppearance(layer, location, diagnostics, allowFallback);
            foreach (var frame in Children(Child(layer, "frames"), "DOMFrame"))
            {
                var at = location + $"/frame {Integer(frame, "index", 0, 0, MaximumFrameCount - 1) + 1}";
                PrepareAnimationAppearance(frame, at, diagnostics, allowFallback);
                if (allowFallback)
                {
                    foreach (var attribute in frame.Attributes().Where(a => a.Name.LocalName is "acceleration" or "tweenEasing").ToArray())
                    {
                        try { _ = Number(frame, attribute.Name.LocalName, 0, -100, 100); }
                        catch (InvalidDataException)
                        {
                            diagnostics.Add(new("flash-ease-approximated", at, AnimationMessage(
                                $"Invalid {attribute.Name.LocalName} was ignored. Check tween timing.",
                                $"已忽略无效的 {attribute.Name.LocalName}，请复核补间节奏。")));
                            attribute.Remove();
                        }
                    }
                }
                if (Child(frame, "ActionScript") is { } action) action.Name = frame.Name.Namespace + "Actionscript";
                // HTML5 Canvas timelines use a language-tagged script container.
                // Reuse the ordinary inert script path and its diagnostic.
                foreach (var script in Children(frame).Where(node => node.Name.LocalName is "Framescript" or "FrameScript").ToArray())
                {
                    EnsureChildNames(script, at, "script");
                    if (script.Elements().Any(node => node.HasElements)) throw Failure(at, "Invalid frame script content.");
                    script.Name = frame.Name.Namespace + "Actionscript";
                }
                if (Child(frame, "SoundEnvelope") is { } envelope)
                {
                    if (string.IsNullOrEmpty(frame.Attribute("soundName")?.Value))
                        diagnostics.Add(new("sound-not-converted", at, AnimationMessage(
                            "The source sound envelope is not imported.", "不导入原音频包络。")));
                    envelope.Remove();
                }
                foreach (var element in Children(Child(frame, "elements"))) PrepareElement(element);
                PrepareFrameAppearance(frame, Text(layer, "layerType", "normal") == "mask", at, diagnostics, allowFallback);

                void PrepareElement(XElement element)
                {
                    if (element.Attribute("isVisible") is not null && element.Attribute("visible") is null)
                        element.SetAttributeValue("visible", Boolean(element, "isVisible", true));
                    // Scripts attached to placements are separate from frame actions.
                    var scripts = element.Elements().Where(child => child.Name.LocalName is
                        "Actionscript" or "ActionScript" or "script").ToArray();
                    if (scripts.Length > 0)
                    {
                        scripts.Remove();
                        diagnostics.Add(new("script-not-converted", at, AnimationMessage(
                            "Instance scripts are neither executed nor imported.", "实例脚本不执行，也不导入。")));
                    }
                    switch (element.Name.LocalName)
                    {
                        case "DOMGroup":
                            foreach (var member in Children(Child(element, "members"))) PrepareElement(member);
                            break;
                        case "DOMSymbolInstance":
                            var name = Required(element, "libraryItemName");
                            var type = Text(element, "symbolType", library[name].SymbolType);
                            if (allowFallback && type is not ("graphic" or "movie clip" or "button"))
                            {
                                diagnostics.Add(new("flash-symbol-approximated", at, AnimationMessage(
                                    $"Placement type {type} uses the library symbol's playback.",
                                    $"实例类型 {type} 按素材库中元件的播放方式处理。")));
                                type = library[name].SymbolType;
                                element.SetAttributeValue("symbolType", type);
                            }
                            if (type == "graphic") element.SetAttributeValue("symbolType", type);
                            if (type == "button")
                            {
                                if (library[name].SymbolType != "button")
                                    diagnostics.Add(new("button-state-retained", at, AnimationMessage(
                                        "A button placement shows only the Up state.", "按钮实例仅显示弹起状态。")));
                                element.SetAttributeValue("symbolType", "graphic");
                                element.SetAttributeValue("loop", "single frame");
                                element.SetAttributeValue("firstFrame", 0);
                            }
                            break;
                        case "DOMTLFText":
                            PrepareTextFlow(element, at, diagnostics);
                            break;
                        case "DOMDynamicText" or "DOMInputText":
                            diagnostics.Add(new("text-initial-value", at, AnimationMessage(
                                "The authored text remains editable. Runtime updates and input are not imported.",
                                "设计时的文字可编辑，不导入运行时更新和输入行为。")));
                            element.Name = element.Name.Namespace + "DOMStaticText";
                            break;
                        case "DOMRectangleObject" or "DOMOvalObject":
                            ExpandAnimationPrimitive(element, at, diagnostics);
                            goto case "DOMShape";
                        case "DOMShape":
                            if (allowFallback)
                            {
                                if (Child(element, "morphShape") is { } morph
                                    && Children(Child(element, "edges"), "Edge").Any(edge => edge.Attribute("edges") is not null))
                                {
                                    morph.Remove();
                                    diagnostics.Add(new("flash-shape-keys-retained", at, AnimationMessage(
                                        "Using the shape's drawn edges without additional morph data.",
                                        "按形状已有边线导入，未使用额外的变形数据。")));
                                }
                                foreach (var attribute in element.Attributes().Where(a =>
                                    a.Name.LocalName is "winding" or "fillRule" or "windingRule").ToArray())
                                {
                                    diagnostics.Add(new("flash-winding-approximated", at, AnimationMessage(
                                        "The shape uses nonzero winding. Check overlapping contours and holes.",
                                        "该形状按非零环绕规则填充，请检查交叠轮廓与孔洞。")));
                                    attribute.Remove();
                                }
                            }
                            PrepareAnimationStrokes(element, at, diagnostics);
                            break;
                    }
                    PrepareAnimationAppearance(element, at, diagnostics, allowFallback);
                }
            }
        }
    }

    private sealed record FrameShapeAppearance(SymbolFilters Filters);

    private static XElement CopySampledShape(XElement source)
    {
        var copy = new XElement(source);
        // XElement's copy constructor does not carry annotations across samples.
        if (source.Annotation<FrameShapeAppearance>() is { } appearance) copy.AddAnnotation(appearance);
        return copy;
    }

    private static void PrepareFrameAppearance(XElement frame, bool mask, string location,
        List<FlashImportDiagnostic> diagnostics, bool allowFallback)
    {
        var filters = Child(frame, "frameFilters");
        var color = Child(frame, "frameColor");
        if (filters is null && color is null) return;

        // Reuse the instance parser, including its filter budget and color validation.
        // This XML carrier never becomes a library symbol or a project instance.
        var ns = frame.Name.Namespace;
        var carrier = new XElement(ns + "DOMSymbolInstance");
        Move(filters, "filters");
        Move(color, "color");
        if (color is not null)
        {
            if (!allowFallback) EnsureChildNames(color, location, "Color");
            else
            {
                foreach (var extra in color.Elements().Where(node => node.Name.LocalName != "Color").ToArray())
                {
                    ReportExtra(extra.Name.LocalName);
                    extra.Remove();
                }
            }
        }
        PrepareAnimationAppearance(carrier, location, diagnostics, allowFallback);
        var effects = ApplyAppearance(default, carrier, location).Filters;
        if (!effects.HasEnabled) return;

        var visuals = Children(Child(frame, "elements")).Take(2).ToArray();
        if (visuals.Length == 0) return;
        var visual = visuals[0];
        if (!mask && visuals.Length == 1 && visual.Name.LocalName == "DOMShape")
        {
            // Keep frame paint outside the shape tree so tween contour matching
            // does not depend on whether the next key also has a filter.
            visual.AddAnnotation(new FrameShapeAppearance(effects));
            return;
        }
        if (!mask && visuals.Length == 1
            && visual.Name.LocalName is "DOMSymbolInstance" or "DOMBitmapInstance" or "DOMStaticText"
            && !carrier.Elements().Any(node => Child(visual, node.Name.LocalName) is not null))
        {
            visual.Add(carrier.Elements().ToArray());
            return;
        }
        // A frame filter operates on the combined image, not each child separately.
        diagnostics.Add(new("flash-effect-omitted", location, AnimationMessage(
            "Frame effects on a mask, group, multiple elements or conflicting instance effects were omitted. Check this frame.",
            "遮罩、组、多元素或已有同类实例效果的帧无法单独映射帧效果，已保留图稿，请复核此帧。")));

        void ReportExtra(string feature) => diagnostics.Add(new("flash-effect-omitted", location, AnimationMessage(
            $"Ignored additional frame effect data in {feature}.", $"已忽略 {feature} 中的附加帧效果数据。")));

        void Move(XElement? node, string name)
        {
            if (node is null) return;
            if (node.Attributes().Any(a => !a.IsNamespaceDeclaration)
                || node.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
            {
                if (!allowFallback) throw Failure(location, $"Unexpected data in {node.Name.LocalName}.");
                ReportExtra(node.Name.LocalName);
                node.Attributes().Where(a => !a.IsNamespaceDeclaration).Remove();
                node.Nodes().OfType<XText>().Remove();
            }
            node.Remove();
            node.Name = ns + name;
            carrier.Add(node);
        }
    }

    // Only handle explicitly identified authoring features. Ordinary parsing still
    // validates referenced artwork, matrices, supported filters, colors and budgets.
    private static void PrepareAnimationAppearance(XElement item, string location, List<FlashImportDiagnostic> diagnostics,
        bool allowFallback)
    {
        void Report(string feature) => diagnostics.Add(new("flash-effect-omitted", location, AnimationMessage(
            $"{feature} on {item.Name.LocalName} was omitted. Check the appearance of this artwork.",
            $"{item.Name.LocalName} 上的 {feature} 未导入，请复核该处画面。")));

        if (Boolean(item, "cacheAsBitmap", false))
        {
            item.Attribute("cacheAsBitmap")!.Remove();
            diagnostics.Add(new("flash-cache-ignored", location, AnimationMessage(
                "Artwork is rendered directly without Flash bitmap caching.", "保留图稿，不使用 Flash 位图缓存。")));
        }
        if (Boolean(item, "useAdvancedLayers", false))
        {
            item.Attribute("useAdvancedLayers")!.Remove();
            diagnostics.Add(new("flash-advanced-layers", location, AnimationMessage(
                "Advanced layers use the 2D timeline. Camera and 3D transforms still require visual conversion.",
                "高级图层按二维时间轴处理。相机和三维变换仍需视觉转换。")));
        }
        if (allowFallback)
        {
            // Keep the ordinary 2D matrix when a placement also has 3D authoring data.
            foreach (var node in new[] { Child(item, "matrix3D"), Child(item, "Matrix3D") })
                if (node is not null) { Report(node.Name.LocalName); node.Remove(); }
            if (Child(item, "transformationPoint") is { } pivot)
                foreach (var node in pivot.Descendants().Where(x => x.Name.LocalName == "Matrix3D").ToArray())
                {
                    Report("Matrix3D");
                    node.Remove();
                }
        }
        var supportsInstanceEffects = item.Name.LocalName is "DOMSymbolInstance" or "DOMBitmapInstance" or "DOMStaticText";
        var blend = Text(item, "blendMode", "normal");
        var omitBlend = blend is "alpha" or "erase" or "shader";
        if (!omitBlend && (allowFallback || item.Name.LocalName != "DOMSymbolInstance"))
        {
            try { omitBlend = ReadBlendMode(item, location) != LayerBlendMode.Normal && item.Name.LocalName != "DOMSymbolInstance"; }
            catch (InvalidDataException) when (allowFallback) { omitBlend = true; }
        }
        if (omitBlend)
        {
            Report("blendMode=" + blend);
            item.Attribute("blendMode")!.Remove();
        }
        if (Child(item, "filters") is { } stack)
        {
            var filters = stack.Elements().Take(33).ToArray();
            if (filters.Length > 32) throw Failure(location, "A Flash filter stack exceeds the supported limit of 32 filters.");
            foreach (var filter in filters)
            {
                if (filter.Name.LocalName is "BlurFilter" or "GlowFilter" or "DropShadowFilter" or "AdjustColorFilter")
                {
                    if (supportsInstanceEffects && !allowFallback) continue;
                    try
                    {
                        _ = ReadFlashFilter(filter, location);
                        if (supportsInstanceEffects) continue;
                    }
                    catch (InvalidDataException) when (allowFallback)
                    {
                        // Invalid parameters affect just this filter, never its siblings.
                    }
                }
                else if (!allowFallback && filter.Name.LocalName is not ("BevelFilter" or "GradientBevelFilter" or
                    "GradientGlowFilter" or "ConvolutionFilter" or "ColorMatrixFilter"))
                    throw Failure(location, $"Unrecognized Flash filter: {filter.Name.LocalName}.");
                Report(filter.Name.LocalName);
                filter.Remove();
            }
            if (!stack.HasElements) stack.Remove();
        }
        if (Child(item, "color") is { } container && Child(container, "Color") is { } color)
        {
            try
            {
                if (Number(color, "alphaOffset", 0, -255, 255) != 0)
                {
                    Report("alphaOffset");
                    color.Attribute("alphaOffset")!.Remove();
                }
                if (supportsInstanceEffects && !allowFallback) return;
                _ = ApplyAppearance(default, item, location);
                if (supportsInstanceEffects) return;
            }
            catch (InvalidDataException) when (allowFallback)
            {
                // An unusable color transform must not discard valid filters or artwork.
            }
            Report("Color");
            container.Remove();
        }
    }

    private static void PrepareAnimationStrokes(XElement shape, string location, List<FlashImportDiagnostic> diagnostics)
    {
        foreach (var style in Children(Child(shape, "strokes"), "StrokeStyle"))
        {
            var stroke = style.Elements().FirstOrDefault();
            if (stroke is null) continue;
            var kind = stroke.Name.LocalName;
            var patterned = kind is "DashedStroke" or "DottedStroke" or "RaggedStroke" or "StippleStroke" or "HatchedStroke";
            if (!patterned && kind != "SolidStroke") continue;
            if (Number(stroke, "weight", 1, 0, 10000) == 0)
                stroke.SetAttributeValue("solidStyle", "hairline");
            var widths = Child(stroke, "widths");
            var scale = Text(stroke, "scaleMode", "normal");
            if (!patterned && widths is null && scale == "normal") continue;
            if (scale is not ("normal" or "none" or "horizontal" or "vertical")) throw Failure(location, "Invalid stroke scale mode.");
            stroke.Name = stroke.Name.Namespace + "SolidStroke";
            stroke.Attribute("scaleMode")?.Remove();
            widths?.Remove();
            diagnostics.Add(new("stroke-style-approximated", location, AnimationMessage(
                $"{kind} uses a solid scalable stroke with the authored path and base weight.",
                $"{kind} 按可缩放实线导入，保留原路径与基础宽度。")));
        }
    }
}
