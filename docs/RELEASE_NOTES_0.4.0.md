# 0.4.0 更新公告 / Release Notes

2026-12-16 · 相对 0.3.1 / Since 0.3.1

## 版本 0.4.0

现在可以导入 Flash 动画，对着画面录对白，再把音效拖到对应帧，导出带声音的视频。绘制时可分别控制线条和填色的覆盖方式，也能单击擦掉一段线或一块填色。

### 多轨配音

- 打开「控制 → 配音与音轨编辑器…」，点击「录音」即可用麦克风从播放头所在位置录制。勾选「录音时播放已有音轨」，可以听着其他角色的对白配音。
- 把音频文件拖到场景时间轴的目标帧。一次拖入多个文件时，每个文件各占一轨，从同一帧开始播放。
- 可直接导入单声道或双声道的 PCM WAV 和 32 位浮点 WAV。导入 MP3、FLAC、OGG、M4A 或 AAC 时使用 FFmpeg。
- 点击波形可查看对应画面。拖动片段可移动或换轨，拖动两端可裁切，也可在播放头处切分。裁切和切分都会保留原始音源。
- 每个场景最多可添加 64 条音轨。各轨可单独调整音量、静音或独奏。收起波形后，声音仍会播放。
- 点击「应用」后，回到场景按一次 Ctrl+Z 即可撤销本次在配音编辑器中的全部改动。

### 播放、导出与工程兼容性

- 播放或循环预览场景时都能听到当前混音。可将完整混音导出为单声道 WAV，也可将所选帧范围内的声音随画面一起导出为 MP4 或 WebM。
- 音频不会自动延长场景。如果波形超出最后一帧，请先把动画延长到片段结尾，再导出视频。
- 音频随工程一起保存。与他人共享带音轨的工程时，对方也需要使用支持配音的版本打开。

### 导入 Flash 动画

- 选择「插入 → 导入 Flash 动画…」，打开 .fla、.xfl 或 DOMDocument.xml 文件。转换结果会在新标签页打开，按 Ctrl+S 即可保存为 V2D 工程。
- 「导入 Flash 工程」遇到部分不兼容的内容时，会自动切换到动画模式重试。两种方式都不导入原声和交互逻辑，也不会执行脚本。
- 旧版二进制 FLA 可用 JPEXS 和 Java 在本机转换。缺少工具时，可按提示下载，也可选择 Adobe 转换桥。
- 转换复杂图形时，进度窗口会显示当前元件、图层、帧和已处理的路径数。转换过程中可以取消。
- 有转换提示时，点击状态栏的「Flash 导入报告」，即可查看哪些内容做了近似处理或被跳过，以及每类问题首次出现的位置。

### Flash 画面与动画细节

- 原舞台尺寸未超出画布上限时，动画模式会保留舞台尺寸、图稿在舞台上的位置和文件中指定的背景色。
- 支持的运动补间和形状补间会逐帧转换。部分补间无法还原中间帧时，会保留原有关键帧，让画面停留到下一个关键帧。
- 图形元件可保留原来的播放区间和反向播放设置，方便还原口型和表情变化。
- 两种导入方式都能保留「调整颜色」滤镜的亮度、对比度、饱和度和色相。兼容的传统补间还会保留这些参数的变化。
- 动画模式可将带位图填充的形状保留为 SVG，也能保留多样式文本的文字和颜色。导入后请核对文字排版。

### 绘制与擦除

- 在「工具设置」中可分别切换「线段覆盖」与「填色覆盖」。两项设置只影响同一图层、同一段曝光内的绘制。开启「对象绘制」时，两项设置暂时禁用。
- 开启「线段覆盖」后，重描时只替换重合的部分，普通交叉处的两条线都会保留。用形状或笔刷画出不透明填色时，还会裁掉填色内部的旧线条。
- 「填色覆盖」默认开启。颜色和透明度相同的纯色区域可以合并，新笔画会裁掉下方与它重叠的其他颜色。想保留底色，可在下笔前关闭此项。
- 开启「单点橡皮擦」后，单击即可擦掉当前图层的一段线或一块填色，范围不受笔尖大小影响。擦掉外边线时，填色仍会保留。

### 场景视图缩放

- 在场景的正视、侧视、顶视和底视图中，滚轮会围绕视图中心平滑缩放。「基础绘制」仍以光标为缩放中心。
- 在 3D 透视视图中，滚动滚轮可平滑推近或拉远。按住 Ctrl 滚动可保持观察距离，只改变放大倍率。

### 问题修复

- 单独调整一段描边的线宽时，线条中心保持在原位。再拖动端点，填色仍会跟着变形。
- 两块填色共用顶点时，删除一侧的边线，另一侧的描边仍与填色相连。拖动共用顶点也会保留已经擦出的缺口。
- 用同色笔刷补画时，远处笔画交叠的部分会保留原来的叠放顺序，底色不会再露出来。
- 一笔跨过多块填色时，「填色覆盖」会裁掉笔画下方的异色部分。移开新笔画后，原来的颜色不会再从交叉处露出来。
- 导入 Flash 场景时，遮罩图形会留在遮罩层，不再重复出现在内容层。
- 同一帧里的多个 Flash 元件可以共用原图层。共享遮罩会保留关键帧和锁定状态，时间轴上可以展开遮罩查看受它影响的图层。
- 修复了元件旋转或缩放时，带细小轮廓的图形和短描边在个别帧消失的问题。
- 修复了场景播放时播放头停住，或播放头前进而画面停在原地的问题。

