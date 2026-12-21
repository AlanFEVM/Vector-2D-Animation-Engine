# 0.4.0 更新公告 / Release Notes

2026-12-16 · 相对 0.3.0 / Since 0.3.0

## 版本 0.4.0

可以在工程标签页之间复制图形和素材，用压感笔刷绘制线条，分别控制线条与填色的覆盖方式，也能单击擦除一段线或一块填色。导入 Flash 动画后，可以对着画面录制对白、按帧放置音效，再导出带声音的视频。场景和元件还可以导出为动态 WebP 或 PNG 序列。

### 工程标签页

- 同一窗口可打开多个工程。点击「+」新建工程，单击当前工程名即可重命名。
- 复制舞台选区后，可切换到另一工程粘贴，所用的元件、图片和 SVG 素材会一并导入。
- 在场景列表中右键可重命名或删除场景，删除后可撤销。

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

### 绘制与选择

- 在「基础绘制」中切换自由画布和元件画布，可新建空白元件，也可按 F8 从选区创建元件。
- 开启「对象绘制」后，每个形状、每一笔都独立成组，重叠时也能单独移动。
- 从绘图层最上方连续选中多个图形，按 Ctrl+G 成组。双击进入组内编辑，按 Page Up 返回上一级。
- 拖动选区时，原位会留下半透明的图像，方便对照移动前后的位置。

### 笔刷与数位笔

- 压感笔刷可分别调节笔压和运笔速度对粗细的影响，用「锥度」控制起笔和收笔处渐细的长度。
- 防抖和曲线平滑可单独调整，还能设置笔尖的圆度和角度。
- 普通笔刷、压感笔刷和混色笔刷可分别保存预设，在「笔尖 → 笔刷预设」中切换。

### 绘制与擦除

- 在「工具设置」中可分别切换「线段覆盖」与「填色覆盖」。两项设置只影响同一图层、同一段曝光内的绘制。开启「对象绘制」时，两项设置暂时禁用。
- 开启「线段覆盖」后，重描时只替换重合的部分，普通交叉处的两条线都会保留。用形状或笔刷画出不透明填色时，还会裁掉填色内部的旧线条。
- 「填色覆盖」默认开启。颜色和透明度相同的纯色区域可以合并，新笔画会裁掉下方与它重叠的其他颜色。想保留底色，可在下笔前关闭此项。
- 开启「单点橡皮擦」后，单击即可擦掉当前图层的一段线或一块填色，范围不受笔尖大小影响。擦掉外边线时，填色仍会保留。

### 图片与文本

- 按 Ctrl+B 打散图片后，可用框选或套索切出局部，单独移动或删除。切出的部分保留原图纹理和透明度。
- 图片超出画布时，右键选择「变换 → 位图适应画布」，即可按原比例缩小。
- 拖动文本框手柄可调整换行，字号保持不变。选中部分文字可单独换色，也可按段落设置对齐方式。

### 元件与遮罩

- 在「色彩效果」中调整元件实例的明度、色调和透明度，选择「高级」可分别调整各颜色通道。
- 可上下调整元件滤镜的顺序，拖动渐变色标改变位置，并为每个色标设置颜色和透明度。
- 嵌套元件中的多层遮罩可叠加生效。

### 图层组与父子关系

- 新图层插在当前图层上方，保留所属分组。选中被遮罩的图层时，新图层会插在整个遮罩组上方。
- 左右拖动图层组标签可调整舞台上的叠放顺序。在「全部」中折叠图层组，可只显示组内的当前图层。
- 「父子关系」栏的箭头由子层指向父层。选中图层后，通往各级父层的连线会高亮显示。

### 时间轴与播放

- 跨图层框选帧格，可批量转换成关键帧或空白关键帧。「清除帧」只清空所选内容，保留后续帧号。
- 在最后一段曝光之后选中目标帧，按 F5 即可将曝光延长到该帧，播放头留在原位。
- 时间轴上方同时显示秒数和帧号。开启循环后，拖动高亮条两端的箭头即可调整播放范围。

