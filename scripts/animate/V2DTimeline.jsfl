// Animate keeps frame/layer copies private. A graphic on a disposable stage
// lets Animate serialize the timeline and its dependencies as Flash 11 Picture.
function copyToV2D(wholeLayers) {
    var source = fl.getDocumentDOM(), temp = null;
    var zh = fl.configURI.indexOf("/zh_") >= 0;
    try {
        var timeline = source && source.getTimeline();
        if (!timeline || !(wholeLayers ? timeline.getSelectedLayers() : timeline.getSelectedFrames()).length) {
            alert(zh ? "请先在时间轴上选中帧或图层。" : "Select frames or layers on the timeline first.");
            return;
        }
        var frames = timeline.getSelectedFrames();
        if (wholeLayers) timeline.copyLayers();
        else timeline.copyFrames();

        temp = fl.createDocument();
        if (!temp || temp === source) throw new Error("Cannot create a temporary document.");
        temp.width = source.width;
        temp.height = source.height;
        temp.frameRate = source.frameRate;
        if (!wholeLayers) {
            // Pasting stage frames straight into a symbol can shift instances
            // by half the stage. Transfer the range between like timelines.
            var stage = temp.getTimeline();
            stage.pasteFrames(0);
            stage.selectAllFrames();
            stage.copyLayers();
            temp.addNewScene();
        }
        var name = "V2D_Timeline_v1_" + new Date().getTime();
        var library = temp.library;
        library.addNewItem("graphic", name);
        library.editItem(name);
        var target = temp.getTimeline();
        // pasteLayers inserts above the initial blank layer.
        target.pasteLayers(0);
        if (target.layers.length < 2) throw new Error("No layers copied.");
        target.deleteLayer(target.layers.length - 1);
        temp.exitEditMode();
        library.addItemToDocument({x: 0, y: 0}, name);
        temp.selectAll();
        if (temp.selection.length !== 1) throw new Error("Cannot copy the timeline.");
        temp.clipCopy();
    } catch (error) {
        alert((zh ? "无法复制到 V2D。\n" : "Could not copy to V2D.\n") + error);
    } finally {
        if (temp && temp !== source) fl.closeDocument(temp, false);
        if (source && temp) {
            fl.setActiveWindow(source);
            if (frames.length) timeline.setSelectedFrames(frames, true);
        }
    }
}
