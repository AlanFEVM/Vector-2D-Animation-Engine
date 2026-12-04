namespace VectorAnimationEngine;

internal enum SceneLayerKind : byte
{
    Content,
    Mask,
    Folder
}

internal static class SceneLayerKinds
{
    internal static DrawingLayerKind ToDrawingLayerKind(this SceneLayerKind kind) => kind switch
    {
        SceneLayerKind.Mask => DrawingLayerKind.Mask,
        SceneLayerKind.Folder => DrawingLayerKind.Folder,
        _ => DrawingLayerKind.Drawing
    };
}