### 镜头与视差

- 每台相机可单独设置帧率。例如场景为 30 帧／秒时，镜头补间和微动可以按 60 帧／秒播放。
- 每段「2D 视差」以开启视差的关键帧为准。勾选「保持大小」后，调整图层深度可保留该帧的构图。
- 拖动深度图中的图层线，可在舞台和观察窗预览变化，按住 Shift 微调。

### 舞台与场景缩放

- 在「基础绘制」中，滚轮围绕光标平滑缩放。在场景的正视、侧视、顶视和底视图中，滚轮围绕视图中心平滑缩放。
- 在 3D 透视视图中，滚动滚轮可平滑推近或拉远。按住 Ctrl 滚动可保持观察距离，只改变放大倍率。

### 多轨配音

- 打开「控制 → 配音与音轨编辑器…」，点击「录音」即可用麦克风从播放头所在位置录制。勾选「录音时播放已有音轨」，可以听着其他角色的对白配音。
- 把音频文件拖到场景时间轴的目标帧。一次拖入多个文件时，每个文件各占一轨，从同一帧开始播放。
- 可直接导入单声道或双声道的 PCM WAV 和 32 位浮点 WAV。导入 MP3、FLAC、OGG、M4A 或 AAC 时使用 FFmpeg。
- 点击波形可查看对应画面。拖动片段可移动或换轨，拖动两端可裁切，也可在播放头处切分。裁切和切分都会保留原始音源。
- 每个场景最多可添加 64 条音轨。各轨可单独调整音量、静音或独奏。收起波形后，声音仍会播放。
- 点击「应用」后，回到场景按一次 Ctrl+Z 即可撤销本次在配音编辑器中的全部改动。

### 音频播放、导出与工程兼容性

- 播放或循环预览场景时都能听到当前混音。可将完整混音导出为单声道 WAV，也可将所选帧范围内的声音随画面一起导出为 MP4 或 WebM。
- 音频不会自动延长场景。如果波形超出最后一帧，请先把动画延长到片段结尾，再导出视频。
- 音频随工程一起保存。与他人共享带音轨的工程时，对方也需要使用支持配音的版本打开。

### 导出动画

- 在「文件 → 导出动画」中，可将当前场景或元件导出为 MP4、WebM、动态 WebP 或 PNG 序列。
- 可按画布或场景镜头取景，指定帧范围和分辨率，并选择是否包含画布背景。
- PNG 序列和动态 WebP 支持透明背景。导出像素画时，可选择无损 WebP 保留原色。
- PNG 序列可直接导出。导出视频或动态 WebP 时，可在导出窗口中选择 FFmpeg。

### 素材库与导入

- 在素材库中按住 Ctrl 或 Shift 多选素材，可一起拖到舞台上，也可批量设置标签。
- 多选元件后，可一次导出到同一目录，每个元件单独保存为 SVG 或 .V2DSymbol 文件。
- 元件文件会一并打包嵌套元件用到的图片和导入设置，换台电脑也能继续编辑。
- 以可编辑方式导入 Flash 工程时，支持的形状、文字和位图直接放在对应图层上，减少了额外生成的元件。

### 舞台与工作区

- 平移舞台或批量拖动图片时，减少了重复绘制。
- 绘图工具栏在舞台底部横排，窗口最大化后移到左侧竖排。点击末尾的按钮可打开素材库。
- 检查器各分区可单独折叠。
- 点击右上角齿轮打开设置，在「外观」中可预览工作区颜色，调整原位编辑元件时的遮罩不透明度。

### 修复 · 场景与元件