## Version 0.4.0

Import a Flash animation, record dialogue as you watch it and drag sound effects to the right frames before exporting your video with sound. You can also control how new lines and fills cover existing artwork and erase a segment or fill with one click.

### Multitrack dubbing

- Choose Control → Dubbing and Audio Tracks… and click Record to start at the playhead. Turn on Play existing tracks while recording to hear the other characters as you record your lines.
- Drag audio files onto a frame in the scene timeline. Drop several files together to start them on separate tracks at the same frame.
- Import mono or stereo PCM WAV and 32-bit float WAV files directly. MP3, FLAC, OGG, M4A and AAC use FFmpeg.
- Click a waveform to see the corresponding frame. Drag a clip along the timeline or between tracks, trim either end or split it at the playhead. Trimming and splitting keep the source audio intact.
- Each scene supports up to 64 tracks. Set the volume for each track, mute it or listen to it solo. Hiding the waveforms keeps the audio playing.
- After you click Apply in the dubbing editor, press Ctrl+Z in the scene to undo the entire session in one step.

### Playback, export and project compatibility

- Scene playback and looping use the current mix. Export the full mix as a mono WAV file or include audio from the selected frames in an MP4 or WebM video.
- Audio does not extend the scene. If the waveform runs past the last frame, extend the animation to the end of the clip before exporting the video.
- Audio is saved with the project. Anyone opening a project saved with audio tracks needs a version that supports dubbing.

### Flash animation import

- Choose Insert → Import Flash Animation… and select a .fla, .xfl or DOMDocument.xml file. The result opens in a new tab. Press Ctrl+S to save it as a V2D project.
- Import Flash Project now retries in animation mode for certain unsupported features. Both commands leave out the original audio and interactivity. Scripts never run.
- Convert older binary FLA files locally with JPEXS and Java. If a tool is missing, you can download it from the import dialog or use the Adobe conversion bridge.
- For complex shapes, the progress window shows how many paths have been processed in the current symbol, layer and frame. You can cancel during conversion.
- When a conversion needs review, click Flash import report in the status bar to see which features were approximated or skipped and where each issue first occurred.

### Flash artwork and timing

- If the Flash stage fits within the canvas limits, animation import preserves the stage size, artwork placement and any background colour set in the file.
- Animation import samples supported motion and shape tweens frame by frame. If a tween cannot be sampled, the importer can keep the original keys and hold each pose until the next key.
- Graphic symbols can play a specific range of frames, including in reverse. This preserves sequences such as mouth shapes and facial expressions.
- Both import modes preserve brightness, contrast, saturation and hue in Adjust Color filters. Compatible classic tweens animate these settings.
- Animation import can keep shapes with bitmap fills as SVG artwork. It can also preserve the content and colours of styled text. Check the text layout after import.

### Drawing and erasing

- Tool Settings now has separate Overwrite lines and Overwrite fills switches. They apply within the same layer and cel. Object Drawing disables both switches.
- Turn on Overwrite lines to replace only the part of a line you retrace. Crossing lines stay intact. Opaque fills drawn with a shape tool or brush also cut away the lines inside them.
- Overwrite fills is on by default. Matching solid fills can merge, and new paint cuts away other colours underneath. Turn it off before painting to keep the fills below.
- Turn on Point eraser to remove one segment or fill on the active layer with a click, regardless of tip size. Erase an outer edge and the fill stays in place.

### Scene navigation

- The wheel now zooms smoothly around the centre of the front, side, top and bottom scene views. In Basic Drawing, zoom stays centred on the pointer.
- In 3D perspective, scroll to move smoothly towards or away from the target. Hold Ctrl while scrolling to change magnification at a fixed distance.

### Bug fixes

- Changing the width of one edge keeps its centreline in place. Dragging an endpoint afterwards still reshapes the attached fill.
- When two filled regions share a vertex, deleting an edge on one side keeps the other outline attached. Dragging the shared vertex leaves the gap open.
- Extending a brush stroke with the same colour no longer brings hidden paint back into view at a distant crossing.
- With Overwrite fills on, a stroke that crosses many fills now cuts away the other colours underneath. Moving the new stroke away leaves the cuts visible.
- Flash scene masks now stay on their mask layers without appearing a second time on content layers.
- Multiple Flash symbols on the same frame can now stay on their original layer. Shared masks retain their keyframes and lock state. Expand a mask in the timeline to see which layers it clips.
- Fixed a problem that made shapes with tiny contours and short strokes disappear on some frames as a symbol rotated or changed scale.
- Fixed playback issues that could leave the playhead stuck or the scene frozen while the playhead advanced.