- 切换场景再回来时，播放头会停在原来的帧，之前的编辑也能按顺序撤销和重做。
- 从场景面板添加实例后，可以撤销这次添加。新实例会在视图中央错开放置并自动选中。
- 单击实例列表中的一项，舞台和检查器会同步选中对应实例。
- 删除当前元件后再撤销，可以找回原元件、实例和时间轴，并继续撤销删除前的编辑。
- 复制带有绘图组的元件后，可以单独编辑副本中的图形。
- 多选元件实例后只改帧率，原来的播放方式和停留帧会分别保留。停留帧的编号也与时间轴一致了。
- 对元件实例使用「恢复原始大小」时，只将缩放恢复到 100%，保留原来的旋转和倾斜。
- 连续拖动元件锚点时，每次松手记为一步，撤销可以准确回到上一次的位置。
- 修复了元件旋转或缩放时，带细小轮廓的图形和短描边在个别帧消失的问题。

### 修复 · 时间轴与播放

- 修复了场景播放时播放头停住，或播放头前进而画面停在原地的问题。
- 在时间轴上选中几段不相连的帧后，点击中间的空隙不会再误拖其他帧。
- 在时间轴远处插入普通帧时，会保留自定义播放范围和选中的目标帧。
- 粘贴相机帧或重做相机帧的移动后，原来的取景设置会保留。
- 快速滚动时间轴时，帧格不再残留旧画面。连续拖动播放头时，帧数显示也不再左右跳动。

### 修复 · 绘制与选择

- 单独调整一段描边的线宽时，线条中心保持在原位。再拖动端点，填色仍会跟着变形。
- 两块填色共用顶点时，删除一侧的边线，另一侧的描边仍与填色相连。拖动共用顶点也会保留已经擦出的缺口。
- 用同色笔刷补画时，远处笔画交叠的部分会保留原来的叠放顺序，底色不会再露出来。
- 一笔跨过多块填色时，「填色覆盖」会裁掉笔画下方的异色部分。移开新笔画后，原来的颜色不会再从交叉处露出来。
- 多选对象的描边宽度或透明度不同时，检查器会标出差异，避免把主选对象的数值当作共同值。
- 用黑箭头拖动已选图形的边缘时，可以直接移动选区，避免误把边缘拉弯。
- 拖动线段端点时，附近的虚拟交点不再抢先被选中。
- 框选切开曲线或切换画布后，旧的控制柄会消失，避免误改其他线段。
- 在场景中框选并删除部分笔迹后，再次框选时已删除的部分不会重新出现。
- 切换选区或缩放舞台后，填色和描边的选中高亮会按当前范围和线宽刷新。
- 线宽不同的描边在交点处分开后，各段会保留原来的粗细、颜色和样式。
- 旋转三角形、多边形或星形后，变形框会贴合实际顶点。

### 修复 · 数位笔、橡皮擦与文本

- 使用数位笔时，普通笔刷和压感笔刷能及时显示起笔和收笔，抬笔后也不会多画一笔。
- 画长线时，已画出的线条不再随笔尖来回摆动，停笔时最后一段也能及时刷新。
- 用压感笔刷绘制半透明纯色笔迹时，同一笔内的重叠部分不再意外变深。
- 沿曲线连续擦除时，橡皮擦经过的地方不再留下断续的小块。
- 进入或退出文字编辑时，文本框的位置、尺寸、行距和换行位置会与舞台显示一致。
- 编辑舞台文字时，按 Ctrl+Z 会先撤销刚输入或删除的文字。

### 修复 · 图片、SVG 与遮罩

- 位图经过倾斜、镜像或自由变形后，可以在画面显示的位置准确点选。
- 移动打散后的部分图片时，其余部分会留在原位，切口处的半透明像素也不会重复叠加。
- 连续变形大图或切换场景时，较早生成的图片预览不会再覆盖新结果。
- 缩放场景或切到透视视图时，SVG 元件能完整显示。连续平移画面后也不再留下残影。
- 点击遮罩孔洞或被遮住的区域时，可以选中下方可见的对象。前方锁定的元件和图层也不会挡住点选。
- 遮罩处于空白帧时，导出的 SVG 不再露出被遮住的内容。
- 重新打开工程后，共用同一遮罩的图层仍能正确显示。开启洋葱皮时，各帧的遮罩也不会互相干扰。
- 同一元件多次出现在画面中时，导出 SVG 后各实例会使用自己的遮罩，避免互相裁切。

### 修复 · Flash 导入

- 导入 Flash 场景时，遮罩图形会留在遮罩层，不再重复出现在内容层。
- 同一帧里的多个 Flash 元件可以共用原图层。共享遮罩会保留关键帧和锁定状态，时间轴上可以展开遮罩查看受它影响的图层。
- 导入 Flash 工程时，替代字体的行高不同也能显示原本会消失的短文本。
- 导入 Flash 工程时，重复引用同一库元件不会再生成多份副本，已嵌入的位图也不会被旧的同名原图替换。
- 导入带文件夹的 Flash 图层时，子图层会继承原有的隐藏、锁定和轮廓设置。

### 修复 · 镜头、视差与导出

- 切到实验性 3D 时，舞台不再偶尔变空。切回 2D 后会恢复场景正视图。
- 重置相机变换时只重置位置和旋转，保留镜头参数、画幅比例和视差设置。
- 镜头移动或视差露出画布外区域时，纯色背景会铺满取景框、观察窗和带背景的导出画面。
- 多条图层深度线重叠时，可以分别选中并调整。
- 导出时遇到同名视频被占用，已编码的视频会另存为带编号的副本，完成后可查看实际保存位置。

### 修复 · 素材库与背景

- 在素材库中右键点击已选素材或刷新列表时，会保留多选和滚动位置，批量操作会处理整个选区。
- 取消批量导入图片时，已经读取的图片不会自动放到舞台上。
- 从素材库一次拖出多个素材时，会按列表顺序放在鼠标松开的位置。
- 展开图片高级设置时，面板会停在当前滚动位置。输入裁剪尺寸时，锁定的宽高比和预览缩放也会保留。
- 选择大图作为场景背景时，窗口仍可操作。连续换图时只显示最后选中的背景。

### 修复 · 工作区与设置

- 在取色窗口按 Esc 会恢复原来的颜色，滤镜的预览颜色也能正确取消。
- 取消设置时会还原预览前的主题。保存失败时窗口会保留已填的内容，方便修改后重试。
- 录入无效的快捷键后，点击「应用」不会再误用上一次输入的组合键。
- 滚动检查器时，鼠标经过数值框不会误改数值。按 Esc 可恢复原值，输入无效或超出范围的数字时会显示提示。
- 按 Tab 切换输入框时，面板会滚动到当前输入框。再次点击「对象」也能保留浏览位置。
- 修复了轻拨滚轮时面板偶尔不滚动，以及拖动滚动条中断后滑块仍跟着鼠标移动的问题。
- 小屏幕上可完整查看设置窗口和较长的错误信息。提高显示缩放比例后，窗口按钮和帧数也能完整显示。
- 打开素材库或调整窗口大小时，底部工具栏和弹出的工具菜单不再被遮住或截断。
- 层级列表较长时，可以继续查看后面的对象。定位到列表范围外的对象时，列表会自动展开到对应位置。

## Version 0.4.0

Copy artwork and assets between project tabs, draw with a pressure-sensitive brush, control how lines and fills overlap, and erase a segment or fill with one click. Import a Flash animation, record dialogue as you watch it and place sound effects on the timeline before exporting a video with sound. You can also export scenes and symbols as animated WebP files or PNG sequences.

### Project tabs

- Open several projects in one window. Click + to start a project or click the active tab’s name to rename it.
- Copy a selection on the Stage and paste it into another project. The symbols, images and SVG assets it uses come with it.
- Right-click a scene in the scene list to rename or delete it. You can undo a deletion.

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

### Drawing and selection

- Switch between Free Canvas and Symbol Canvas in Basic Drawing. Start with a blank symbol or create one from a selection with F8.
- Turn on Object Drawing to keep each new shape or brush stroke in its own group, even where it overlaps other artwork.
- Select consecutive shapes at the top of a drawing layer and press Ctrl+G to group them. Double-click to edit the group and press Page Up to return.
- When you drag a selection, a faint copy stays at the starting point so you can compare positions.

### Brushes and pen input

- Adjust how pen pressure and drawing speed affect stroke width. You can also taper the start and end of a stroke.
- Pressure Brush now has separate controls for stabilisation, curve smoothing, tip roundness and angle.
- Save named presets for Brush, Pressure Brush and Mixing Brush, then apply them from the Brush Tip panel.

### Drawing and erasing

- Tool Settings now has separate Overwrite lines and Overwrite fills switches. They apply within the same layer and cel. Object Drawing disables both switches.
- Turn on Overwrite lines to replace only the part of a line you retrace. Crossing lines stay intact. Opaque fills drawn with a shape tool or brush also cut away the lines inside them.
- Overwrite fills is on by default. Matching solid fills can merge, and new paint cuts away other colours underneath. Turn it off before painting to keep the fills below.
- Turn on Point eraser to remove one segment or fill on the active layer with a click, regardless of tip size. Erase an outer edge and the fill stays in place.

### Images and text

- Break apart an image with Ctrl+B, then use the marquee or lasso to move or delete part of it. The pieces keep their texture and transparency.
- Use Transform → Fit Bitmap to Canvas to scale down an oversized image while keeping its proportions.
- Drag a text box handle to reflow the text at the same font size. Change the colour of selected characters or set alignment by paragraph.

### Symbols and masks

- Adjust brightness, tint and alpha for a symbol instance, or use Advanced to fine-tune individual colour channels.
- Reorder filters on a symbol and drag gradient stops to adjust their positions. Each stop has its own colour and opacity.
- Nested masks now work together inside symbols.

### Layer groups and parent links

- New layers appear above the current layer in the same group. Adding a layer above masked artwork keeps the mask and its contents together.
- Drag group tabs to change the stacking order on the Stage. In the All tab, collapse a group to show just its current layer.
- Arrows in the Parent links column point from child to parent. Select a layer to highlight the links to all its parents.

### Timeline and playback

- Select frames across several tracks to convert them to keyframes or blank keyframes. Clear Frames removes the contents without shifting later frames.
- Select a cell beyond the last exposure and press F5 to extend it to that frame. The playhead stays in place.
- The timeline shows seconds above frame numbers. Turn on looping and drag either end of the highlighted bar to set the playback range.

### Camera and parallax

- Set a frame rate for each camera. A camera can play tweens and handheld motion at 60 fps in a 30 fps scene.
- Each 2D parallax section takes its framing from the keyframe where you enable it. Turn on Keep Size to preserve that composition as you adjust layer depths.
- Drag a depth line to preview the result on the Stage and in the camera monitor. Hold Shift for finer adjustments.

### Stage and scene navigation

- In Basic Drawing, the wheel zooms smoothly around the pointer. In front, side, top and bottom scene views, it zooms smoothly around the centre of the view.
- In 3D perspective, scroll to move smoothly towards or away from the target. Hold Ctrl while scrolling to change magnification at a fixed distance.

### Multitrack dubbing

- Choose Control → Dubbing and Audio Tracks… and click Record to start at the playhead. Turn on Play existing tracks while recording to hear the other characters as you record your lines.
- Drag audio files onto a frame in the scene timeline. Drop several files together to start them on separate tracks at the same frame.
- Import mono or stereo PCM WAV and 32-bit float WAV files directly. MP3, FLAC, OGG, M4A and AAC use FFmpeg.
- Click a waveform to see the corresponding frame. Drag a clip along the timeline or between tracks, trim either end or split it at the playhead. Trimming and splitting keep the source audio intact.
- Each scene supports up to 64 tracks. Set the volume for each track, mute it or listen to it solo. Hiding the waveforms keeps the audio playing.
- After you click Apply in the dubbing editor, press Ctrl+Z in the scene to undo the entire session in one step.

### Audio playback, export and project compatibility

- Scene playback and looping use the current mix. Export the full mix as a mono WAV file or include audio from the selected frames in an MP4 or WebM video.
- Audio does not extend the scene. If the waveform runs past the last frame, extend the animation to the end of the clip before exporting the video.
- Audio is saved with the project. Anyone opening a project saved with audio tracks needs a version that supports dubbing.

### Animation export

- Choose File → Export Animation to save the current scene or symbol as MP4, WebM, animated WebP or a PNG sequence.
- Use the canvas or a scene camera for framing, choose a frame range and resolution, and decide whether to include the background.
- PNG sequences and animated WebP support transparency. Choose lossless WebP to preserve the colours of pixel art.
- PNG sequences export directly. For video and animated WebP, you can select FFmpeg in the export dialog.

### Vault and imports

- Use Ctrl or Shift to select several assets in the Vault. Drag them onto the Stage together or assign tags to the whole selection.
- Select several symbols to export them as separate SVG or .V2DSymbol files in one folder.
- Symbol files now include images used by nested symbols, along with their import settings.
- Editable Flash imports keep supported shapes, text and bitmaps on their layers, with fewer extra symbols in the Vault.

### Stage and workspace

- The Stage redraws less of the scene when you pan or move several images at once.
- The drawing toolbar sits below the Stage and moves to the left when you maximise the window. The Vault button is at the end of the toolbar.
- You can collapse Inspector sections independently.
- Click the gear in the upper right to open Settings. Under Appearance, preview the workspace colour and adjust the overlay opacity for in-place symbol editing.

### Fixes · Scenes and symbols

- Switching scenes now preserves the playhead position and the order of edits for Undo and Redo.
- You can now undo adding an instance from the Scene panel. New instances appear near the centre of the view, offset from one another and selected.
- Clicking an instance in the list now selects the same instance on the Stage and in the Inspector.
- Undoing the deletion of the active symbol now restores the symbol, its instances and its timeline, along with the earlier undo history.
- Duplicating a symbol that contains drawing groups now lets you edit the copied artwork independently.
- Changing the frame rate of several instances now preserves each playback mode and hold frame. Hold frame numbers now match the timeline.
- Restore original size now resets a symbol instance’s scale to 100% while preserving rotation and skew.
- Each drag of a symbol anchor now counts as one edit. Undo restores the position before that drag.
- Fixed a problem that made shapes with tiny contours and short strokes disappear on some frames as a symbol rotated or changed scale.

### Fixes · Timeline and playback

- Fixed playback issues that could leave the playhead stuck or the scene frozen while the playhead advanced.
- Clicking a gap between separate frame selections no longer starts dragging unrelated frames.
- Inserting a frame farther along the timeline now preserves the custom playback range and the selected target frame.
- Pasting camera frames or redoing a camera frame move now preserves the framing settings.
- Fast timeline scrolling no longer leaves stale frame cells, and the frame readout stays in place as you scrub.

### Fixes · Drawing and selection

- Changing the width of one edge keeps its centreline in place. Dragging an endpoint afterwards still reshapes the attached fill.
- When two filled regions share a vertex, deleting an edge on one side keeps the other outline attached. Dragging the shared vertex leaves the gap open.
- Extending a brush stroke with the same colour no longer brings hidden paint back into view at a distant crossing.
- With Overwrite fills on, a stroke that crosses many fills now cuts away the other colours underneath. Moving the new stroke away leaves the cuts visible.
- The Inspector now shows mixed stroke widths and opacities when the selected objects have different values.
- Dragging the edge of selected artwork with the black arrow now moves the selection without bending the edge.
- Dragging a line endpoint now targets the nearby anchor even when a virtual intersection is close by.
- Splitting curves with a marquee or switching canvases now clears old handles so they cannot affect other segments.
- After you delete part of a stroke in a scene, drawing another marquee no longer brings the deleted part back.
- Changing the selection or zoom now updates the fill highlight and the width of highlighted strokes.
- When strokes of different widths split at an intersection, each piece keeps its original width, colour and style.
- Transform bounds now follow the vertices of rotated triangles, polygons and stars.

### Fixes · Pen input, erasing and text

- Brush and Pressure Brush now show the start and end of a pen stroke promptly and avoid a duplicate stroke on pen lift.
- Earlier parts of a long stroke now stay steady as you draw. The last segment refreshes when the pen stops.
- The preview of a translucent solid-colour Pressure Brush stroke no longer darkens where it overlaps itself.
- The eraser now clears a continuous path around curves without leaving small patches behind.
- Text boxes now keep their position, size, line spacing and wrapping when you start or finish editing on the Stage.
- While editing text on the Stage, Ctrl+Z now undoes typing or deletion in the text box first.

### Fixes · Images, SVG and masks

- Skewed, mirrored and warped bitmaps can now be selected where they appear on the Stage.
- Moving part of a broken-apart image now leaves the rest in place and avoids doubling up translucent pixels along the cut.
- When you reshape a large image repeatedly or switch scenes, an older preview can no longer replace the latest result.
- SVG symbols now display in full when zooming or using perspective. Repeated panning no longer leaves trails.
- You can now select visible objects through mask holes and hidden areas. Locked symbols and layers in front no longer intercept clicks.
- Exporting an SVG on a blank mask frame now keeps the masked artwork hidden.
- Layers sharing a mask now retain their mask links after reopening a project. Onion skin masks stay within their own frames.
- When the same symbol appears several times in an SVG export, each instance now uses its own mask without clipping the others.

### Fixes · Flash import

- Flash scene masks now stay on their mask layers without appearing a second time on content layers.
- Multiple Flash symbols on the same frame can now stay on their original layer. Shared masks retain their keyframes and lock state. Expand a mask in the timeline to see which layers it clips.
- Short text in imported Flash projects now stays visible when a substitute font has a different line height.
- Repeated references to a Flash library symbol now share one definition. An older source image no longer replaces the embedded bitmap.
- Imported Flash layers now respect the visibility, locking and outline settings of their parent folders.

### Fixes · Camera, parallax and export

- Switching to experimental 3D no longer leaves the Stage blank. Returning to 2D restores the front view.
- Reset Camera Transform now resets only position and rotation, preserving lens settings, aspect ratio and parallax.
- When camera motion or parallax reveals the area outside the canvas, a solid background now fills the camera view, monitor and exports that include the background.
- Overlapping layer depth lines can now be selected and adjusted individually.
- If a video with the same name is in use, the encoded video is saved with a numbered filename and the final path is shown.

### Fixes · Vault and backgrounds

- Right-clicking a selected asset or refreshing the Vault now keeps the selection and scroll position. Batch commands apply to the whole selection.
- Cancelling a batch image import no longer places the images already read onto the Stage automatically.
- Dragging several assets from the Vault now places them at the drop point in list order.
- Expanding advanced image settings now keeps the panel in place. Entering crop dimensions preserves the locked aspect ratio and preview zoom.
- The window stays responsive while a large background image loads. If you change images, only the latest choice appears.

### Fixes · Workspace and settings

- Pressing Esc in the colour picker now restores the original colour, including filter colour previews.
- Cancelling Settings now restores the original theme. If saving fails, the window keeps your edits so you can retry.
- Applying an invalid shortcut no longer assigns the previous valid key combination.
- Scrolling the Inspector no longer changes numeric values under the pointer. Esc restores the original value, and invalid or out-of-range entries show an error.
- Tab now scrolls the focused field into view. Clicking the active Object tab again keeps your scroll position.
- Small wheel movements now scroll panels reliably. An interrupted scrollbar drag no longer leaves the thumb following the pointer.
- Settings and long error messages now fit on smaller screens. Window buttons and frame numbers stay visible at higher display scales.
- Opening the Vault or resizing the window no longer covers the bottom toolbar or cuts off its flyout menus.
- Long hierarchy lists now let you reach the remaining objects and expand to reveal an object selected beyond the current page.
