# Vector 2D Animation Engine 用户指南

数值框中按 Ctrl+Z 会先取消未提交的输入。按 Enter 或离开输入框提交后，工程属性的改动可按编辑顺序撤销。网格间距和角度步长也参与这一顺序。例如画完笔刷再调整网格间距，第一次撤销恢复间距，第二次撤销移除笔画。窄窗口的吸附菜单使用相同的撤销历史。

In a numeric field, Ctrl+Z first discards uncommitted input. Press Enter or leave the field to commit. Project property edits, grid spacing, and the snap angle step can then be undone in edit order. If you draw a stroke and change the grid spacing, the first Undo restores the spacing and the second removes the stroke. The compact Snap menu uses the same history.

时间轴切到“全部”标签后，右键普通图层可选择“折叠图层组”，收起同一标签组的其他图层，保留当前图层并以“组名 ▸ 图层名”标示入口。右键选择“展开图层组”或点击该行左侧折叠箭头可恢复。折叠仅影响“全部”列表，具体标签内仍正常显示，不改变舞台可见性、内容或图层顺序；状态保留到重新绑定时间轴。

In the timeline's All tab, right-click a layer and choose Collapse Layer Group to hide other rows in its tab group. The current layer remains as “group ▸ layer”. Choose Expand Layer Group or click its disclosure arrow to reopen it. This only affects the All list; individual tabs, Stage visibility, content and layer order remain unchanged. The state lasts until the timeline is rebound.

开发维护 Wiki 配图时，可使用[离屏配图导出脚本](WIKI_IMAGES.md)，按指定主题、工作区背景色和控件生成图片，无需截取正在运行的编辑器窗口。

二维舞台移动对象、自由变换移动及非投影实例移动时，原位保留 25% 不透明度的参考图像，并先于移动内容绘制，避免原位反馈覆盖移动对象。时间轴分组、帧选区移动与分组排序对话框保留淡化的源位提示；素材树仅在移动落点有效时淡化源节点（含展开的子节点），复制拖入不淡化源素材。放下或取消后恢复正常显示。三维／参考投影仍使用原有空间拖动反馈，不套用二维快照。
2D object moves, Free Transform translation and non-projected instance moves retain a 25%-opacity origin reference beneath the moving content. Timeline group and frame-selection moves and the group-order dialog retain faded source cues. The asset tree fades the source subtree only for a valid move target, not for copy placement. Drop or cancellation restores normal display. 3D/reference projections retain their spatial feedback rather than using 2D snapshots.

面向创作者的操作入门请阅读 [中文图文使用手册（HTML）](manual/index.html)，包含实机截图、绘制与动画步骤，以及可离线传递的单文件版本。

打开本地百科词条后，使用“普通编辑”修改排版后的正文，或使用“源码编辑”修改 Markdown。两种模式都支持预览；保存后更新本地词条和搜索索引。 / In the local wiki, edit the formatted article or its Markdown source, preview it, and save to update the article and search index.

百科的工作区介绍在简介下方显示本页目录和工作区、启动画面两张配图；目录可收起，配图可点击在当前页放大，支持切换实际大小与适应窗口、打开原图；按 Esc、点击关闭或遮罩返回正文，并保留阅读位置。 / The wiki workspace article shows a collapsible table of contents and two images below its introduction: the workspace and startup screen. Click an article figure to preview it in place, switch between actual size and fit, or open the original. Press Esc, use Close, or click the backdrop to return without losing your reading position.

手册右上角的“机制百科”可打开本地百科预览，首页包含项目来历与定位介绍、作者与贡献信息、社区入口和搜索；启动方式见 [百科说明](encyclopedia/README.md)。已有工作区、工具和常用操作的说明，部分条目仍在补充。
The manual's top-right Wiki link opens the local encyclopedia preview. Its homepage contains the project origin and positioning, author and contribution information, community entry points and search. See the [preview instructions](encyclopedia/README.md) to start it. The workspace, tools and workflow articles are available. Some sections are still in progress.

百科左侧“常用页面”分为工作区与界面、工具、素材与绘制、时间轴与动画、发布、场景问题六区；各区按主题逐步补充操作说明。工作区介绍与中英文切换归入“工作区与界面”。常用页面、社区和作者与项目分别滚动。 / The wiki's Common Pages navigation has six sections: Workspaces and Interface, Tools, Assets and Drawing, Timeline and Animation, Publishing, and Scene Questions. Coverage varies by topic. Workspace introductions and language switching belong to Workspaces and Interface. Common Pages, Community, and Author and Project scroll independently.

开启“吸附”和“紧贴”后，绘制线段或拖动线段端点时，会轻吸附到水平、15°、30°、45°、60°、垂直及其镜像方向。角度偏差不超过 4° 且端点修正距离在当前屏幕吸附容差内时才生效，远离目标方向后自由绘制；拖动端点以线段另一端为基准。对象／辅助线吸附与 C 键端点连接优先，Shift 或显式角度吸附仍按角度步长约束。
With Snap and Tight Fit enabled, line drawing and endpoint drags gently snap to horizontal, 15°, 30°, 45°, 60°, vertical and mirrored directions. Both a 4° angular limit and the current screen tolerance apply. Endpoint drags use the opposite endpoint as origin. Object/guide snapping and C endpoint connection take priority; Shift and explicit angle snapping retain the configured angle step.

吸附升级：开启顶部“吸附”总开关后，“紧贴”在移动时比较选中内容整体的可见边界，使边缘贴合；“对齐”比较边缘与中心，横纵方向独立求解，并可匹配同一行／列中的等距和连续重复间距。多选拖动使用整体位移，内部相对位置保持不变。基础绘图中的绘制点、节点和自由变换移动／缩放也可吸附到标尺辅助线与已设置画布的边缘、中心；二维场景前视中的实例移动支持边界、中心和间距对齐。三维及其他参考视图继续使用原有空间吸附，避免将深度压到二维。

右键顶部“吸附”“紧贴”或“对齐”按钮，可分别设置辅助线、画布和等距选项，并选择 4／8／12／16 逻辑像素的容差（默认 8，按 DPI 换算）。轴向目标在 1.5 倍容差外脱离，减少临近目标抖动。命中关系以偏好设置的高亮色参考线显示，等距显示两段间距和 px 数值；松手、取消、切换编辑上下文或离开空闲舞台后清除参考线。普通对齐调整位置，C 键端点连接仍使用既有连接规则。

选中内容后，在舞台右键菜单“对齐与分布”中使用六向对齐、水平／垂直等间距分布。对齐基准可选择“选择范围”“主选对象”或“画布”；主选对象为当前主要选中项，对齐时保持原位。分布要求至少三个对象，以选择范围或画布为跨度，比较对象之间的空隙而非中心距离。每次命令形成一次撤销；局部填色／描边先按既有规则实体化，再执行编辑与局部拓扑整理。混合本地图形与嵌套实例的对齐命令暂不提供。

Snapping: Tight Fit compares the moved selection's visual edges; Align independently matches edges and centers on both axes, equal gaps between neighbours, and repeated gaps in the same row or column. Multi-selection movement preserves internal offsets. Basic Drawing points and Free Transform move/resize can snap to ruler guides and configured canvas edges/center; front-view 2D scene instances support layout snapping while other spatial views retain constrained 3D snapping. Right-click Snap, Tight Fit or Align for guide/canvas/spacing options and 4/8/12/16 logical-pixel tolerance (default 8, DPI-scaled). Axis targets release beyond 1.5 times the tolerance. Accent-colour guides show the relationship and matched gaps in pixels. C endpoint connection keeps its existing meaning. Stage context menu > Align and distribute offers six alignments and equal horizontal/vertical gaps, relative to selection, primary selected object, or canvas. Distribution requires three objects and a selection/canvas span; a key object stays fixed during alignment. Commands create one undo entry. Mixed local-object and nested-instance layout commands are currently unavailable.

按住 `Ctrl` 在已有辅助线上拖动，可重新定位辅助线；拖到任一可见标尺上松手则删除。按 `Esc` 或在画布外松手会取消移动并保留原线。
Hold `Ctrl` and drag an existing guide to reposition it. Release on either visible ruler to delete it; press `Esc` or release outside the canvas to cancel and retain the original.

从顶部标尺向画布拖动可创建水平辅助线，从右侧标尺拖动可创建垂直辅助线；在画布内松开鼠标放置，拖回标尺或移出画布松开则取消。辅助线使用偏好设置的高亮色系，保存于所属场景、元件或开放画布，保存工程后重新打开仍保留。场景辅助线位于 Z=0 平面，不参与作品导出。
Drag from the top ruler into the canvas to place a horizontal guide, or from the right ruler to place a vertical guide. Release inside the canvas to place; release outside or back on the ruler to cancel. Guides follow the preference highlight colour and persist with their scene, symbol, or open canvas when the project is saved. Scene guides lie on Z=0 and are excluded from artwork export.

舞台顶部和右侧默认显示像素标尺。点击右上角灰色方块中的三个点，可选择像素（px）、毫米（mm）、厘米（cm）、英寸（in）或隐藏标尺。隐藏后，顶部网格设置右侧会出现尺子图标。点击图标并选择单位即可重新开启标尺，图标随即收起。刻度随舞台缩放和平移更新（包括“场景与动画”中的拖拽视图），零点对应舞台坐标原点。毫米、厘米与英寸采用固定 96 px/in 换算，不表示显示器上的实际物理尺寸。标尺是当前视图辅助，不写入工程文件。
Pixel rulers appear along the top and right edges of the Stage by default. Click the three dots in the grey square at the top right to choose pixels, millimetres, centimetres, inches, or Hide rulers. A ruler icon appears beside the grid settings only while rulers are hidden. Click it and select a unit to show the rulers again. Ticks follow zoom and pan, with zero at the Stage origin. Physical units use a fixed 96 px/in conversion, not the monitor's physical dimensions. Rulers are view aids and are not saved in the project.

对象页的图片参数按相机式标题分为“源文件”和“图片导入设置”，两区可独立收起并在切换选区后保留展开状态，“图片导入设置”默认收起；展开可查看当前资产是否裁剪、裁剪像素范围以及水平／垂直翻转状态，这些信息沿用资产已有的工程保存记录。单选图片时，对象摘要只保留对象、图层与等比预览，不再显示几何原子数和绘制对象总数；显示模式选择框和设置按钮沿用原有资产编辑入口。底部“位置和大小”的标题左侧有折叠箭头，悬停标题可查看编辑范围。X、Y、宽度、高度及旋转使用常显数值框，支持点击输入、横向拖动和键盘微调。图片预览、颜色控件及数值编辑的提交／撤销流程不变。

On the Object page, image properties use camera-style independent Source file and Image Import Settings disclosures, retaining their state across selection changes. Image Import Settings starts collapsed and shows the asset's saved crop state, crop pixel bounds and horizontal/vertical flip flags when expanded. A single-image summary retains object identity, layer and aspect-fit preview while hiding geometry-atom and total-object counts. Display mode and the settings button retain their existing asset-editing commands. Use the arrow on the left of Position and Size to toggle the section. Hover over the heading to see the editing scope. The X, Y, width, height and rotation fields stay visible while expanded and support typing, horizontal scrubbing and keyboard stepping. Image previews, colour controls and numeric commit/undo behaviour are unchanged.

属性检查器的灯光参数分为基础、光照、变换和阴影，空间材质分为表面与阴影，元件实例分为播放、源锚点和外观；文档面板中的工程、图层与画布也可独立折叠。收起只隐藏参数并释放面板高度，不修改数值或启用状态。非定格播放时隐藏定格帧字段，切回定格后保留原值；材质面板高度随 DPI 换算。颜色控件与颜色逻辑保持不变。点击分组标题后焦点移到对应折叠按钮；元件实例面板的 Tab 导航遵循从上到下的分组与字段顺序。

Inspector sections collapse independently: lights group basic, lighting, transform and shadows; spatial materials group surface and shadows; symbol instances group playback, source anchor and appearance; document project, layer and canvas sections also collapse independently. Collapsing only hides fields and releases their layout space without changing values or enablement. The hold-frame field is hidden outside Hold Frame mode and retains its value. Material panel height scales with DPI. Colour controls and colour behaviour are unchanged. Clicking a section title focuses its disclosure button; Tab navigation in the symbol instance panel follows the visual section and field order.

本文档描述当前代码对应的操作行为，重点说明工作流、交互规则和排查方法。具体版本的新增、修复和兼容性差异请查看[文档索引](README.md)中的 Release History。

框选完成时，画布先呈现选择结果，检查器在该帧呈现后的界面消息中同步刷新，避免复杂曲线的属性面板阻塞首次选择反馈；几何拆分、选区、材质和单步撤销语义保持不变。

After a marquee selection, the canvas presents the selection before refreshing the inspector on the following UI message. Complex-curve properties do not block the first selection frame; geometry splitting, selection, materials and single-step undo are unchanged.

带有大量重复贴图的场景会在同一次高亮遮挡计算中复用素材查询结果，减少松开框选后等待高亮的时间。

Scenes with repeated textures reuse image asset lookups within each highlight occlusion calculation, reducing the delay between releasing the marquee and seeing the selection.

位图经过倾斜、镜像或自由变形后，选择命中会按相同的图像映射还原坐标，避免可见图像与可点击区域错位。

位图的直线仿射倾斜、镜像及其后续移动和缩放可直接使用 Direct2D 绘制共享原图，避免每次交互重新烘焙像素。实际帧率取决于图片数量、像素尺寸、可见范围及设备。

Straight affine bitmap skew, mirroring, and subsequent movement or scaling can draw the shared source directly with Direct2D, avoiding pixel baking on each interaction. Frame rate depends on image count, pixel dimensions, visible area, and hardware.

选中图片后可执行“打散”，将其转为保留原图纹理的可编辑填充。使用矩形框选或套索切出局部后，可单独移动或删除该区域；透明度、孔洞和原图纹理坐标随区域保留，支持撤销及保存后重新打开。打散后按原始填色参与选择：黑箭头以雪花点纹覆盖实际裁剪区域并保留孔洞，不显示整体图片选框；穿过式框选或套索沿选区边界切分，只选中框内部分。此反馈跟随“设置 > 选择与编辑”的箭头角色交换，未编辑就取消选区会恢复临时切分。倾斜、镜像等仿射变换后的图片也可局部切分；曲线或折叠包络目前仍按完整对象选择。

Break Apart converts a selected bitmap into an editable fill retaining the source texture. Rectangle and lasso selections can detach regions for independent movement or deletion, preserving transparency, holes and texture coordinates through undo and Save/Open. Broken-apart images use raw-fill selection: the object-role arrow stipples the clipped region, preserves holes and replaces the image selection box. Crossing marquee and lasso cut along selection edges and select only the inside. Feedback follows the configured arrow roles; canceling an unedited selection restores temporary cuts. Partial splitting also supports affine skew and mirroring; curved or folded envelopes currently retain whole-object selection.

已打散图片还可被同图层、同 Cel 内未锁定的原始描边、填色或其他已打散图片切出分区。点击分区只显示该区域的雪花，拖动或删除时才拆离为保留原图纹理映射的独立片段；相交对象保持独立。倾斜和镜像后的分区仍按原图坐标保留纹理。未打散图片、整体 SVG、文字、组和元件实例不作为这类切割对象；曲线／折叠图片包络仍不支持相交分区。

Broken-apart images can also be partitioned by unlocked raw strokes, fills, or other broken-apart images in the same layer and cel. Clicking stipples only that region; moving or deleting materializes independent fragments retaining the source texture mapping. The intersecting object remains independent. Skew and reflection preserve source texture coordinates. Intact images, whole SVGs, text, groups and symbol instances do not act as these cutters; curved or folded image envelopes still do not support intersection partitions.

畸变结果缓存按像素字节预算及最近使用顺序回收，小图片不会仅因超过 32 张就逐帧重新烘焙。相机平移和缩放复用未改变图片的结果；编辑图片、替换资源或切换场景时按对应内容更新缓存。

Distortion results are retained within a pixel-byte budget and evicted in least-recently-used order. More than 32 small images no longer force rebaking on every frame. Camera pan and zoom reuse unchanged results; image edits, asset replacement and scene binding update the relevant caches.

曲线扭曲大图的原始精度烘焙在后台逐张完成，避免松手后的首帧同步等待。计算期间沿用视口畸变绘制，完成后自动刷新为原始精度结果；继续编辑或切换场景会取消或丢弃过期结果。离屏输出仍同步生成最终像素。

Large curved bitmap warps bake at native precision one at a time in the background. The viewport distortion renderer remains visible until the completed native result refreshes the view. Further edits or scene changes cancel or discard stale work. Offscreen output still generates final pixels synchronously.

在支持硬件加速的二维舞台上，扭曲工具会在选中图片时准备纹理和曲线网格绘制。拖动锚点或方向柄时，GPU 使用原图纹理绘制按屏幕精度调整的网格，并保留透明度、裁剪孔洞和图片采样设置。松手后，只要扭曲工具仍开启，舞台就继续显示 GPU 结果，方便接着拖动。退出工具后恢复常规绘制；离屏输出仍按原始精度生成。需要软件合成的场景继续使用软件预览。

On a hardware-accelerated 2D Stage, Distort prepares the texture and curved mesh renderer when the image is selected. Dragging an anchor or control draws the source on a mesh refined to screen precision, preserving transparency, clipped holes, and image sampling settings. The GPU result stays on the Stage between drags while Distort is active. Leaving the tool restores normal rendering, and offscreen output still renders at native precision. Scenes that require software compositing retain the software preview.

Bitmap picking applies the image mapping's inverse after skew, mirroring or free deformation, keeping the clickable region aligned with the visible image.

上方秒行每五帧划一格，未添加帧的区域也会显示秒数。开启循环后，秒行会单独标出当前播放范围，时间轴的滚动位置和播放头可拖动的范围保持不变。拖动高亮条左、右端的箭头可调整起始帧和结束帧，松手保存，按 `Esc` 取消。时间轴顶部的分组标签用色点标识分组颜色，当前标签与工具栏相连。循环与播放按钮优先居中，窗口较窄时会避开两侧控件。滚轮每一格上下移动一行可见图层。高精度滚轮的细小输入会累计到一格后再移动。按住 `Shift` 滚轮可横向移动帧区。秒行与帧行省略零点数字，帧行的零点格不加高亮。播放头的尖头和当前帧数字贴齐上方秒数标尺的顶边。时间轴局部刷新会限制分组栏的绘制边界，避免拖动播放头时边框污染相邻像素。状态栏帧数读数在连续拖动时保持布局稳定，字体或 DPI 改变时重新测量首选尺寸，避免文字被固定高度裁切。

The upper ruler has divisions every five frames and displays seconds even where no frames have been added. Enabling looping highlights the current playback range without changing the scroll position or the range in which the playhead can be dragged. Drag either arrow to adjust the start or end frame, release to save, or press `Esc` to cancel. Layer group tabs sit at the top of the timeline. Each wheel notch scrolls by one visible layer row. High-resolution wheel input accumulates until it reaches one notch. Hold `Shift` to scroll through frames. Both rulers omit zero labels, and the zero cell on the frame ruler has no highlight. The playhead pointer and current-frame badge align with the top edge of the seconds ruler. Timeline partial repaints clip the group bar to its own bounds so its border cannot bleed into adjacent pixels during scrubbing. The status-bar frame readout keeps its layout stable while scrubbing and remeasures its preferred size when the font or DPI changes to avoid clipping text.

补间箭头使用加粗线条、更大的箭头尖端和对比描边，便于在曝光色带中辨认；传统补间与形状补间保留各自颜色，中断补间仍使用虚线箭杆。

Tween arrows use thicker strokes, larger arrowheads and a contrasting outline for visibility over exposure bands. Classic and shape tweens retain their distinct colors, and interrupted tweens retain dashed shafts.

用「清除关键帧」（Shift+F6）清除传统或形状补间的一端后，补间停止求值，时间轴保留虚线箭头。清除终点时向右延伸到下一关键帧或轨道最后一帧；清除起点时向左延伸到上一关键帧或第 0 帧。

Clear Keyframes (Shift+F6) stops a Classic or Shape Tween when you clear one of its endpoints. The dashed arrow extends toward the cleared side until it reaches the next keyframe in that direction or the track boundary.

时间轴普通内容轨道使用连贯的曝光色带：实心短竖片标记有内容的关键帧，厚边空心短竖片标记空白曝光，两种竖片均在各自帧格内居中；段尾留出小间隔以区分相邻曝光。相邻关键帧任一端为空白时，中间色带使用正常曝光色的浅淡版本；两个有内容的关键帧之间保留正常颜色，末尾空白曝光同样显示浅淡色带。此配色仅作状态提示，不改变实际持有内容。传统补间和形状补间都显示各自颜色的右向实线箭头。两个空白关键帧之间可以创建占位补间，只显示箭头，不生成内容。在补间内部执行「插入关键帧」，左右两段各显示一个完整箭头；在传统补间内部插入空白关键帧时，原起止帧之间的箭杆显示为虚线，空白关键帧仍有独立标记。形状补间的虚线箭杆延伸到截断点。拖动补间端点或移动整段补间会重新计算中间帧，并保留补间曲线。普通空白曝光不会显示虚线。色带内不再贯穿整格网线，每五帧保留稍强的边缘刻度。相机轨道使用同样的竖片、曝光色带和传统补间箭头。

Ordinary timeline tracks display continuous exposure bands. A solid vertical tab marks a populated keyframe; a thick outlined tab marks a blank exposure. Both tabs are centered within their frame cells. A small end gap separates adjacent exposures. If either adjacent keyframe is blank, the band between them uses a faint version of the normal exposure color; two populated endpoints retain the normal color. Trailing blank exposures also use the faint band. This is a visual cue only and does not change held content. Classic and shape tweens use distinct solid right-pointing arrows. A tween between two blank keyframes is a placeholder and generates no content. Insert Keyframe splits a tween into two complete arrows; Inserting a blank keyframe inside a Classic Tween shows a dashed shaft between the original endpoints and keeps the blank key marker visible. An interrupted Shape Tween shows a dashed shaft up to the blank key. Dragging a tween endpoint or moving the whole span recalculates the intermediate frames and preserves the easing curve. Ordinary blank exposures do not show dashes. Grid lines stop at the band edges, with slightly stronger ticks every five frames. Camera tracks use the same vertical tabs, exposure bands and Classic Tween arrows.

大量对象的合并选择轮廓保留世界坐标，平移时复用绘制命令并在渲染时统一投影，避免旧屏幕坐标重复平移造成抗锯齿像素差异。选择颜色、线宽、轮廓简化规则及缩放结束后的精细显示保持不变。

Merged outlines for large selections retain world coordinates and reuse drawing commands while panning, applying projection consistently during rendering instead of translating already-rounded screen vertices. Selection colors, stroke widths, contour simplification and full-detail rendering after zoom are unchanged.

界面刷新会复用当前元件标签和添加按钮；灯光参数变化采用列表增量更新，保持当前选择与滚动位置。主动选择其他灯光时，列表仍会定位到所选项。此优化不改变元件切换、拖放或灯光编辑命令。

所有外观预设和自定义配色共用一套规则。面板底色决定边框和悬停层次，高亮色用于选中、按下和输入焦点。时间轴标尺和图层行随主题切换。使用「深色」或「炭灰」预设时，图层栏以中性深灰为底，帧网格保留灰底。选中图层时，名称行的高亮跟随主题强调色。多选时，当前图层的高亮更明显。曝光条颜色由时间轴的曝光配色设置单独控制。图层之间的细分界线从图层名称栏延伸到帧网格，展开父子关系栏时也保持对齐。

输入框和下拉框获得焦点时显示主题色细边。面板和时间轴的滚动条在悬停时提亮，拖动时显示主题色。检查器右侧用主题色底板标出当前分类，相机参数的 X、Y、Z 分别用红、绿、蓝色区分。

检查器的分组标题支持悬停高亮，展开时标题下方显示细分隔线。时间轴图层行和表头使用相同的眼睛和锁图标，斜线表示隐藏，已锁定的图层常显闭锁图标，未锁定图层仅在鼠标悬停于左侧图层栏的对应行时显示开锁图标。表头的锁定总开关常显。

底部状态栏左侧显示性能数据，中间显示预渲染进度，右侧显示画布缩放比例和帧数。

悬停提示会自动换行，短提示中的快捷键以主题色显示。右键菜单中的快捷键靠右排列，悬停命令时同步高亮。

初次使用时，可悬停顶部工作区标签查看用途与快捷键：在“基础绘制”独立制作可复用元件（Ctrl+1），或直接在“场景与动画”的二维正面视图绘制、装配并制作逐帧动画（Ctrl+2）；相机构图在场景时间轴的“镜头”分组中完成（Ctrl+3）。吸附栏的网格、对象、对齐和角度按钮提供用途与开关状态提示；总吸附关闭时会说明前置条件，数值框会解释单位和步长。提示随中英文语言与当前设置更新，不改变已选的吸附选项。

文档名称、图层、场景、元件、实例、自定义分组和素材名称属于工程内容，显示时保留工程中的原名，切换界面语言不会重新翻译或重命名。旧工程及导入名称同样保留；系统导航项、按钮、属性标题与提示仍随界面语言切换。名称包含 `Scene`、`Layer`、`Mask`、`Folder`、`Symbol` 或 `&` 时也按原文显示。
Document, layer, scene, symbol, instance, custom group and asset names are project content. Their stored names remain unchanged when the interface language changes, including existing projects and imported names. System navigation, buttons, property headings and hints still follow the interface language. Names containing `Scene`, `Layer`, `Mask`, `Folder`, `Symbol` or `&` are displayed literally.

## 窗口与任务栏 / Window and taskbar

主窗口保留自绘标题栏，并使用 Windows 标准窗口机制处理最小化、最大化和还原，包括从任务栏点击还原。系统过渡动画遵循 Windows 的动画与辅助功能设置；关闭系统窗口动画或处于受限的远程桌面环境时，动画可能不会显示。最大化仍使用当前显示器的工作区域，不遮挡任务栏。

自绘标题栏按钮通过 WinForms 的窗口状态切换执行最小化、最大化和还原，不依赖额外发送系统菜单命令；原生窗口样式仅用于保留系统过渡能力，不显示另一套系统标题栏。最大化时客户区限制在目标显示器工作区域内，避免系统边框的外扩裁切自绘标题栏与窗口按钮。

The main window keeps its custom title bar while using standard Windows minimize, maximize, and restore behavior, including restoration from the taskbar. Transitions follow Windows animation and accessibility settings and may not appear when system window animations are disabled or in restricted remote desktop sessions. Maximizing continues to use the current monitor's working area without covering the taskbar.

Custom title-bar buttons change the WinForms window state directly rather than sending additional system-menu commands. Native window styles retain system transition support without displaying a second title bar. The maximized client area is constrained to the target monitor's working area so native frame overhang cannot clip the custom title bar or window buttons.

从任务栏还原时，工作区沿用最小化前的布局，并按还原后的窗口尺寸一次排好标题栏、舞台、检查器和时间轴。

When restored from the taskbar, the workbench keeps its layout from before minimization and lays out the title bar, Stage, Inspector, and Timeline together at the restored window size.

主窗口按钮和工具栏图标的悬浮提示在鼠标停留约 0.7 秒后显示。快速扫过按钮时不会弹出提示。

Hover over a main window button or toolbar icon for about 0.7 seconds to see its tooltip. Moving quickly across the buttons does not open tooltips.

## 使用本指南

直线和曲线的对象吸附使用真实中心路径，不使用用于查询的包围框边缘；端点编辑保持较小吸附半径，绘制时保留较宽的磁吸范围。

Object snapping follows the actual centerline of straight and curved lines, not their query bounding boxes. Endpoint editing keeps a smaller snap radius while drawing retains its wider magnetic range.

选择箭头编辑端点时优先命中鼠标最近的锚点，避免附近的虚拟交点抢占真实连接端点。

The selection arrow picks the nearest endpoint handle so a nearby virtual intersection cannot steal a drag from the actual connected endpoint.

时间轴分组栏右侧的 `+` 用于新建分组，齿轮打开图层组管理窗口。选择要修改的分组后可调整顺序、设置或重置颜色、重命名和删除。内置分组不能重命名或删除。

Use the plus on the right of the timeline group bar to create a group. The gear opens group management. Select a group to change its order or color, reset its color, rename it or delete it. Built-in groups cannot be renamed or deleted.

### 时间轴父子关系（二维编辑跟随）

关系栏使用简短的“父子关系 / Parent links”表头，完整说明仅在悬停图层表头右侧的父子关系图标时显示；关系栏内悬停、点击或拖拽不弹出操作提示，避免遮挡节点和连线。父子关系图标位于图层表头右端，紧邻时间轴网格。点击展开或收起关系栏，收起时仍可拖动竖分隔线调整图层栏宽度。节点与图层行对齐，采用跟随图层颜色的实心竖方块；父层靠左、子层逐级右移，最多显示三级横向缩进，更深关系保留连接而不继续挤占栏宽。按“认父级”逻辑，细 S 形弧线由子层指向父层，连线使用父层颜色并保留小箭头；缩进达到上限时使用外侧弧线。当前行及其祖先链置顶加亮，节点增加细框光晕，便于追踪来源。每个子层最多只有一个父级，重新绑定时替换原父级，不会叠加多个父级；一个父层可以有多个子层。拖拽操作仍是从子层拖向父层，拖拽预览的箭头尖端始终位于鼠标指针位置，表示当前要认定的父层；松开后仍由子层指向父层，预览与最终关系方向一致。

The gutter starts collapsed and uses the compact “Parent links” header. The full description appears only when hovering over the toolbar parenting icon; hovering, clicking or dragging inside the gutter does not show operation tooltips that could obscure nodes and links. Solid vertical rectangular nodes align with layer rows and use their layer colors. Parents sit on the left and children step to the right, with indentation capped at three levels while deeper links remain connected. Fine S-shaped curves use the parent color and small arrowheads pointing from child to parent; links at the indentation limit use outer arcs. The active ancestor chain is brightened and drawn above other links, with thin halo frames around its nodes, without highlighting sibling links. Each child has at most one parent; rebinding replaces the previous parent, while a parent can have multiple children. Continue dragging from child to parent to bind; the drag preview places its arrowhead at the mouse pointer to show the target, and the committed relation keeps the same child-to-parent direction.

大型场景中，父子关系栏绘制和检查拖拽目标时直接读取当前绑定的时间轴，避免逐行同步整条场景时间轴。

In large scenes, the Parent links gutter reads the bound timeline when drawing links and checking drag targets, avoiding full timeline synchronization for each row.

时间轴提供默认收起的独立父子关系栏，使用两层相连的图标切换显示。从子图层节点拖到父图层节点建立关系；右键节点可解除关系或定位父层。关系线与文件夹缩进分开，不改变图层绘制顺序、文件夹归属、曝光或补间。普通内容层可以建立多级关系；新增或更换父级只允许同一时间轴分组（TabGroup）内操作，在“全部”视图中也不能跨组绑定；不允许自绑定、循环或跨时间轴引用。已有关系不会因本限制自动删除，仍可解除。折叠或筛选隐藏了父层时，关系仍保留并显示提示。

Adding or changing a parent is allowed only between layers in the same timeline tab group, including in All view. Existing links are preserved and can still be detached.

关系编辑支持撤销和工程保存重开，删除父层会清理关联关系。基础绘图中，使用选择工具整体拖动父层对象，或用自由变换移动、旋转、缩放，会对后代图层当前曝光内容应用同一次变换；子层仍可独立编辑。隐藏的后代内容也参与跟随，父子同时选中不会重复变换。Auto Key 开启时，为受影响的后代内容层同时准备当前帧关键帧；关闭时编辑各层当前持有的 Cel。场景二维视图的选择拖动与自由变换会联动后代层的实例。绑定和解除关系本身不改变位置。

在子图层节点上右键选择“解除父子关系”，只解除该层与其父层的连接，保留该层自己的子级连接和内容位置；可通过撤销恢复。

Right-click a child layer node and choose “Remove layer parent” to detach only that layer from its parent. Its own child links and content positions are preserved; Undo restores the removed link.

基础绘图中的元件实例也支持实例之间的父子编辑跟随：拖动父层实例会移动后代层实例，移动子层不会反向移动祖先层。

Nested instances in Basic Drawing also support linked instance edits: dragging a parent-layer instance moves descendant-layer instances without moving ancestor layers when a child is edited.

**当前实现是编辑联动，不是独立图层变换轨道**：变换结果写入后代的几何或实例状态，保存、命中和撤销使用实际变换后的内容。播放时不会仅根据父层已有动画动态生成子层运动；形状/节点编辑、属性数值编辑、3D 操作尚不属于此联动入口。

The parent-links tooltip states that playback does not inherit parent animation. 父子关系悬停提示明确说明：播放时不继承父层动画。 The timeline parenting gutter stores parent links independently of folders and paint order. Whole-object drag and Free Transform in Basic Drawing propagate the edit to descendant layers; scene 2D pointer transforms include descendant instances. These are persisted edit-time transforms, not runtime inheritance of existing parent animation. Binding and detaching preserve positions. Node edits, numeric property edits and 3D operations are outside these linked edit paths.

在镜头属性的“宽高比”中，可选择 **16:9、9:16、4:3、3:2、1:1、4:5、21:9**，或使用默认的“跟随场景”。每个镜头独立保存比例，切换比例不会修改场景尺寸；比例在目标关键帧处切换，位置和镜头参数继续按原有补间规则变化。“重置相机”同时恢复为跟随场景。

相机取景框支持通过缩放、焦距或正交范围调整大小，保持所选宽高比，不再限制为最小 1920 × 1080 vu。这里的 vu 是场景单位，不是导出分辨率。视差深度拖动中仅同步参数和预览，松开后完成面板刷新；一次拖动保留一次撤销。

Camera framing can be resized below 1920 x 1080 scene units while preserving its aspect ratio. Parallax depth drags update values and previews without rebuilding the camera list on each move; releasing completes the panel refresh and retains one undo entry.

| 目标 | 建议章节 |
| --- | --- |
| 首次启动并完成一段动画 | [启动与更新](#1-启动与更新)、[五分钟上手](#2-五分钟上手) |
| 绘制、填色和调整基础着色 | [绘制工具](#5-绘制工具)、[Fill、Stroke 与基础着色](#7-fillstroke-与基础着色) |
| 选择、节点编辑和任意变形 | [选择与变形](#6-选择与变形) |
| 管理图层、Cel、关键帧和补间 | [图层](#8-图层)、[时间轴与关键帧](#9-时间轴与关键帧) |
| 将封闭形状破碎并生成碎片动画 | [时间轴与关键帧](#9-时间轴与关键帧)中的[随机破碎形状修改器](#随机破碎形状修改器) |
| 装配实例和管理素材 | [Scene、实例与 Vault](#10-scene实例与-vault) |
| 导出 SVG 或收发可再导入的元件文件 | [SVG、图片与文本](#11-svg图片与文本)中的[导出单个元件为 SVG](#导出单个元件为-svg)、[导出与导入元件文件（.V2DSymbol）](#导出与导入元件文件v2dsymbol) |
| 导入图片并调整滤镜、PPI 等导入设置 | [SVG、图片与文本](#11-svg图片与文本)中的[导入图片](#导入图片) |
| 保存工程或排查问题 | [保存、打开与工程结构](#12-保存打开与工程结构)、[常见问题](#14-常见问题) |
| 用 Codex / MCP 自动操作编辑器 | [设置与快捷键](#13-设置与快捷键)中的 [Codex / MCP 接口](#codex--mcp-接口) |
| 查询快捷键 | [固定快捷键与焦点](#固定快捷键与焦点)、[工具快捷键方案](#工具快捷键方案) |
| 查看当前不支持的能力 | [当前限制](#15-当前限制) |
| 从源码建立版本并发布 | [源码发布管理器](#17-源码发布管理器) |

文档职责：本指南记录当前稳定行为；版本化 Release Notes 只记录对应发布包的变化；仓库根目录 [README](../README.md) 面向源码开发、验证和打包。

章节速览：

| | | |
| --- | --- | --- |
| [1. 启动与更新](#1-启动与更新) | [2. 五分钟上手](#2-五分钟上手) | [3. 界面与工作区](#3-界面与工作区) |
| [4. 视图操作](#4-视图操作) | [5. 绘制工具](#5-绘制工具) | [6. 选择与变形](#6-选择与变形) |
| [7. Fill、Stroke 与基础着色](#7-fillstroke-与基础着色) | [8. 图层](#8-图层) | [9. 时间轴与关键帧](#9-时间轴与关键帧) |
| [10. Scene、实例与 Vault](#10-scene实例与-vault) | [11. SVG、图片与文本](#11-svg图片与文本) | [12. 保存、打开与工程结构](#12-保存打开与工程结构) |
| [13. 设置与快捷键](#13-设置与快捷键) | [14. 常见问题](#14-常见问题) | [15. 当前限制](#15-当前限制) |
| [16. 操作原则速查](#16-操作原则速查) | [17. 源码发布管理器](#17-源码发布管理器) | |

阅读约定：`代码样式` 表示界面上的英文控件名或按键；「机制」说明底层规则，「操作提示」给出容易踩坑的实操建议。界面可在 `Settings...` 中切换 English 或简体中文，下文保留英文控件名以便对照。

## 1. 启动与更新

从软件图标启动后，工作区中央会出现 **Hello** 欢迎弹窗。选择 **新建工程**（默认 Ctrl+N）进入空白工作台，或用 **打开工程**（默认 Ctrl+O）浏览文件。**最近工程** 列出本机最近成功打开或保存的 4 个工程，点击可继续编辑。按 Esc 或点击弹窗右上角的 × 可关闭弹窗，直接进入工作台。

**更新亮点** 显示软件内最新一条可见公告的版本号、发布日期和摘要。点击摘要下方的 **查看更新公告** 可阅读完整内容和历史版本说明。

双击 `.v2d` 或 `.v2dProject` 会跳过 Hello 页，直接打开工程。若软件已停在 Hello 页，双击工程也会直接进入编辑器，无需先新建。重启恢复编辑会话时同样跳过 Hello 页。

Launch the app from its icon to see the **Hello** dialog centered over the workspace. Choose **New Project** to start with a blank workspace or **Open Project** to browse for a file. **Project history** lists the four projects most recently opened or saved on this device. Press Esc or click × to dismiss the dialog. Opening a project file directly skips the dialog.

**Release highlights** shows the version, date and summary of the latest visible entry in the built-in release notes. Select **View release notes** below the summary for details and earlier versions.

工作台启动后会在后台检查一次更新。如果官网有更高版本的 Windows x64 安装包，菜单栏会显示 **有新版本**。点击提示可打开官网下载页。引擎不会自动下载安装包，离线时也能正常编辑。

随时可用 **帮助 → 检查更新…** 查看当前版本和最新可下载版本。官网「下载与版本」列出完整更新日志，勾选「仅看可下载版本」即可筛选有安装包的记录并核对 SHA-256。只有日志、尚无安装包的版本不会触发更新提示。**帮助 → 访问官网** 可进入 Wiki、图文手册及扩展大全。

**帮助 → 提交反馈…** 和官网表单共用反馈服务。提交会发送分类、标题、正文、来源、选填的联系方式及引擎版本。提交成功后，引擎会在当前 Windows 账户下加密保存反馈原文、分类、版本、时间和回执码，不另存联系方式。若本机保存失败，请复制并妥善保管 32 位回执码，持有码的人可查看回复。

**帮助 → 查询反馈…** 可离线查看本机记录和上次查询的回复。选择记录或粘贴其他回执码，点击 **查询进度** 联网更新处理状态和公开回复。其他设备或官网提交的反馈只能查询状态和回复。**删除本机记录** 不会撤回已提交的反馈。

The editor checks for updates in the background when the workspace opens. Select **Update available** on the menu bar to visit the downloads page when a newer Windows x64 package is available. The editor never downloads a package automatically. You can continue working offline.

Use **Help → Check for Updates…** at any time to compare the installed version with the latest download. The website lists the full changelog and lets you filter for downloadable versions with SHA-256 checksums. Entries without packages never trigger an update prompt. **Help → Visit Website** opens the site with the wiki, illustrated manual and extensions.

**Help → Submit Feedback…** sends the category, subject, description, source, optional contact and desktop version. After submission, the editor encrypts the report, category, version, date and receipt under your Windows account. The local record omits the contact field. If saving fails, copy the 32-character receipt and keep it private. Anyone with it can view the reply.

**Help → Track Feedback…** shows saved reports and previously retrieved replies offline. Select a report or paste another receipt and choose **Check status** to update the status and public reply online. Receipts from the website or another device provide only the status and reply. **Remove locally** deletes the local copy and leaves the submitted report on the server.

正式版本只有一个文件：

```text
VectorAnimationEngine-<version>-win-x64.exe
```

把 EXE 放在可写目录中再启动。首次运行会自动下载并安装所需的 .NET 8 Core 与 Windows Desktop x64 运行环境，需要网络连接；以后会复用同目录的 `.Runtime`。

正式 EXE、首次运行准备窗口、编辑器左上角和任务栏统一使用「播放切面」图标，V 形的右臂镂出播放三角。编辑器左上角的图标使用透明背景，在深色标题栏上显示为浅色。图标内嵌在程序中，无需随包附带图标文件。

The release executable, first-run setup window, editor, and taskbar share an embedded V icon with a play triangle cut into its right arm. The icon in the upper-left corner of the editor has a transparent background and uses lighter colors on dark title bars.

在 Windows 资源管理器中，`.v2d` 和 `.v2dProject` 工程文件使用炭灰色折页图标。小尺寸下省略 V2D 字样，放大显示 V 标志。

In Windows File Explorer, `.v2d` and `.v2dProject` files use a charcoal document icon with a folded corner. At small sizes, a larger V replaces the logo and V2D lettering.

启动画面默认随机显示暮山、海岸城或雪原灯塔。在「设置 → 常规 → 启动画面」选择固定插画，或选择「操作技巧」恢复原有技巧横幅。保存后下次启动生效。插画下方显示版本和工作区准备阶段，工作区就绪后自动关闭。

The startup screen randomly displays Dusk, Coast or Lighthouse. Choose a scene or Tips under Settings → General → Startup screen and save for the next launch. The artwork shows the version and startup stages until the workspace is ready.

更新时先关闭软件，再用新版 EXE 启动即可。新版会从自身重新部署 `.V2DEngine`，但保留 `.Runtime`、工程、日志和用户数据。正式版自带离线 FLA 导入器 `.V2DEngine\Tools\q0fla\v2d-q0fla.exe`，无需为它另装 VC++ 运行库。如果该文件丢失，可关闭软件后重新运行正式 EXE 恢复。不要把正式 EXE 改名为源码仓库根目录的 `VectorAnimationEngine.exe`，该文件只用于源码开发。

添加元件（包括开放画布生成与 `F8` 转换）会先弹出名称输入框，默认使用三位编号 `001`、`002`……，可修改后确认；取消或输入空白名称不会创建元件。初始空元件尚未绘制、重命名或被引用时，不占用新增编号，因此从初始开放画布第一次生成元件默认是 `001`；已使用的同名编号会自动跳过。

操作提示：

- 软件默认打开一个空工程、一个元件和一个图层，不会自动生成压测内容。
- 标题中的 `*` 表示当前工程有未保存修改。普通保存成功后直接返回编辑并清除星号，不再弹出确认窗口；失败仍显示错误。 Successful saves clear the title asterisk without a confirmation dialog; failures still show an error.
- 保存失败时仍保留原工程的保存目标和未保存状态；从 `.v2d` 另存为文件夹工程失败后，可继续用 `Ctrl+S` 保存回原 `.v2d`。图片或 SVG 工程在打包失败后也可解除文件占用或修复磁盘问题再重试，不必重新导入资源。
- A failed save preserves the original save target and unsaved state. If folder Save As fails for a `.v2d` project, `Ctrl+S` still saves to the original package; image and SVG assets remain available for retry after packaging fails.
- 启动或运行环境安装失败时，先查看程序目录下的 `logs/bootstrap.log`；应用运行异常查看 `logs/native-*.log`。
- 双击仓库根目录的开发启动器后若一直在编译，请查看 `logs/launcher.log`。若日志提示找不到 `cargo`，请检查 Rust MSVC 稳定版和 Visual Studio C++ 构建工具。源码构建会优先使用 `PATH` 中的 Cargo，再查找 `%CARGO_HOME%\bin` 和 `%USERPROFILE%\.cargo\bin`。正式版已包含 FLA 解析器，无需安装 Rust。
- If the development launcher stays on the build screen, check `logs/launcher.log`. If Cargo is missing, check the stable Rust MSVC toolchain and Visual Studio C++ build tools. Source builds look for Cargo on `PATH`, then in `%CARGO_HOME%\bin` and `%USERPROFILE%\.cargo\bin`. The packaged app includes the FLA importer and runs without Rust.
- 从源码使用仓库根目录开发启动器时，进程级热更新会先保存当前工程，再显示启动状态窗，直到新编辑器窗口完成恢复。若源码暂时无法编译，状态窗会继续保留；修正编译错误后 `dotnet watch` 会继续启动，不需要重复打开启动器。
- 源码开发启动器使用仓库内 `artifacts/development-temp` 保存开发临时文件、NuGet 临时锁和编辑器重启暂存，不依赖系统临时目录的权限，也不修改系统环境变量。开发进程退出后才能清理该目录；未保存工程与重启恢复所需资源也可能位于其中。
- 源码开发版将语言等用户设置保存在 `artifacts/development-user-data/<Windows SID>/settings.json`，按 Windows 用户隔离。首次读取沿用原有 AppData 设置，保存时写入工作区；请保留该目录以保留偏好。正式发行版继续使用 AppData。
- The source development launcher keeps preferences in `artifacts/development-user-data/<Windows SID>/settings.json`, importing existing AppData preferences on first use. Keep this directory to preserve preferences. Distribution builds continue to use AppData.
- 开发启动进程连续失败时最多自动重试三次，随后退出并提示查看 `logs/launcher.log`，避免长时间反复显示“正在启动”。源码编译错误导致的 watch 等待仍可在修正代码后继续。
- The source development launcher uses `artifacts/development-temp` for temporary files, NuGet scratch locks and editor restart handoff without changing system environment settings. Keep this directory while the editor is running or unsaved/restart data is needed. Failed development processes retry at most three times before reporting `logs/launcher.log`; watch can still resume after compilation errors are corrected.
- 热更新恢复会把最小化窗口恢复为普通窗口，并将已离开当前显示器工作区的坐标移回可见区域。

## 2. 五分钟上手

1. 保持在 `Basic Drawing` 工作区。
2. 在舞台工具栏选择矩形、线条、铅笔或笔刷，在中央舞台拖动绘制。
3. 在右侧着色面板切换 `Fill` 或 `Stroke`，调整颜色、透明度和线宽。颜色页顶部为静态图标标题，色域与 Hex 常驻；颜色通道及和谐色按需独立展开。填色／描边目标只显示色块与名称，纯色编码通过悬停提示查看；渐变目标保留类型和色标数量摘要。绘制模式不再单独显示“绘制”标签；线宽单位仅显示在数值框内。渐变的增删按钮位于色标条旁，选中色标的颜色与位置合并在同一行。数值输入框与上下箭头共用无描边底色，悬停和按下箭头时轻量高亮，聚焦或调值时底色加深或着色；保留键盘输入、滚轮和拖动调值。着色面板通过简洁分割线与分组留白区分材质设置、颜色选择和通道参数，参数行保留清晰间距；使用紧凑的填色／描边目标、等宽色彩模型标签和对齐的通道／Hex 参数列；和谐色按标题、规则和色块纵向排列。不可编辑下拉框采用无描边底色与实心小箭头，展开时箭头朝上，聚焦或展开时底色变化，保留原有选项和键盘操作；关闭状态高度与列表选项行高分别设置，配色规则行按实际控件高度布局，避免系统缩放后裁掉底边。文字按主次分级：模块标题为 8.5pt 常规字重和柔和主题色，颜色分组为 9pt 加粗，字段与选项为 8.5pt，渐变摘要为 8pt 辅助文字。填色／描边文字按实际字体行高排列；绘制模式按按钮实际宽度和当前语言选用完整或短标签，折叠后再展开时保持当前缩放比例的行高。绘制模式标签栏使用较小的统一字体与紧凑间距，保留清晰的选中高亮和原有点击高度。颜色顶部为静态图标标题，不接收折叠操作；颜色通道和和谐色保留各自的折叠入口。当前图层名称靠近“图层”标题并左对齐，名称前的小色标与时间轴图层颜色一致；长名称显示省略号，悬停显示完整名称。混合模式独占下方输入行。
4. 使用 `Select` 选择对象并拖动；需要缩放、旋转或倾斜时切换 `Free Transform`。
5. 在底部时间轴点击 `+` 新建图层，使用 `F6` 创建关键帧，拖动红色播放头切换帧。
6. 按 `Enter` 播放或暂停。
7. 使用 `Ctrl+S` 保存工程；首次保存默认生成单个 `.v2d` 工程文件，选择保存位置即可。

机制：绘制内容总是写入“当前元件 > 当前活动图层 > 当前 Cel”。如果操作没有出现在预期位置，优先检查当前工作区、活动图层、播放头和图层锁定状态。

## 3. 界面与工作区

检查器中的场景设置、播放设置和属性面板按独立组件排列。源码定制布局时可以分别移动或组合这些面板；形状参数与图片导入信息仍通过各自控件编辑。具体组合接口和组件边界见 [UI 组件组合说明](UI_COMPOSITION.md)。

主界面分为五个区域：

- 顶部栏：宽屏下，“基础绘制”、“场景与动画”和“后期”位于主菜单与 FPS 之间。窗口变窄或进入元件内部编辑时，工作区按钮回到画布上方。工作区和工程标签使用粗体。当前工程以实心文件夹图标标识，标签与下方工具栏连成一片。属性、时间轴布局按钮位于画布工具栏右侧、缩放按钮左侧；工作区颜色位于“编辑 → 设置 → 外观”。
- 横向主菜单为右上角设置（齿轮）、最小化、最大化／还原和关闭按钮预留独立空间。齿轮按钮直接打开设置窗口，替代原来的刷新／重启按钮；原有菜单设置入口仍可使用。窗口变窄时菜单可通过溢出入口访问其余分类，工程标题和 FPS 按可用空间收紧，避免互相遮挡。悬停各按钮显示对应操作提示，最大化按钮的提示随窗口状态切换。The top-right gear opens Settings instead of restarting the editor; the existing Settings menu remains available. The horizontal menu reserves space for the window controls, keeps overflow access in narrow windows, and adjusts the title/FPS presentation to prevent overlap. Hover tips identify each action, with Maximize/Restore following the window state.
- 普通窗口下，绘图工具栏在舞台底部居中横排。最大化后，工具栏悬浮在舞台左上方，工具组之间留有间距，空间充足时显示短分隔线，当前工具以主题色底板和左侧短条突出显示。画布上方的吸附栏将网格和角度数值分开排列，标尺通过刻度的长短和明暗区分主次。点击画布顶部「属性」左侧的 Vault 按钮，素材库从舞台左缘展开，竖排工具栏同步向右移动。收起素材库时工具栏随之归位。素材库与左侧工具栏使用相同的悬停底色，当前分类下方有主题色短线。素材名称下方显示尺寸、帧数或文件夹项目数，选中行左侧显示短条。
- 中央舞台：绘制、选择、预览和场景装配。
- 右侧检查器：基础着色、对象、图层混合、场景和动画参数。在场景与动画的“镜头”分组或“全部”中选中相机时，显示相机管理面板和取景预览；选回普通图层恢复原检查器。
- 底部时间轴：图层、帧、关键帧、洋葱皮和播放头。

鼠标悬停在工具栏、检查器或时间轴的图标按钮上时，图标会略微放大。按下鼠标左键或空格键时图标缩小，松开时轻轻回弹。文字按钮通过底色变化提示操作。按钮的点击范围保持不变，连续点击无需等待动画结束。启用 Windows 高对比度或关闭菜单动画后，按钮直接切换状态。

Toolbar, inspector and timeline icons grow slightly on hover, compress on a left click or Space press, and spring back on release. Text buttons change color. The hit area stays fixed and you can click again immediately. Buttons switch states instantly in Windows high contrast mode or when menu animations are off.

绘图工具栏的吸管、文本、填充、橡皮擦和画布顶部的 Vault 分别使用滴管、衬线 T、倾斜颜料桶与液滴、斜切橡皮和分层素材盒图标，采用细描边和局部浅色填充，随当前主题和按钮状态调整；工具操作与快捷键不变。

画布工具栏左侧的元件入口以主题色图标和粗体名称显示，悬停时在下方显示提示。工作区标签和元件标签会随 Windows 显示缩放比例同步调整按钮尺寸；顶部工程标题按实际字体高度居中。在高 DPI 或大屏幕缩放环境中，图标放大时文字仍会保留足够显示空间；工作区标签过长时使用省略号，元件名过长时在元件入口内来回滚动。

工程页签固定在主菜单下方，独占一行。相邻的非活动页签之间用细线分隔。当前工程的页签下方有一条高亮线，单击当前工程名即可重命名，按 Enter 确认或 Esc 取消。点击「+」或用「文件 → 新建」添加空白工程。「文件 → 打开」在新标签页中打开文件，已打开的文件会切换到现有标签。点击标签可切换工程，点击「×」或按鼠标中键可关闭。星号表示有未保存的更改，关闭这类工程时会询问是否保存。空间不足时可用下拉箭头访问其余标签。切换工程会恢复各自的工作区、播放头、视图和撤销历史。关闭最后一个工程时会显示新的空白工程。编辑器热重载重启会恢复打开的工程和未保存的内容。
The drawing toolbar sits along the bottom of the Stage in a restored window and vertically on the left when maximized. Wide windows combine workspace switching and canvas tools on one row. The workspace buttons keep their background when idle. In Basic Drawing, click **+** beside the canvas selector to open **New Symbol**. The snapping controls share an outlined panel near the center with about 4 logical pixels of space above and below. Zoom and view options stay near the grid controls on the right. In narrower windows the workspace switcher and grid controls use a separate row. The snapping menu provides grid spacing and angle step when the numeric fields are folded away.

两个工作区的标签行右侧都集中放置网格类型、透明度滑条、百分比。空间很紧时，标签行收起透明度滑条和百分比。仅在隐藏标尺时显示尺子图标。画布工具行右侧是属性、时间轴和缩放按钮。

Project tabs always occupy a separate row below the main menu. Thin dividers separate adjacent inactive tabs. The active tab has an underline. Click the active project name to rename it, then press Enter to confirm or Esc to cancel. Use **+** or **File → New** to add a blank project. **File → Open** opens a new tab or switches to the existing tab for that file. Click a tab to switch projects. Click its **×** or middle-click it to close it. An asterisk marks unsaved changes, and closing an edited project prompts you to save. Use the dropdown arrow to reach tabs that do not fit. Switching projects restores the workspace, playhead, view, and undo history for each project. Closing the last tab opens a blank project. Editor restarts during hot reload restore open projects and unsaved content.

画布工具行底部有约 2 个逻辑像素的留白。工程标签栏位于主菜单与工作区工具栏之间。 The canvas toolbar has about 2 logical pixels of bottom padding. The project tabs sit between the main menu and the workspace toolbar.

属性和时间轴布局按钮与缩放按钮在画布工具栏右侧垂直对齐，切换工作区及隐藏面板后仍可使用，也可按 `F1`／`F2` 切换相应面板。工作区切换按钮常显底色，吸附开关和数值框集中在带细边框的区域内，上下各留约 4 个逻辑像素的外边距。点击画布选择器旁的「+」可打开「新建元件」菜单。模式名和当前元件名共用一个容器并轮流显示。元件实例检查器的标签、输入框和面板高度随 DPI 同步调整；窄窗口中的透明度滑条为百分比数值保留空间。

Properties and Timeline layout buttons sit to the left of the zoom buttons on the right of the canvas toolbar. They remain available across workspaces and when their panels are hidden; `F1`/`F2` also toggle the panels. Workspace color is under Edit → Settings → Appearance. The **+** button beside the canvas selector opens **New Symbol**. The mode caption and the current symbol name share one container and take turns. Symbol Instance labels, fields and panel height scale together with DPI, and the opacity slider reserves room for its percentage in narrow inspectors.

底部状态栏中的“渲染 FPS”统计实际完成呈现的画面次数；即使时间轴帧号未变化，重复呈现也会计入。它与项目设置的“动画 FPS”是两个独立指标。

两个工作区按编辑对象分工，而不是按绘制工具分工；镜头已集成到场景与动画：

| 工作区 | 用途 | 是否直接绘制 |
| --- | --- | --- |
| `Basic Drawing` | 独立编辑可复用元件，或在开放画布准备素材 | 是 |
| `Scene & Animation` | 在同一场景直接绘画、放置元件和制作逐帧／补间动画，通过“镜头”分组管理相机 | 二维正面视图支持全部基础绘制工具，场景遮罩也可绘制 |

相机不再使用单独的顶部工作区。进入 `Scene & Animation` 后，时间轴默认显示“全部”；场景时间轴初始包含“图层”“地形”“镜头”分组。“镜头”只显示相机轨道；进入时优先选中之前的相机，否则选中第一个可用相机，右侧显示相机面板。没有相机时也可从此面板新建。在“全部”中，相机轨道固定排在普通图层上方，不受图层分组排序、移动或文件夹／遮罩关系影响；相机不能移入普通分组，普通图层也不能移入“镜头”。选中普通图层后恢复场景检查器。相机仍观察完整场景，不拥有场景图层。

机制：元件是可复用的绘制资产；Scene 可以同时保存自己的手绘内容和元件实例，不复制所引用元件的源几何。修改源元件后，引用它的场景和嵌套实例会使用新内容。场景手绘内容属于场景本身，不会自动生成隐藏元件，也不要求建立特殊的“绘制层”。

在场景的普通内容图层上直接使用形状、钢笔、铅笔、普通／压感／混色笔刷、文字、填充、取色、渐变、吸附点和擦除等工具；图层也可放元件实例。图形可选择、变形、复制粘贴、删除、打散或按 `F8` 转为可复用元件。场景和元件使用同一套 Cel、曝光、`F6` 复制关键帧、`F7` 空白关键帧、Auto Key 与洋葱皮操作。场景空白曝光上首次落笔会从当前播放头开始，不会把新内容补到更早的空白帧；普通保持曝光仍按 Auto Key 规则编辑来源 Cel。

例如角色和枪继续使用元件，把播放头移到中枪帧，在任意未锁定普通内容图层按 `F7` 并绘制血花，随后用 `F6` 复制修改或用 `F7` 逐张重画。全手绘火柴人也可以从空场景直接开始，无需先回基础绘制制作每帧素材。需要补间手绘图形时，同一补间图层不要同时放元件实例；把它们分到不同普通图层即可分别补间。场景绘画随工程保存、打开和编辑器重启恢复。

场景面板的场景列表支持右键重命名、删除，聚焦列表时也可使用 `F2`／`Delete`；删除前确认相机、时间轴及实例范围，至少保留一个场景，操作可撤销。切换场景保留编辑历史和播放头位置；撤销按全局操作先后进入对应场景，重做也按全局顺序恢复，不以切换场景覆盖新的编辑。历史仍受数量和内存预算限制。场景及实例列表展开在同一滚动列中。实例单击同步舞台选择，双击编辑共享源元件；面板显示“添加实例”将使用的源元件。添加时放在当前视口中心附近并避免已有中心位置重叠，随后自动选中，支持撤销。

The scene list offers Rename/Delete, including F2/Delete with list focus, and explains deletion scope before confirmation. At least one scene remains. Scene switches preserve history and playhead position. Undo/Redo follows the global edit order and activates the relevant scene, within the history count and memory budgets. Lists share the panel scroll path. A single click selects a placement, while double-click edits its shared symbol. The panel names the source used by Add Instance; new instances appear near the viewport center with an overlap offset, are selected and can be undone.

基础绘制顶部的模式菜单明确提供“自由画布 / Free Canvas”和“元件画布 / Symbol Canvas”。自由画布用于类似矢量设计软件的独立绘制；元件画布中，整个画布为当前可复用元件服务。自由画布随工程保存、打开，不在 Vault 的可复用元件列表中显示，也不能拖入场景。切换不会移动或转换作品，会先结束绘制操作并停止播放；重复选择当前模式不会重新绑定画布。

模式选择器与正在编辑的元件名共用一个容器，以约两秒为周期呼吸式切换：先显示元件名，名字过长时在容器内来回滚动，随后淡入“元件画布／自由画布”模式名；自由画布只显示模式名。元件名是用户数据，不随界面语言翻译。菜单勾选项来自实际编辑目标；工程没有库元件时，“元件画布”置灰，可通过“新建元件…”创建空白元件。模式选择器不再兼作拖拽入口，拖拽元件使用素材库。

The mode selector and the edited symbol name share one compact container that breathes between them about every two seconds: the name appears first, scrolling back and forth when it does not fit, then fades into the Free Canvas / Symbol Canvas caption. Free Canvas shows only the caption. Symbol names are user data and are never translated. Symbol Canvas is disabled when there is no reusable symbol; New Symbol… can create one. Drag symbols from the library rather than the mode selector.

“新建元件… / New Symbol…”菜单明确提供“新建空白元件”和“从选区创建元件”。前者在命名后创建并进入空白元件，不受自由画布是否有选区影响；后者复用 `F8` 的选择校验与转换流程，无可用选区时置灰。在自由画布中，该操作仅复制当前帧选中的图案，保留原画布并继续停留在自由画布，可用 `Ctrl+Z` 撤销；切到元件画布会编辑最近生成的元件。在元件画布中，按原有 `F8` 逻辑将选区转换为嵌套元件。支持同一个未锁定绘制图层中的图案（含选中 Fill/Stroke 部分），不支持跨图层或混合嵌套实例选区。命名取消不会创建元件。要编辑其它元件，从 Vault 打开即可。

New Symbol… offers New Blank Symbol (create and edit) and Create Symbol from Selection (the existing F8 command). On Free Canvas, selection creation copies the current artwork into a symbol and stays on the free canvas without removing the original; on Symbol Canvas, the existing nested-symbol conversion applies. Invalid selections disable the menu action. Canceling the name dialog creates nothing.

操作提示：

- `F1` 显示或隐藏右侧检查器，`F2` 显示或隐藏时间轴。
- `Ctrl+1` / `Ctrl+2` 切换到基础绘制（`Basic Drawing`）／场景与动画（`Scene & Animation`）；`Ctrl+3` 直接打开场景与动画时间轴里的“镜头”分组。使用键盘上方数字键；`Ctrl+4`–`Ctrl+9` 暂为预留。
- 工作区标签获得焦点后，可使用方向键切换相邻工作区，`Home` / `End` 跳到首个或末个工作区。
- 主窗口按当前显示器的可用工作区设置初始尺寸；最小尺寸采用随 DPI 缩放的 760 × 520 逻辑像素，并限制在可用工作区内，便于分屏。移动到不同分辨率或 DPI 缩放比例的显示器后会重新约束窗口，并按调整后的实际大小布局；重启恢复时保留符合下限的分屏尺寸。
- 窗口变窄或变矮时，Vault、右侧检查器和底部时间轴会按可用空间收紧；画布上方指标会按空间隐藏，属性、时间轴和颜色入口随工作区标签行的可用空间收紧，缩放入口保持在右侧；吸附区先收起数值框，必要时再将六个开关收进吸附菜单。长元件名在元件入口内来回滚动，「新建元件」始终显示为「+」。空间不足时顶部 FPS 输入会暂时隐藏。工作区、网格与工具栏也会自动收紧或换列，核心窗口命令始终保留。
- 检查器内容较长时可用滚轮平滑浏览。Windows 设为每格 3 行时，面板每格移动 30 个逻辑像素。连续滚动会累积位移，刷新后会尽量保留当前位置。
- 检查器用统一底色和细边框将标题、操作与参数归为一组。分组两侧采用窄边距，右侧为滚动条预留空间。展开或收起时，背景、边框和输入框同步刷新，下方分组随之移动。点击加粗标题或左侧箭头可展开或收起整组，展开时箭头使用主题强调色。页面标题和字段名使用中性次级文字，只读值使用介于主次文字之间的色调。图片名称不再额外放大，导入参数与字段标签保持一致字号；Vault 文件夹、资源类型和预览说明不再使用常驻强调色。真实选中、键盘焦点、警告及错误仍保留各自的状态提示，原有编辑与点击行为不变。

Inspector sections group the heading, actions and fields on a shared surface with a thin outline. Narrow side margins leave room for the scrollbar on the right. As a section opens or closes, its background, outline and fields redraw together while the sections below move into place. Click a bold heading or its left chevron to expand or collapse the group. The chevron uses the accent color when expanded. Page titles and captions use secondary text, with read-only values in an intermediate tone. Image names are no longer oversized; import values match caption typography. Vault folders, asset types and preview descriptions no longer carry persistent accent highlighting. Actual selection, keyboard focus, warning and error states retain their cues and existing interactions.
- 随工具或选择出现的笔尖、混色、形状、文本、元件实例、滤镜、补间曲线、图片信息及 3D 材质／灯光面板沿用轻量模块标题；线条起始／末端连接选项使用紧凑按钮，形状参数行不会随面板空白拉高。
- 模块标题在窄栏中以省略号显示，禁用时保持清晰的单色文字，不叠加系统浮雕阴影。形状边数／顶点数采用 32 逻辑像素高的标准输入框。图片属性采用图标标题与分隔线，名称、源文件、原始尺寸组成摘要区，显示方式、每单位像素、最大尺寸、解码尺寸与透明背景组成只读导入参数区；标签和值按列对齐。单选位图时，对象摘要右侧显示等比图片预览和透明棋盘格；使用现有解码缓存与采样设置，切换图片时刷新，取消选择、多选或选择其他类型时清除，资源不可用时显示占位图标。长名称和路径省略显示，悬停可查看完整内容，底部“图片导入设置”按钮保留现有编辑入口，内容超出视口时可滚动查看全部参数。

Inspector module titles ellipsize in narrow panels and retain clean, single-color disabled text. Polygon sides and star points use standard 32-logical-pixel fields. The image inspector uses a shared icon header and dividers, separating its name/source/original-size summary from read-only import parameters. Captions and values align in columns. A single selected bitmap shows an aspect-fitted preview with a transparency checkerboard to the right of the object summary, reusing the existing raster cache and sampling settings. Changing selection refreshes or clears it, and unavailable images show a placeholder. Long names and paths ellipsize with complete hover text. Display mode, pixel density, maximum size, decoded size and transparency remain visible through scrolling. The standard-height Image Import Settings action opens the existing editor.

- 文本框、搜索框、数值框和下拉框采用无描边设计，悬停、聚焦、拖动调值或展开时通过底色变化提示状态。数值输入错误和系统高对比度模式下保留边框提示。
- 文本、绘制工具、笔尖、元件实例、滤镜、空间材质与灯光等条件面板统一使用主题字段标签、分区标题和输入框间距；完整属性输入框采用 32 逻辑像素高度，普通数值使用 11pt 字体，滑条和 XYZ 联合输入保持紧凑。空间材质的覆盖开关、预设和阴影开关分行显示，避免窄栏互相挤压。镜头、视差、文档和播放面板沿用同一文字层级；灯光名称及 Codex / MCP 单行文本输入使用主题底色，文字垂直居中，密码令牌继续遮蔽。

Text, drawing tools, brush tips, symbol instances, filters, spatial materials and lighting share themed field labels, section headings and spacing. Full property fields are 32 logical pixels high, ordinary numeric values use 11pt text, and sliders and grouped XYZ editors remain compact. Material override, preset and shadow switches use separate rows in narrow panels. Camera, parallax, document and playback panels share the same text hierarchy. Light names and single-line Codex / MCP fields use themed borders and vertically centered text; bearer tokens remain masked.

浅色主题的下拉框文字不再出现黑色重影；展开和谐色时完整显示规则及色块，滤镜底部颜色按钮也保留完整高度。

Light-theme selectors no longer produce black text ghosting. Expanding Harmony reveals the complete rule and swatches, and filter color actions retain their full height.
- 着色面板的描边“宽度”行采用左侧标签、右侧约半栏宽数值框的属性布局，随面板宽度等比例伸缩，切换填色／描边或调整侧栏宽度时重新按当前容器计算边界，避免沿用窄栏尺寸；在渐变模式按钮与下方颜色分组之间保留上下留白，数值框采用 32 个逻辑像素的标准高度与 11pt 常规数值／单位文字，不使用偏扁的紧凑高度。
- “颜色”“高级设置”等折叠标题悬停、按下或展开时仅强调文字与箭头颜色，不显示整行背景高亮；键盘焦点提示保留。属性面板、相机与灯光面板及设置对话框中的折叠区在展开／收起时按内容高度平滑过渡，各行依次显现或隐去，下方内容随之滑动，而不是瞬间跳变。
- 场景与动画的播放参数（FPS、开始、结束）与描边“宽度”使用相同的半栏输入宽度、32 个逻辑像素高度与 11pt 数值字体，循环开关保持原有样式。
- 图层混合模式收起时采用约半栏宽、32 个逻辑像素高，文字字号与左侧“混合模式”标签一致，不套用数值输入框的 11pt 字号；面板随控件实际高度和 DPI 保留完整下沿及底部留白。展开菜单保持原有字号、行高、选项及选择行为。
- 混合模式、描边宽度、和谐色与 HEX 完整输入框统一左右边界和 32 个逻辑像素高度；文字与数值字号分别保留，颜色通道滑条旁的小数值框仍采用紧凑布局。
- 展开的颜色编辑区在模式按钮上下、选色区顶部与底部分隔线前保留额外留白；和谐色小色块与上方下拉框保留间隔，通道及 HEX 参数区与上方分隔线留出更大距离，不改变输入框尺寸和列对齐。
- 切换检查器分类或内容类型时，顶部短进度提示条提供轻量过渡；不再对整块面板同步截取前后两张位图。真实控件保持可访问，快速切换不排队，数值调整、拖动及播放逐帧刷新不重复启动过渡。

  Inspector category and content changes use a short progress accent instead of two synchronous full-panel captures. Live controls remain accessible, rapid switches do not queue, and numeric edits, drags and playback updates do not restart the transition.
- 相机数量、时长与帧统计在相机面板底部可见；标题仍提供完整悬停说明。
- 相机单行属性采用半栏宽、32 逻辑像素高的统一输入框；文字保持常规字号，数值使用 11pt。位置与旋转各使用一个半栏宽的暗色向量输入组，XYZ 纵向排列；左侧采用主题强调色底的轴标徽章和轴向细色条，行间使用轻分隔线，点击轴标可聚焦对应数值。保留数值编辑、步进和连续编辑行为；下拉菜单及相机编辑行为保持不变。
- 镜头与导演连续参数框采用与播放面板一致的 8 逻辑像素净间距，向量组之间及其相邻参数也沿用该间距，不额外拉大空行。
- 场景与动画、播放及镜头与导演面板沿用着色模块的轻量标题和留白；参数标签／输入列保持一致的对齐关系，场景和相机列表与属性区保留分组间距，循环字段只显示一次文字标签。
- 检查器的“图层”和“着色”模块标题统一采用较小的常规字号和随背景变化的柔和颜色，靠近左侧边缘。图层与下方检查器之间使用两端贴齐面板边缘的模块分隔线，颜色与着色内部分组线一致、粗细为其 1.5 倍。标题、输入行及模块之间保留较宽松的间距。
- 画布右上角吸附开关选中后显示与时间轴开关一致的圆角胶囊底色；未选中时跟随工具栏背景。
- 舞台右键菜单按任务分组：`Delete`（删除嵌套实例）与 `Break Apart` 为一级命令；`Line / 线条` 收纳 `Convert Line(s) to Fill` 与 `Merge and Simplify Lines`；`Transform / 变换` 收纳水平／垂直翻转和 `Bring Forward`／`Send Backward`；`Symbol / 元件` 收纳 SVG 导出、`.V2DSymbol` 导出与导入；`Fracture / 破碎` 收纳 `Add Collision Terrain` 与 `Random Fracture`。分组在没有可用命令时不显示；3D 场景视图的 `Add light` 子菜单与绘制模式下的右键菜单共用同一套分组。
- 工作区颜色移至“编辑 → 设置 → 外观”，左对齐的紧凑按钮显示色样和 Hex，点击按钮展开专业调色浮层，可使用 HSV 色域、Hue、RGB、Hex 和预设色。调整实时预览，关闭调色浮层后保留在设置草稿中；点击设置的“保存”后持久化，取消或关闭设置恢复上次保存的颜色。它只改变编辑背景，不写入工程内容，也不改变对象材质。

  Workspace color is under Edit → Settings → Appearance. The compact color button shows the swatch and Hex value and opens the HSV/RGB/Hex picker with presets and previews changes immediately. Closing the picker retains the draft; Save in Settings persists it, while Cancel or closing Settings restores the saved color. It affects only the editor background, not project content or object materials.

- **编辑 → 设置 → 外观 → 元件编辑遮罩不透明度** 控制元件原位编辑中场景参照的淡化程度，也控制 MC 区块编辑的白色遮罩。默认 **85%**，范围 **0–100%**，保存后生效。元件编辑参照淡入工作区背景色，设为 **0%** 时参照完全可见，设为 **100%** 时隐藏参照。

  **Edit → Settings → Appearance → Symbol editing veil opacity** controls how much the in-place symbol reference fades into the workspace color. At **0%** the reference is fully visible and at **100%** it is hidden. The setting also controls the white veil in MC chunk editing. It defaults to **85%**. Save Settings to apply it.

镜头与导演工作区中，舞台、相机面板按钮或时间轴获得焦点时，Ctrl+Z 撤销最近的场景／镜头编辑；文字和数值编辑框获得焦点时优先保留控件自身的编辑按键。

### 面板数值输入 / Inspector numeric input

面板数值输入默认将滚轮交给所在滚动列，避免浏览时误改参数；直接输入、上下箭头及横向拖动仍可改值。非法输入和超出范围的输入显示错误提示，不静默改成边界值；按 `Esc` 恢复进入编辑前的值。`Tab` 切到下一个控件时，滚动面板会将焦点控件带入可见范围。触控板的小幅滚动会累计，系统将滚轮行数设为 0 时不滚动。多选值不一致的数字显示 `Mixed / 混合`，输入新值时才统一所选对象；数值单位在字段内显示。

Inspector numeric fields scroll their surrounding column by default. With Windows set to three lines per notch, panels smoothly scroll 30 logical pixels per notch. Consecutive wheel inputs and small touchpad deltas accumulate, and the system's zero-line setting is respected. Type, use steppers or scrub to edit. Invalid and out-of-range input shows an error without silently clamping it. Esc restores the value from the start of editing. Tab reveals the next focused field. Mixed numeric values are identified before a new value is applied to the selection.

### 角色工作台 / Character Studio

1. 导入 FLA 后，点击右边栏的头像标签打开 **角色工作台**。它与 MC 标签同级，未安装 MC 时也可使用。素材库底部的 **角色工作台** 和 **扩展 → 角色工作台** 都会切到同一页。点首页的 **＋ 添加** 后会打开素材库，用 `Ctrl` 或 `Shift` 在素材库中多选元件，直接拖进面板。也可以拖入角色文件夹，或用选择箭头框选舞台上的多个元件后，从总选框拖进面板。**读取舞台选区** 也可添加单个元件。切换标签会保留草稿，只有角色页可见且正在添加角色时才会接管舞台多选拖动。独立路径、文字或图片需先转换为元件。
2. 在 **确认导入 · 部件与帧** 选择 **同一角色**，填写一次角色名。只框选了一排头部时，点 **全选 → 添加分类 → 头部**。如果选了整张素材表，按住 `Ctrl` 逐张点选，或用 `Shift` 选一段，再点 **添加分类**，依次指定头部、手部、躯体组、身体、脚部等，也可自定义分类。点 **选同类** 选中本批里同一部件的帧。要分别导入多名角色、武器或杂物时，选 **按素材分组**，再检查素材名、类型和分类。

   **排列角度**。舞台选区保留当前显示的元件帧，按图稿中心从左到右排列。素材库依据文件夹、元件名和源帧顺序预填。检查引擎建议的角度，拖动方向盘预览，单选缩略图用左右箭头调整顺序。单选时，批量操作作用于本批当前分类的所有帧。多选时，只处理选中的同类帧。可在 **角度排列** 输入起止角度并点 **应用**，如 3 帧从 −60° 到 60° 得到 −60°、0°、60°。调换起止值可倒排。整圈不重复起点，超过 180° 的角度会换算成等效负角度。也可选普通帧序列清除角度，或单选后调整单帧角度。

   **帧命名**。单选后直接改 **单帧名称**。批量时选择 **名称 + 序号**、**名称 + 角度** 或 **仅角度**。前两种可填写统一名称和后缀，例如 `头_01_A` 或 `头_45°_A`。点 **应用** 后核对缩略图。帧名保存在角色中，源元件名称保持不变。

   **继续添加**。点 **确认导入** 回到角色草稿。框选下一批后点 **＋ 添加部件 → 添加舞台选区**，或直接拖入素材。面板只显示本批，同名分类会接在已有帧之后。取消保留之前的草稿。用 **＋ 添加部件 → 整理全部部件** 可统一调整所有批次。最后点 **保存角色** 才写入本地库。多个草稿可点 **保存当前** 或 **••• → 全部保存**。

   **多层头部**。一起框选头底、眼镜、面罩等元件。舞台上大幅重叠的图稿会尝试叠为一帧。若有遗漏，多选同一朝向的缩略图，点 **叠为一帧**，再选 **头部** 和角度。选错时点 **拆层**。展开右侧 **图层**，按从前到后列出，可用上下箭头调整前后顺序，也可调整 X、Y 偏移。舞台选区保留相对位置，素材库元件按各自原点叠放。组合会保存为可编辑的嵌套元件。原本就在同一个元件内的多层图稿直接随元件保留。
3. **整体联动** 优先使用躯体组，缺少时使用身体与腰部，并匹配同方向的头部和帽子。位置根据图稿边界估算。手势、鞋靴及道具可单独选用。保存前选中具体部件和帧，从 **•••** 调整顺序、方向或整体对位。已保存的角色可用 **复制并调整部件** 创建变体。
4. **我的皮肤** 首页只显示三个分类入口和各自的数量。上方的 **角色** 卡片用双人插画作封面，下方的 **武器** 和 **杂物** 卡片分别用 MP5 和一组带红色三角标记的道具作封面。点击分类查看素材，点击素材进入选帧。点 **返回** 可回到列表，点 **首页** 回到三个分类。首页搜索会查找全部素材，分类页搜索仅查找当前分类。在分类页点 **＋ 添加** 可指定导入类别。角色优先显示正面，武器优先显示名称含“整枪”的帧。也可将已保存的素材卡片直接拖到舞台。分类不合适时，在选帧页点 **••• → 分类** 修改。旧角色包默认放在角色区。选帧页上方的横排头像可快速切人，记住本次会话上次查看的部件和帧，切换部件时优先保留朝向。方向盘和帧缩略图采用透明底，按显示尺寸重绘矢量图稿。拖动方向盘、滚轮逐帧切换，或使用滑块、数字框及缩略图选帧。保存后，拖动头像、圆盘中央的角色、帧缩略图或底部按钮到舞台上的目标位置，也可点 **插入舞台** 放到视口中央。选中从面板插入的单个实例后，同一角色和部件的帧选择会同步到舞台，沿用自动关键帧设置。一次连续拖动可一步撤销，拖动中按 `Esc` 取消。浏览其他部件不会替换选中的实例。
5. 本地角色库保存在 `%LOCALAPPDATA%\VectorAnimationEngine\Characters`，保存后无需再打开原 FLA。通过 **•••** 可重命名、删除或导出自包含的 `.v2dCharacter` 角色包。删除本地条目不会移除工程内已经放置的元件。

After importing an FLA, click the portrait tab in the right sidebar to open **Character Studio**. The tab works with or without the MC extension. **Characters** in the library footer and **Extensions → Character Studio** open the same tab. Switching tabs preserves your draft. Click **+ Add** on **My skins**, then drag selected symbols, folders or multiple selected stage instances into the panel. **Use stage selection** also accepts one stage instance. Convert raw artwork to symbols first. During intake, the selection arrow drags a multi-selection to the panel.

In **Review parts and frames**, choose **One character** and enter a name once. For a row of heads, choose **All → Assign part → Head**. For a full sheet, Ctrl-click individual frames or Shift-click a range and assign each selection to a part such as Hands, Torso, Body or Feet. Custom parts are supported. **Same part** selects matching frames in this batch. Use **By asset** to review separate characters, weapons or props.

Stage poses keep their displayed frames in left-to-right order. Vault selections use names, folders and source frame order. Use the dial to preview a direction and the arrows to move a single frame. Batch actions affect the current part when one frame is selected, or only the selected frames when several belong to the same part. Under **Direction**, set a **Custom range** and click **Apply**. Three frames from −60° to 60° give −60°, 0° and 60°. Reverse the endpoints for descending order. A full turn skips the repeated endpoint.

Under **Frame names**, edit one frame directly or combine a base name with a number or angle and an optional suffix. Choose **Angle only** for names such as `45°`. Click **Apply** and check the thumbnails. Source symbols keep their names. **Confirm** returns to the draft. Select the next batch and choose **+ Add part → Add stage selection**, or drag it in. Matching parts gain frames at the end. Cancel keeps the earlier draft. Use **+ Add part → Review all parts** to edit previous batches together, then **Save character** to write to the local library.

For layered heads, select the face, glasses and other overlays together. Strongly overlapping stage items can appear as a single pose. Use **Stack** or **Split** to correct the grouping, choose **Head**, then adjust the front-to-back order and X/Y offsets. The nested symbol keeps the layers editable. The whole-character view aligns matching torso, head and hat directions using estimated artwork bounds. Hands, boots and props are separate choices.

**My skins** opens with three category cards and item counts. The wide **Characters** card shows two figures. Below it, an MP5 marks **Weapons** and a group of props with a red triangle marks **Misc**. Choose a category to browse its assets, then click an asset to pick a frame. **Back** returns to the list and **Home** returns to the categories. Search from Home across the collection, or search within an open category. **+ Add** inside a category assigns new assets to it. Cards preview the front pose or complete weapon when labeled. Drag a saved card to the stage to place it. Use **••• → Category** to move an item. Older packs appear under Characters. Switching portraits in the frame picker recalls each character’s last part and frame for the session. The dial and frame thumbnails render vector artwork at the display size on a transparent background. Use the dial, slider, number field or thumbnails to pick a pose. After saving, click **Insert on stage** or drag a portrait, the center artwork, a frame thumbnail or the insert button onto the stage. With one matching placed instance selected, scrubbing edits its held frame with the current Auto Key setting. Press Esc to cancel a drag. Saved entries work across projects without the original FLA. Use **•••** to create a variant, rename, delete or export a self-contained `.v2dCharacter` pack. Placed symbols stay in the project when the local entry is deleted.

### 本地插件 / Local plugins

1. 打开 **扩展 → 插件管理器 → 安装或更新**，选择一个 `.V2DPlugin`，也可将文件拖入 **扩展 → 导入扩展…**。仍可导入旧版 `.zip`。若顶栏没有入口，勾选 **视图 → 扩展**。
2. 重新展开 **扩展** 菜单即可使用已启用的插件。资源包可以把 PNG 导入素材库，或从 **笔刷配色** 选择颜色。图片沿用现有导入设置和自动放置规则。选择配色会保留当前填色的不透明度。
3. 在基础绘制、元件编辑或场景主时间轴中运行图层命令。先核对预览，再点 **应用**。批量改名和显隐会跳过锁定的绘图图层（含父级锁定），每次应用可用一次 `Ctrl+Z` 撤销。数量超过 200 时，面板只显示前 200 项，应用范围以总数为准。
4. 管理器按插件 ID 识别更新。确认替换后保留上一版和原来的启停状态。**回退版本** 交换当前版与上一版，**卸载** 移除这两个版本。已导入的素材和已应用的图层修改保留在工程里。通用插件的更改无需重启。MC 场景扩展沿用下文的独立安装和重启流程。

本地插件的作者由制作者填写，未经身份认证。请核对来源和命令预览。首版只支持声明式命令、配色和 PNG，安装包不能附带脚本或 DLL。制作方法和示例见 [插件 SDK](../extensions/PluginSdk/README.md)。

通用插件安装在 `%LOCALAPPDATA%\VectorAnimationEngine\Plugins`。安装完成后可以移走原包。重启或替换引擎 EXE 后，原有插件及启停状态仍保留。引擎附带的通用插件只在首次安装时写入，不覆盖已安装版本，也不会在下次启动时恢复已卸载插件。编辑器会记住你在 **视图** 中对扩展菜单的显示选择。

Use **Extensions → Plugin Manager → Install / Update** or drop a `.V2DPlugin` or legacy `.zip` into **Import Extension**. Choose **View → Extensions** if the menu is hidden. You can delete the original package after installation. Plugins and their enabled states persist across restarts and engine updates. Bundled generic plugins respect existing installations and explicit removal. Reopen Extensions to use enabled commands, import images or choose brush colors.

Run layer commands from a drawing, symbol or main scene timeline. Check the preview and click **Apply**. Rename and visibility commands skip locked drawing layers, including descendants of locked folders. One `Ctrl+Z` undoes a batch. For more than 200 changes, the preview lists the first 200 and shows the full count.

Replacing a matching ID requires confirmation and retains the previous version and enabled state. **Roll back** swaps versions. **Uninstall** removes both versions and keeps imported assets and applied changes in the project. Local plugins take effect without restarting. Author names are unverified. Only declarative commands, colors and PNGs are allowed. Minecraft Scene still uses the separate workflow below.

### 原生扩展 / Native Extensions

高草、大型蕨等双格植物根据剖面里的 `props.half` 选择上半部和下半部贴图，不需要将两张 PNG 手动改成同名文件。

剖面 JSON 支持最大 256 MiB、100 万个输入方块；生成时只绘制可见方块，限制在 2 万个可见方块、128 个深度图层以内。空文件和超出容量的文件会显示具体原因与大小。

水与岩浆自动匹配静态贴图；滴水石锥按 JSON 的朝向与粗细状态选择贴图。

仅含规则方块的大型场景在正视图下可复用 Direct2D 像素分块，平移和缩放时不用逐格重绘。使用规则 16×16 近邻贴图的旧场景无需重新生成。方块和图层仍可编辑；修改内容、光照、贴图或重建设备后会重新生成缓存。不满足分块条件的场景仍按原方式绘制。

Large scenes containing only regular blocks can reuse Direct2D pixel chunks in the front view, avoiding per-block draws while panning and zooming. Older scenes with regular 16×16 nearest-neighbor textures do not need to be reimported. Blocks and layers stay editable. Content, lighting, texture, and device changes invalidate the cache. Other scenes still use the standard renderer.

工作台启动时会在后台准备平移、缩放和元件变换的常用代码，并在窗口显示时缓存两种手形光标，减少第一次操作时的等待。无需先拖动画布。

At startup, the editor prepares common pan, zoom and symbol transform code in the background and caches both hand cursors when the window appears. You can start working without a practice drag.

在二维舞台上，GPU 已缓存的嵌套元件的矩形框会随平移和缩放保持高亮。开启**快速导航预览**后，密集位图或未能缓存的大量元件框可能暂时隐藏高亮，视图停稳后恢复。作品、图层和对象选中状态不变。滚轮连续放大时，舞台会根据缓存画面的原始倍率定期重绘矢量图稿，限制旧画面的放大程度。带遮罩或滤镜的合成预览仍可能短暂变软。停稳后按当前倍率重绘。

During continuous zoom, **Fast navigation preview** refreshes vector artwork as magnification increases relative to the cached image. Masked or filtered groups may look softer while zooming. The stage redraws at the current scale when the view settles.

开启**快速导航预览**后，部分含颜色变换或混合模式的密集矢量场景（包括导入的 FLA）可在 GPU 上复用已合成的图稿。画布未旋转、倍率和内容不变时，整像素平移只需重绘新露出的区域和边缘。重叠区保留原来的抗锯齿像素，停稳后按新位置完整重绘。编辑、切帧或移动不足一个像素时，舞台会停止复用平移区域。播放和导出不使用这项预览。

With **Fast navigation preview** enabled, the GPU can reuse composited artwork in dense vector scenes with color transforms or blend modes, including imported FLA files. At a fixed zoom on an unrotated canvas, whole-pixel pans redraw the exposed strips and edges. The overlap keeps its original antialiasing until the view settles and the stage redraws at the new position. Edits, frame changes and fractional-pixel pans end this reuse. Playback and export are unaffected.

在二维正面视图编辑密集矢量场景时，**快速导航预览**还会为符合条件的短时间轴（2 至 8 帧）在空闲时准备其他帧。视图停稳后，拖动播放头或用逗号、句号逐帧查看时，可以直接显示已准备的画面。元件和笔画仍可编辑。首次访问未准备的帧、修改内容或改变视图后，可能需要重新绘制。

In the 2D front view, **Fast navigation preview** can also prepare other frames while the editor is idle on eligible dense vector timelines of 2 to 8 frames. Once the view settles, drag the playhead or step with the comma and period keys to see prepared frames. Symbols and strokes remain editable. Visiting an unprepared frame, editing the artwork or changing the view may require a redraw.

在支持 GPU 加速的二维场景中，移动或旋转元件时，如果只有一个独立的滤镜组，且组内只有一个普通绘制层，舞台可以复用该组的合成结果。修改组内图形或滤镜会更新预览。滤镜组受遮罩影响或需要与下方图层混合时，舞台仍使用完整合成。操作停稳后按当前画面完整重绘。

On the 2D stage, nested symbol boxes cached on the GPU stay highlighted during pan and zoom. With **Fast navigation preview** enabled, highlights for dense bitmaps or large sets of uncached outlines may disappear until the view settles. Artwork, layers and selection stay unchanged. Dense 2D vector scenes with filters can reuse the composed image during wheel zoom. Edges may soften briefly. A redraw at the current scale starts about 120 ms after zooming stops. Editing the artwork or moving beyond the cached area also triggers a redraw.

在支持 8 倍多重采样的显卡上，部分密集二维场景会把主场景和嵌套元件的矢量网格保留在显存中。符合条件的顶层位图按原图层顺序与矢量网格一起由 GPU 绘制。画布未旋转、倍率和内容不变时，按整像素平移可以直接复用当前分辨率的图层画面。移出缓存范围时，舞台重新绘制这些图层。缩放和旋转时，舞台按当前视图绘制网格。部分元件的平移和旋转只更新位置和角度。松手时，舞台会按提交后的图形复用或重建网格，保持半透明渐变的显示一致。首次准备、放大到更高精度、编辑遮罩或切帧时可能需要重新生成网格。超出内存限制或遇到不支持的效果时，舞台沿用原有绘制方式。此功能仅用于编辑预览，播放和导出仍使用原有流程。

On graphics hardware with 8× multisampling, some dense 2D scenes keep vector meshes for the main scene and nested symbols in GPU memory. The GPU draws eligible top-level bitmaps alongside the vector meshes in their original layer order. When the canvas is unrotated and the zoom and artwork are unchanged, whole-pixel pans can reuse layer images at the current resolution. Moving past the cached area redraws those layers. Zooming and rotating draw the meshes at the current view. For eligible symbols, moving and rotating update only their position and angle. On release, the stage reuses or rebuilds meshes from the committed geometry to keep translucent gradients consistent. Initial preparation, higher zoom levels, mask edits and frame changes may require rebuilding geometry. Scenes that exceed the memory limit or use unsupported effects keep their existing rendering path. This applies to editing previews only. Playback and export are unchanged.

在 **扩展 → 导入扩展…** 中选择或拖入 `MinecraftScene-<版本>.V2DPlugin`，重启一次即可使用。旧版 ZIP 仍可导入。手动安装的 MC 扩展保存在 `%LOCALAPPDATA%\Vector2DAnimationEngine\Extensions\MinecraftScene`，优先于引擎自带版本。场景生成、方块绘制和月相共用扩展的 `Textures` 目录。

Open **Extensions → Import Extension…** and select or drop `MinecraftScene-<version>.V2DPlugin` or a legacy ZIP. Restart once to activate it. The editor prefers the installed copy over a bundled copy. Scene generation, block painting and moon phases share its `Textures` directory.

在 Windows 源码工作区中，安装 Node.js、Rust MSVC、WebView2 和项目要求的 .NET SDK 后，在 `web/admin` 运行 `npm ci` 和 `npm run desktop`。任务栏中的紫色盾牌代表管理后台。登录后选择 **打包管理 → 打开发布管理器**，再选择打包目标。桌面后台与官网后台使用相同的线上服务。管理员部署与协作见 [管理后台说明](ADMIN_SYNC.md)。

In the Windows checkout, install Node.js, Rust MSVC, WebView2 and the required .NET SDK. Run `npm ci` and `npm run desktop` in `web/admin`. The purple shield on the taskbar identifies the admin dashboard. Sign in and choose **打包管理 → 打开发布管理器** to select a package target. The desktop dashboard shares its online service with the web dashboard.

看到“需要更新管理后台”时，先复制未保存的内容。桌面端可复制更新指令交给 Codex，退出后台后拉取源码并在本机重新构建。网页端直接刷新。更新完成后才能继续操作，两位管理员各自更新。

When an admin update is required, copy any unsaved edits. On desktop, copy the update request for Codex, close the dashboard, pull the changes and rebuild locally. In a browser, refresh the page. Each administrator must update before continuing.

MC 插件包使用独立版本号。新版包包含签名的天气模块，安装时编辑器会先检查接口版本和模块签名，检查通过后才替换已安装的包。旧版资源包仍可安装。正式版使用贴图降水时需安装支持 `surface-effect` v2 的引擎和天气模块。

MC packages have their own version numbers. The editor checks the required interface and weather module signature before replacing an installed package. Older resource packages still install. Textured precipitation in a release build requires an engine and weather module that support `surface-effect` v2.

取消勾选 **视图 → 扩展** 可隐藏入口。在 **扩展 → MC 场景生成** 中选择 **关闭扩展** 或 **启用扩展**。**从引擎中移除** 只卸载手动安装的副本。若引擎自带 MC，移除后会恢复自带版本。上述 MC 变更在重启后生效。

Uncheck **View → Extensions** to hide the menu. Under **Extensions → Minecraft Scene**, choose **Close Extension** or **Enable Extension**. **Remove from Engine** uninstalls the user copy and restores the bundled copy if available. Restart to apply MC changes.

右侧检查器的 **扩展** 标签和页面标题使用方块图标。 / The **Extensions** tab and page header in the right inspector display a block icon.

进入区块后，工具页的“方块编辑”分组提供放置、擦除方块和材质搜索。材质名显示在缩略图下方，悬停可查看完整名称。 / Inside a chunk, expand Block editing on the Tools page to place or erase blocks and search materials. Hover over a thumbnail to read its full name.

顶栏 **扩展 → MC 场景生成 → 扩展选项…** 打开右侧检查器中的 **扩展** 页，不遮挡舞台。**方块编辑**、**场景来源**、**场景布局** 和 **场景生成** 可独立折叠，其中 **方块编辑** 默认收起，进入区块时自动展开、返回后恢复原来的展开状态。在 **场景来源** 选择 Ortho Camera 的剖面 JSON，插件会自动匹配包内的方块贴图。**单格尺寸** 默认 16 px，舞台的适配缩放不改变画布像素尺寸。点 **生成场景** 直接按当前设置生成：缺少贴图的可见方块会使用内置占位贴图（品红黑棋盘）参与生成，被遮挡方块缺贴图不影响生成，但方块编辑器仍会阻止把它们露出来。剖面或贴图无法用于生成时会弹出提示并说明原因；修正后再次点 **生成场景** 即可。生成会新增一张 2D 场景，普通方块贴图存入工程素材库；生成可整体撤销，不覆盖其他场景。每次生成都会新建场景，需要重新生成时再点一次 **生成场景**。

**Extensions → Minecraft Scene → Extension Options…** opens the **Extensions** page in the right inspector without covering the Stage. Choose an Ortho Camera section JSON under **Scene source**. The extension automatically matches the blocks to its packaged textures. **Generate Scene** builds the scene directly from the current settings: visible blocks with no texture use the built-in placeholder texture, and hidden blocks without textures do not block generation, though the block editor still refuses to reveal them. When the section or textures cannot be used, a message explains why; fix the input and press **Generate Scene** again. Each run adds a new 2D scene with project-managed textures, and Undo removes the import as one operation.

**生成场景** 会使用 Minecraft Java 版官方简体中文名称命名新导入的素材，例如「橡木原木（顶部）」。同名素材会加编号。插件只读取源剖面 JSON、映射 JSON 和 PNG。**方块编辑** 的图块、定位菜单和选中提示显示中文名，图块支持用中文名或原方块 ID 搜索，悬停可看完整名称。插件在生成场景或打开已有方块网格时加载词表，首次需要本机游戏资源或联网下载，缓存后可离线使用。没有匹配译名时会显示原名。已入库素材沿用项目保存的名称。

**Generate Scene** names newly imported assets using the official Minecraft Java Edition Simplified Chinese block names, with texture details and numbers added where needed. The plugin reads the source section JSON, mapping JSON, and PNGs as supplied. **Block Editing** uses Chinese names in the palette, locate menu, and selection status. Search by Chinese name or original block ID and hover a tile to see its full name. The plugin loads the names when generating a scene or opening an existing block grid. On first use it reads a local Minecraft asset or downloads and caches it for offline use. Names without a match use the original name. Existing library assets keep their saved names.

**方块材质** 可浏览和搜索当前场景材质与扩展自带的方块贴图。默认先列出本次打开工程后最近选取或放置的材质，再列出工程各场景和方块关键帧已用的材质，最后显示其他材质。**工具** 和 **扩展** 页共享排序，清空搜索即可恢复。

在**工具**页选择放置或擦除方块后，材质区会随面板高度伸展，底部预留约一行空间。滚动鼠标滚轮或拖动右侧滑块可浏览更多材质。缩略图右上角的薄片图标表示贴地材质，例如落叶、粉红色花簇和野花。悬停可查看名称和贴地提示。

浏览、搜索和选取贴图时不会将它加入工程。首次放置或替换成功时，编辑器将贴图加入工程素材库并登记到当前场景，已有相同内容和导入设置的贴图会直接复用。撤销首次放置会一并撤销该次新增的材质和素材。保存后，已放置的贴图随工程目录一起迁移。

**Block Material** includes the scene palette and the extension’s bundled block textures. **Tools** and **Extensions** show recent selections and placements first, followed by materials used across project scenes and block keyframes, then the rest of the catalog. Clear the search to restore this order.

With the block paint or erase tool active, the palette adjusts to the **Tools** page height and leaves about one row of space below it. Scroll with the wheel or drag the scrollbar. A thin tile icon in the upper-right corner marks flat ground cover such as leaf litter, pink petals and wildflowers. Hover for the name and ground cover hint.

Browsing, searching and selecting leave the project unchanged. The first successful placement or replacement registers the material in the scene and adds its texture to the project library, reusing an image with matching content and import settings when available. Undo removes materials and images added by that edit. Saved textures travel with the project directory.

**可编辑场景层**默认开启。新生成的场景按导出边界切成 16×16×16 格区块。时间轴 **MC 场景** 下，每 16 格深度占一个外层图层（和以前一样，总深度 64 格就是四层），32×32 格的截面在每层平铺四个区块。素材库 **MC 元件** 按场景和 16 格深度层列出区块，区块名后会标出它所属的深度范围（如 `Z 0–15`），因此不同深度层中同坐标的区块可以区分。几个区块在正视图上重叠时，先在外层时间轴选深度层，再双击舞台上的区块，也可直接从素材库打开。区块时间轴有 16 条内部深度轨道，对应这个元件自己的 16 格深度：每条轨道可单独隐藏或锁定，隐藏后该深度的方块不再绘制、后面的方块自动露出，锁定后该深度不能再编辑；导出边界外的轨道不能编辑。编辑时，重叠的其他深度地形临时让开，区块外画面淡化为参考。点左上角的 **返回场景** 或按 **Esc** 返回。旧工程中的地形保留原有结构，从原 JSON 重新生成即可使用新的区块结构。

暂停播放并切到二维正视图，点区块时间轴的图层名切换编辑深度。可在第 0 帧、方块关键帧及其延续帧使用笔刷。开启**自动插入关键帧**后，放置或擦除方块会在当前帧建立独立的方块状态，前一帧保留原有方块。受遮挡或光照变化影响的 MC 图层也可能生成关键帧。关闭自动插入关键帧时，编辑会更新当前延续的方块关键帧。用 **定位** 点舞台可自动跳层，右键可列出同一位置的深度。面板的方块工具下拉只有 **定位 / 删除 / 放置** 三项。黑白箭头在区块里始终表示 **定位**：用箭头点画面只读取方块，下拉会自动回到 **定位**，不会因为先前选过放置或删除就把箭头变成方块笔刷。要改方块必须用下拉（或绘图工具栏与原生 **工具** 页的方块放置/擦除图标）切到方块笔刷，三处仍是同一个工具状态。在 **方块材质** 里点一个方块图标当颜料（支持搜索），然后在舞台上按住左键拖动：拖动过程中**不会即时落格**，经过的每一格都会被盖上带叉的方格（小叉叉）作为标记，松手时这些格子一次性落格并一次性重算光影。跨格拖动会补齐中间格子。两个工具都直接作用在 **时间轴选中的那一层**：放置会把该格的方块换成当前颜料，擦除会清空该格，不需要先给深度上锁（深度锁不阻止方块笔刷）。鼠标悬停时显示带叉的方格标出落点，指针同时换成精确的小十字（十字尖就是落点），所以格子按格吸附、手也跟得动。一次拖动算一步撤销；切换工具、切换帧或返回主场景会结束当前笔画（已画的部分保留）。按住左键放置或擦除方块时，当前图层的半透明彩色高亮持续显示。松手后高亮隐藏约 1.5 秒，再逐渐淡入。再次按下左键开始编辑时，高亮立即恢复。高亮随当前帧的方块状态更新。在可直接编辑地形的二维正视图中拖过方块关键帧时，舞台直接切换到该帧的方块内容。对没有元件实例、灯光或遮罩的方块场景，在「全部」标签中选中相机时也可直接切帧。光照可跨区块更新，结果随工程保存。角色请放到普通场景图层。

区块元件内部的时间轴从上到下按深度由近到远排列。例如 `MC Z 0–15` 区块的首行是 `MC Z 0`，末行是 `MC Z 15`。保存并重新打开工程后，双击舞台上的方块会选中当前区块内对应的深度。放置与擦除的落点按舞台上显示的网格对齐。

粉红色花簇、野花簇和枯叶堆贴在各自方格的底边，略微向下露出。16 px 方格中的贴图宽 16 px、高 1.52 px，其他格尺寸按比例缩放。重新打开旧工程时，仍关联方块格的整格贴图也会按此显示。它们属于原区块和深度层，选中该深度后可用方块擦除工具清除对应的格子。

Pink petals, wildflowers, and leaf litter sit along the bottom of their cells and extend slightly below the edge. Their textures are 16 px wide and 1.52 px high in a 16 px cell and scale with other cell sizes. Reopening an older project updates full-cell textures that are still tied to the block grid. They belong to their original chunk and depth layer. Select that depth and use the Block Erase Tool on their cells to remove them.

### 方块破坏与 MC 粒子 / Block breaking and MC particles

在二维正视图暂停播放，双击进入可编辑区块。用 **定位** 单击一个方块，或右键从同一位置的深度列表中选择方块。点选轮廓只记录破坏目标，不限制画笔范围。要一次破坏多格，在同一深度用 **Ctrl** 框选。点击方块编辑区或 **方块操作** 菜单中的 **添加破坏粒子**。隐藏、锁定和空格不能作为破坏目标。

1. 在 **破坏时间** 选择 **此帧**、延迟 1 至 4 帧，或输入 0 至 600 帧。多选时，**每格间隔** 为 0 表示同时破坏，正数表示按从左到右、从上到下的顺序逐格延迟，跳过空格。
2. **动画时长** 默认 12 帧，可输入 1 至 600 帧。例如从第 24 帧延迟 2 帧，第 26 帧移除方块并产生碎片，第 37 帧为最后一帧，第 38 帧起不再显示粒子。延迟期间可以开启 **破坏前裂纹**。**生成掉落物** 会同时显示一件小型掉落物，随效果结束消失。
3. 确认后，即使关闭自动关键帧，破坏也会写到指定帧。已有方块关键帧或补间横跨延迟区间时，先调整起始帧或延迟。后面的独立关键帧保留，可能重新显示方块。一次 **Ctrl+Z** 撤销本次方块和粒子操作。

从右侧 MC 图标打开 **MC 粒子**。按中文名或 ID 搜索 115 种常规粒子、方块破坏和 6 个组合预设。悬停查看动画，点击查看预览和参数。常规粒子使用程序绘制的像素图案，破坏碎片取自工程方块贴图。**添加到舞台** 从当前帧开始计时，以视口中心为原点，水平和垂直偏移以格为单位。**绑定选中对象** 按场景实例的位置或独立图稿层上单个对象的中心逐帧生成。每个曝光中只能有一个跟随图稿。

在 **静态碰撞体** 中可把选中图形或实例的外接矩形加入场景。开启 **落地碰撞** 时，生成过程会检测这些矩形及方块网格内的实心格。预览使用示意地面。修改目标运动、碰撞体或场景帧率后，从顶部列表选中效果，点击 **应用更改** 重新生成。相同输入和种子可重现运动。

每个效果单独占一层，保存后可重新打开。**转为逐帧** 保留位图关键帧并解除参数控制。手工改动粒子图层后，面板会阻止覆盖已有图稿。删除粒子图层不会恢复已破坏的方块。大范围选择或长时动画会产生较多图层、关键帧和素材。

Pause in the 2D front view and double-click an editable chunk. Use **Locate** to pick a block, right-click to choose its depth, or **Ctrl**-drag to select several cells at one depth. Choose **Add break particles** in Block editing or Block actions. Locked, hidden and empty cells are excluded.

Choose **Now**, a 1–4 frame shortcut, or a delay of up to 600 frames. A positive **Interval per block** staggers the selected blocks in row order, skipping empty cells. **Duration** defaults to 12 frames and accepts 1–600. Starting at frame 24 with a two-frame delay breaks the block at frame 26 and shows debris through frame 37. Enable cracks during the delay or add a temporary dropped item. The break creates a key even with Auto Key off. Existing keys or tweens during the delay may require a shorter delay. Later keys remain intact and can restore the block. Undo reverses the whole operation.

Open **MC Particles** under the MC icon. Search by name or ID, hover to preview and select an effect to adjust it. The library includes 115 regular effects, block breaking and six combinations. Regular effects use procedural pixel art. Debris samples the project texture. **Add to stage** starts at the playhead with offsets in block units from the viewport center. **Bind to selection** samples a scene instance or an artwork layer containing one object per exposure.

**Static colliders** captures axis-aligned bounds of selected shapes or instances. Collision uses these rectangles and solid terrain cells. The preview uses a sample floor. After changing motion, colliders or frame rate, choose the effect from the top list and click **Apply changes** to resample it. Each effect has its own layer. **Bake frames** keeps the bitmap keys and detaches the settings. Manual edits are protected from regeneration. Deleting the particle layer leaves block edits intact. Large selections and long durations can create many layers, keys and assets.

### 三维搭建 / 3D block building

在可编辑区块的二维正视图中停止播放，点击工具栏的 **三维搭建**，或打开 **方块操作 → 三维搭建**。窗口以透视视角显示当前帧、当前区块内的方块，最大为 16 × 16 × 16 格。预览按当前区块计算天空光、发光方块和光点的照明，方块交接处有平滑的明暗过渡。普通二维图稿和生物留在二维工作区。窗口使用硬件 Direct3D 11（功能级别 10.0 或更高），关闭时释放三维资源。播放和导出沿用二维画面。

- 中键拖动旋转，Shift + 中键平移，滚轮围绕光标缩放。从区块底面下方观察时，底部网格自动隐藏。点击 **适应区块** 恢复默认俯视角度。
- 放大时，贴图按原像素显示。缩小时，预览自动选用较低分辨率的贴图来减少闪烁。方块轮廓、网格和选框会根据显卡支持情况启用 4× 或 2× 多重采样抗锯齿。
- 左下角的小区块随视角旋转。**二维正面** 指朝向二维镜头的一面，可见时用主题色填充，转到背后时用虚线勾出。
- 在右侧选择材质或按 Alt 单击方块吸取。左键在方块表面或底部网格上放置，右键擦除。黑框跟随鼠标标出指向的方块或空地上的放置格，缩放时线宽保持不变。在起笔平面上拖动选中多格后，绿框表示放置，红框表示擦除。
- 松手即提交一笔，沿用时间轴当前曝光和自动关键帧设置。每笔需位于同一个可编辑场景层，避开已锁定、隐藏的深度。Ctrl + Z / Ctrl + Y 撤销或重做本次窗口中的修改。Esc 取消进行中的笔画，空闲时按 Esc 或点击 **返回二维** 保留已提交的编辑并关闭窗口。

默认使用工程贴图简化显示。点击 **模型资源…** 选择与场景版本匹配的 Java 版客户端 JAR 或包含 `assets/<命名空间>/blockstates`、`models/block` 和 `textures/block` 的 ZIP。路径仅在本次应用会话中记忆，点击 **模型资源… → 工程贴图** 可切回默认显示。新导入的可编辑工程保存剖面朝向和源文件提供的方块状态 `props`。旧工程缺失状态时选用兼容变体，缺少模型时使用简化形状。草呈十字交叉，花簇和枯叶堆贴地。动态方块实体、流体流动和邻接变化采用静态预览。

Stop playback in the front view of an editable chunk. Click **3D block building** on the toolbar or under **Block actions**. The perspective view shows blocks in the current frame and chunk, up to 16 × 16 × 16 cells. It calculates skylight, emissive block lighting and light points within the current chunk, with smooth shading where blocks meet. Ordinary 2D artwork and creatures stay in the 2D workspace. The view uses hardware Direct3D 11 (feature level 10.0 or higher). Closing it releases the 3D resources. Playback and export use the 2D artwork.

- Middle-drag to orbit, Shift + middle-drag to pan, and scroll to zoom around the pointer. The floor grid hides when viewed from below. Click **Fit chunk** to restore the default view from above.
- Zooming in preserves individual texture pixels. Zooming out uses lower-resolution texture levels to reduce shimmer. Block edges, grid lines and selection outlines use 4× or 2× multisample anti-aliasing when the GPU supports it.
- The miniature chunk at the bottom left rotates with the view. **2D front** marks the face toward the 2D camera. A solid fill shows the visible face and a dashed outline shows its position when hidden.
- Pick a material on the right or Alt-click a block to sample it. Left-click a surface or the floor grid to place a block. Right-click to erase. A black outline follows the pointer over a block or an empty floor cell and keeps the same line width as you zoom. When you drag across multiple cells on the starting plane, green outlines show blocks to place and red outlines show blocks to erase.
- Releasing the button commits one stroke using the current exposure and Auto Key setting. Keep each stroke on one editable scene layer and avoid locked or hidden depths. Ctrl + Z / Ctrl + Y undo and redo edits from this session. Esc cancels a stroke. When idle, press Esc or click **Back to 2D** to close the window and keep committed edits.

The default preview uses simplified shapes with project textures. Under **Model resources…**, choose a matching Java Edition client JAR or a ZIP containing `assets/<namespace>/blockstates`, `models/block`, and `textures/block`. The application remembers the path for the current session. Choose **Model resources… → Project textures** to return to the default view. New editable imports keep the section orientation and supplied block states (`props`). Older projects use compatible variants when states are missing. Missing models use simplified shapes. Grass uses crossed planes and ground cover lies flat. Block entities, fluids and connections are static approximations.

花簇的花冠保留贴图原色。导入时，枯叶堆按每格的 `biome` 使用原版干叶色图的群系基础色或群系指定颜色。缺少群系或群系未知时使用平原色。旧工程里的灰色枯叶堆要恢复逐格群系颜色，需要重新导入带 `biome` 的原始切片 JSON。

Flower faces retain their texture colors. Imported leaf litter uses the vanilla dry foliage base color or biome override for each cell's `biome`. Missing or unknown biomes use the plains color. To recover per-cell biome colors for gray leaf litter in an older project, reimport the original section JSON with `biome` values.

从素材库删除贴图后，使用这张贴图的旧方块仍记录在原深度。可用 **删除** 擦除该格，也可用其他材质覆盖。附近的方块可继续编辑。

在正视图选中 **MC 场景** 的外层时间轴图层，舞台会用图层色标出这一组有方块的位置，即使它们在其他地形后面。这一层中被更靠前的方块挡住、因此没有画到画面上的位置，用同一个图层色的透明度做呼吸：从与可见格相同的基础色淡到完全透明（约 1.2 秒），完全透明后停 3 秒，再淡回基础色。淡到完全透明时这些位置不画任何颜色，露出底下的真实画面。只有整列都被更靠前的不透明方块挡住的位置才呼吸；这一层在这些位置上有方块露出来的列保持基础色、不参与呼吸，所以两者不会互相覆盖。进入区块后，只有当前深度轨道在该区块内的方块会高亮，且不再显示遮挡呼吸。高亮不写进作品或导出画面。

在 MC 场景的二维正视图，打开 **文档 → 当前图层 → 编辑方式**。**方块搭建** 使用区块和方块笔刷。**图层编辑** 使用普通图层轮廓高亮。选择时间轴上的图层，再切到 **任意变形工具** 或 **扭曲工具**，工具会自动框选该层当前帧的可编辑内容。拖动框内可以移动，隐藏或锁定的图层不会被选取。整层平移后，可以切回 **方块搭建**，在新位置继续编辑。改变方块形状或格距的编辑需先撤销，才能继续搭建。

In the 2D front view of a Minecraft scene, open **Document → Current layer → Editing mode**. **Block building** uses chunks and block brushes. **Layer editing** uses standard layer outlines. Select a timeline layer and switch to **Free Transform** or **Distort** to frame the editable content on that layer at the current frame. Drag inside the frame to move it. Hidden and locked layers are excluded from selection. After moving an entire layer, switch to **Block building** to continue editing it in its new position. Undo edits that changed the shape or spacing of the blocks before resuming block building.

时间轴切换图层时，舞台为当前图层的每个区块绘制独立轮廓。用选择工具单击某个区块，随后切换到变形工具，即可单独移动该区块。直接从时间轴切换图层后使用变形工具，可以一次框选整层。如果单独移动区块改变了同层区块之间的间距，需先撤销该移动才能切回方块搭建。

在「图层编辑」中点选方块贴图，会选中它所属的整个区块。选中后只显示实际选区的轮廓，检查器显示区块名称。使用选择工具可直接拖动区块。按住 Shift 可以增减所选区块。

普通位图覆盖在区块轮廓内时，点击位图可选中并拖动它。已选中多个区块时，从选区内拖动可一起移动这些区块。

选中区块后按 `Ctrl+C`，切到同一工程或另一工程的其他场景，在二维正视图选中可见、未锁定的普通内容图层，按 `Ctrl+V`。弹窗默认选择 **保留区块**，粘贴后仍可逐块选中和拖动。区块保留群系染色、四角光照、树叶采样偏移和相邻贴图的像素对齐。目标场景原有的方块网格继续独立编辑。

远景可以选择 **烘焙为无损位图**。引擎按源贴图分辨率把当前区块的颜色、光照和透明度写入 PNG，放到目标图层。超过单边 8192 像素或穿插其他图稿时会分成多张。每张图片可整体移动、变形和做动画。将图片转成元件、翻转或调色后，在二维正视相机的观察和取景模式下，仍可透过图片的透明区域看到下方图层。

需要逐块修改时可撤销本次粘贴，重新粘贴并选 **保留区块**。含旋转、变形或隐藏贴图的区块请用 **保留区块**。按 `Esc` 可取消粘贴。在同一场景内粘贴或只复制普通图片、元件时直接粘贴。

选中装有已粘贴区块的图层时，每块地形只显示一个外框。用选择箭头从框内按下并拖动即可移动该区块，框内没有贴图的位置也可以起拖。早期版本粘贴并保存的区块重新打开后会恢复贴图接边的像素对齐。 / Selecting a layer with pasted terrain shows one outline per piece. Use a selection arrow to drag a piece from anywhere inside its outline. Reopening a project restores shared pixel alignment for terrain pasted by earlier versions.

When you switch timeline layers, the Stage outlines each chunk on the active layer. Click a chunk with a selection arrow and activate a transform tool to move that chunk on its own. Switch layers in the timeline and activate a transform tool to frame the entire layer. If moving one chunk changes the spacing between chunks on the same layer, undo that move before returning to Block building.

In Layer editing, clicking a block tile selects its entire chunk. Once a selection exists, only the selection outline is shown, and the inspector shows the chunk name. Drag a chunk directly with a selection arrow. Hold Shift to add or remove chunks from the selection.

Select chunks and press `Ctrl+C`. Switch to another scene in the same project or another project. In the 2D front view select a visible, unlocked content layer and press `Ctrl+V`. The default **Keep chunks** choice preserves biome tints, corner lighting, leaf texture offsets and shared pixel edges. Select and move each pasted chunk independently. The destination block grid remains independently editable.

For a distant background choose **Bake lossless PNG**. The engine captures the tiles' current colors, lighting and transparency at source texture resolution and places the PNG on the destination layer. Images split at 8192 pixels per side or where other artwork intervenes. Move, transform or animate each image as a whole. To edit individual chunks, undo the paste and paste again with **Keep chunks**. Use **Keep chunks** for rotated, distorted or hidden tiles. Press `Esc` to cancel. Pasting within the same scene or copying only ordinary images or symbols skips this prompt.

在二维正视图中拖动地形前方的普通图层对象时，支持区块批量绘制的地形在拖动和松手时使用相同的像素对齐方式。

In the 2D front view, batched terrain keeps the same pixel alignment while you drag and release artwork on layers in front of it.

在二维正视图中，选中全部可见的常规地形区块后拖动，舞台会复用区块贴图来显示拖动预览。松开鼠标后提交位置，可以一次撤销整次移动。拖动时按 Esc 可以取消。

In the 2D front view, dragging all visible chunks of regular terrain reuses the chunk textures for the preview. Release the mouse to commit the move as one undo step. Press Esc during the drag to cancel.

点外层图层左侧的眼睛可隐藏或显示整组区块。进入区块后，16 条内部轨道各自管这个元件的一格深度：隐藏会让该深度的方块消失（后面的方块随之露出），并**当作空气参与全局光照**——光会透进这一格深度，露出来的方块重新受光，相邻区块的光影也一起更新；锁定只禁止编辑该深度，不隐藏。改动即时生效，返回主场景前会弹一次确认。隐藏后，这个区块后面的深度会自动显示出来，洞里看到的是主场景里会看到的真实地形，而不是空白背景。隐藏和锁定随工程保存，可撤销。

New editable terrain uses 16×16×16 sections. **MC Scene Layers** shows one outer layer per 16 blocks of exported depth, and **MC Symbols** groups the tiled chunks by that layer. Each chunk name also states its depth range (for example `Z 0–15`), so same-coordinate chunks in different layers stay distinguishable. Select the desired outer layer before double-clicking overlapping chunks on the front-view stage, or open a chunk from the library. Its timeline has 16 depth tracks that belong to that chunk alone: hiding a track stops drawing that depth, reveals the blocks behind it and counts the slice as air for lighting, so the revealed blocks and neighbouring chunks re-light with it; locking a track only blocks edits there. Edits apply immediately and returning to the main scene asks for confirmation once. Tracks outside the exported bounds are read-only. Other terrain at the same stage position is temporarily hidden — except the depths behind a hidden depth, which stay visible so the hole shows the real terrain instead of empty background — and the rest of the stage fades. Press **Esc** or choose **Back to scene** to return. Existing terrain retains its layout until reimported.

Inside an MC chunk, the timeline lists depths from nearest at the top to farthest at the bottom. For example, the first row in chunk `MC Z 0–15` is `MC Z 0` and the last is `MC Z 15`.

In the front view, selecting an outer MC timeline layer tints its occupied cells on the stage, even behind other terrain. Inside a chunk, only the selected depth within that chunk is highlighted. The tint is an editor overlay and is not exported.

Use the eye beside an outer layer to hide or show the entire group. Inside a chunk the 16 tracks each control one depth of that chunk: hiding removes that depth's blocks (the blocks behind them appear) and counts the slice as air for lighting, so light reaches the revealed blocks and neighbouring chunks re-light with it; locking only blocks edits there. Edits apply immediately and returning to the main scene asks for confirmation once. Hidden and locked depths are saved with the project and can be undone.

**计算场景光照** 默认开启。引擎用剖面内的立体方块和空气计算天空光、火把等常见发光方块的光，以及方块边角的接触阴影。不读取导出的亮度，也不添加阴影 PNG 或叠片。天空光从剖面顶部进入；剖面以外的遮挡、光源和游戏昼夜不参与计算。光照剖面的空间上限是 8,388,608 格（含空气）；超出时需缩小导出范围。

生成前可在 **场景布局 → 光影档位** 选择 **低 / 中 / 高**。低保留原本的高对比表现，中保留更多阴影里的纹理，高（默认）给地平线以下的前沿人工剖面补光，并计算近处台阶和岩壁的局部接触阴影。补光只改变显示，不会为洞穴或方块背后增加光源。后方可见面从紧邻其正面的空气格采光，不借用前沿洞口；狭窄井道的天空光显示还会随深度和围合程度衰减。实际天空光等级沿无遮挡的竖井向下传播不衰减，横向传播和穿过滤光材质时衰减。火把和光点会照亮洞内外露面。实体剖面保留天空光、剖面补光和材质自身发光，附近光源不会使它变亮或染上暖色。开合洞顶会更新整条竖井，而不只更新洞顶附近。天然洞穴和挖开的洞使用同一套规则。所有档位都支持实时编辑，档位随场景保存；已有场景要完整采用修正后的初始光影，请从原 JSON 重新检查并生成。

**场景布局 → 夜视** 默认开启，在任一光影档位下抬高暗部亮度，保留接触阴影、天空光和火把的实时变化。想保留深黑阴影，可在生成前关闭。夜视不使用导出的亮度，也不会改动已有场景；要应用到旧场景，请用原 JSON 重新生成。

**剖面范围** 在导入时固定，每列记录一条地平线，点 **方块编辑 → 显示剖面范围** 可以查看。前沿切片在地平线及以下使用剖面补光，地平线上方的方块使用普通面着色；树叶、草等 `occlude: false` 方块，以及原版原木、木头、菌柄、菌核和竹块，不用于抬高地平线，但仍参与原有遮挡、滤光和光照传播。兼容可选的 `covered` 标记；实际 OrthoCamera JSON 通常没有此标记，此时按前沿最上面的非树干遮挡方块推断，而不是把导出的 `faceSky: 0` 当成被埋住的证据（黑暗洞穴的正面空气也可能没有天光）。悬垂地形仍受这一推断的限制。挖洞或放置方块不移动已记录的地平线；旧工程的逐格记录仍按每列最上方记录迁移。

进入区块后，左键点击区块框外，或用 **定位** 点击当前深度的空白处，彩色蒙版会隐藏约 1.5 秒，再逐渐淡入。如果空白处能看到其他深度的方块，定位仍会跳到对应图层。再次点击空白会重新计时。蒙版隐藏或淡入时，用 **定位** 点中可见方块，蒙版会立即恢复到正常透明度。工具页和扩展页的材质缩略图使用方块保存的生物群系颜色。发光材质带有太阳角标，悬停时显示“光源”。红石灯的熄灭版和点亮版分别使用 `redstone_lamp.png` 和 `redstone_lamp_on.png`。手绘时选择带太阳的版本即可放置亮灯。导入时按 `props.lit` 选择亮灭贴图，铜灯还会区分通电状态和氧化程度。红石矿石的两种状态共用贴图，激活时发光。同一贴图有多个染色版本时，当前区块用得最多的颜色排在前面。

在区块正视图中，点击工具页或扩展页的材质缩略图会切换到 **放置方块**，再次点击已选材质也可以从删除或定位切回放置。工具栏的方块加号、方块减号和斜线切面分别表示放置、删除和剖面绘制。材质搜索框上方可调整 **笔刷大小（格）**，也可从 **方块操作** 选择一次性操作。

- **吸管**：按住 `Alt` 左击可见方块吸取材质，保留当前工具和编辑深度。
- **笔刷与直线**：画笔和橡皮共用 1–16 格的方形笔头。按住 `Shift` 开始拖动可预览直线，松手提交最后一条线。笔画限于当前区块，有选区时只影响框内。
- **框选**：按住 `Ctrl` 左键拖动，框选当前层。舞台获得焦点后可用 `Ctrl+C`、`Ctrl+X`、`Ctrl+V` 和 `Delete`，菜单还支持移动、水平翻转和垂直翻转。粘贴或移动时点击目标左上角，整个矩形须在区块内，空格保留目标内容。退出区块会清空方块剪贴板。`Esc` 取消待执行操作并清除选区。
- **材质替换**：先在材质列表选目标材质，再从 **方块操作** 选择替换，点击当前层的原材质。只替换选区中匹配的方块，未框选时范围为当前区块的当前层。每次批量修改可一步撤销。

生成时需开启 **计算场景光照** 才能使用剖面绘制。进入区块编辑后，工具栏的 **剖面绘制** 默认关闭，只能在时间轴选中 **MC Z 0（剖面）** 时开启。用方块画笔补画地形时，开启后新画的方块使用剖面光照，关闭后新画的装饰使用普通外露面光照。开关只影响后续笔画，切到其他层时会关闭并变灰，切回来需要手动开启。方块的光照类型随工程保存，也会随笔画一起撤销或重做。

While editing a chunk, left-click outside its border or use **Locate** on an empty cell at the current depth to hide the layer tint. Locate still selects a visible block at another depth through an empty cell. It fades back in after about 1.5 seconds. Clicking an empty spot again restarts the delay. While the tint is hidden or fading in, click a visible block with **Locate** to restore the tint immediately. The Tools and Extension palettes show the saved biome tint of each material. A sun badge marks emissive materials. Hover over one to see “Light source”. Choose `redstone_lamp.png` for an unlit lamp or `redstone_lamp_on.png` for a lit lamp. Import uses `props.lit` to select the texture. Copper bulbs also distinguish power and oxidation. Redstone ore uses a single texture and emits light when active. When a texture has several tints, the most common one in the current chunk appears first among its variants.

In the front view of a chunk, click a material in either the Tools or Extension palette to switch to **Place block**. Click the selected material again to return from Remove or Locate. The cube with a plus places blocks, the cube with a minus removes them, and the hatched face toggles Section Drawing. Set **Block brush size** or choose a one-shot **Block actions** command above material search.

- **Sample** with `Alt` + left-click on a visible block. The active tool and editing depth stay selected.
- **Paint and erase** with a shared square brush 1–16 cells wide. Hold `Shift` when starting a drag to preview a straight line. Release to commit the final line. Strokes are clipped to the active chunk and any selection.
- **Select** by holding `Ctrl` and dragging with the left button on the active depth. With the Stage focused, use `Ctrl+C`, `Ctrl+X`, `Ctrl+V` and `Delete`. The menu also offers move and horizontal or vertical flips. Click the top-left destination to paste or move. The full rectangle must fit inside the chunk. Empty cells preserve destination content. Leaving the chunk clears the block clipboard. `Esc` clears the pending action and selection.
- **Replace** by choosing the target material in the palette, choosing the replacement command under **Block actions**, then clicking a source block on the active depth. Matching blocks change within the selection or, without a selection, across that depth of the current chunk. Each batch edit takes one undo step.

Enable **Block lighting** when generating the scene to use section drawing. In chunk editing, **Section Drawing** starts off and can only be enabled on the **MC Z 0** track. With it on, the Block Paint Tool gives newly painted blocks cut-face lighting. With it off, newly painted decoration uses exposed-face lighting. The toggle affects future strokes only. Switching tracks turns it off and disables it until you return to the section track. Each painted block's lighting type is saved with the project and follows stroke undo and redo.

旧工程中将树干顶端误记为地平线的列会一次性迁移到下方地形；修正版本随工程保存，后续把地面改成原木不会再次移动边界。进入区块编辑时会重新计算规则方块的显示阴影，首次编辑也会同步尚未刷新的旧阴影，避免原有树干与同深度、同采光的新画树干使用两套明暗。刷新不改变方块内容、顺序或材质染色，已单独变换或拆散的位图不自动改写。已有工程仍沿用保存的光影档位与夜视设置。

地平线上方、最前沿新增方块的正面按剖面外的无遮挡天光显示，不从自身实体内部取光，也不把同平面相邻方块当作正面遮挡。因此连续放置 8×8 土墙不会出现边缘亮、中心发黑的假阴影。这只影响外露正面的显示采样，不为剖面内或后方洞穴增加天光；后方真实遮挡、火把光与接触阴影仍按原有体积计算。

从地表垂直挖井时，真实天空光继续沿井内无遮挡空气向下传播；井壁和井底之外的人工剖面补光不再混入地平线以下井内空气的亮度，避免跨实心方块和矿石边界出现发白光带。补光仍保留地表边缘的平滑过渡，火把传播及后方可见面的真实采光不变。已有场景需要重新生成，或在受影响区域编辑以刷新保存的着色。

井壁的天空光显示会按上方空气通道的累计围合程度衰减：通道越窄、进入越深，井壁越暗；开口较宽时衰减较弱，无遮挡露天区域不按绝对高度变暗。这是显示采光近似，不是完整的路径追踪或光影 Mod 复刻；实际天空光等级仍沿直通天空的空气保持不衰减，火把等局部光源独立计算，夜视保留暗部亮度下限。挖宽、封口、重新打开和撤销恢复后会重新计算；旧场景需要重新生成或编辑受影响区域以刷新已有着色。

Visible shaft walls use a depth- and enclosure-dependent skylight display falloff: narrow shafts become darker farther below their opening, while wider openings attenuate less and unobstructed outdoor faces do not darken with absolute altitude. This is a display approximation, not path tracing or a shader-mod reproduction. Direct skylight levels remain unchanged; torches keep their own propagation and night vision retains its brightness floor. Widening, closing, reopening or restoring a shaft refreshes its shading. Regenerate older scenes or edit the affected area to update stored shading.

所有井宽使用同一条显示衰减曲线：逐层测量空气通道在水平和纵深方向两侧实体之间的实际净宽，以较窄的受围合方向为准，按累计“深度 / 半开口宽度”计算天空可见度，不再仅搜索附近四格，也不按最近墙距的平方衰减。同样的深宽比例得到相同的显示采光；宽井在同一深度自然更亮，但继续向下仍会变暗，不存在切换算法的宽度门槛。完全敞开、没有相对两侧实体的方向不累计围合遮挡；模型边界以外的未知地形不当作墙体。高档井壁使用低于人工剖面补光的暗部下限，夜视也保留这一区分。现有接触阴影保留，不额外绘制黑色轮廓，不限制火把照明或无遮挡地表的满亮度。改变通道宽度时刷新该高度以下的横向显示范围，避免宽井远端保留旧着色。

All shaft widths use one display curve based on accumulated depth divided by half the actual clear opening width. Width is measured between opposing solid walls along both horizontal axes, using the narrower enclosed direction, without the former four-cell search cutoff or nearest-wall inverse-square weighting. Equal depth-to-width ratios produce equal display skylight; wider shafts naturally look brighter at the same depth but still darken farther down. An unbounded direction contributes no enclosure, and unknown terrain outside the imported volume is not treated as a wall. High-quality shading and night vision retain separate ambient floors for ordinary faces and cut sections. Existing contact shadows, torch lighting and full outdoor brightness remain. Width edits refresh the downstream horizontal display range, including faces beyond the ordinary block-light radius.

洞道转弯时，间接天空光会继承进光路径上的遮蔽，避免弯后墙面突然变亮。

Indirect skylight in bends retains the shading from its incoming path, avoiding abrupt bright patches on cave walls just past a turn.

正视图下，按近邻模式绘制的方块贴图在缩放后共用屏幕像素边界，避免相邻方块之间露出细线。舞台顶部的「网格」透明度只控制参考线，与方块接缝无关。

在场景的二维正视图中按 Enter 预览剖面时，独立地形场景直接按时间轴播放。Direct2D 在同一段曝光内复用方块贴图，播放到新的曝光时更新地形画面。

调整图层顺序时，Direct2D 按新顺序绘制地形，并复用像素内容相同的区块贴图。

重新排列地形与普通位图图层时，位图的高亮轮廓仍随遮挡更新。完全被不透明地形盖住的轮廓会隐藏，露出的边缘仍可见。

When you reorder terrain and ordinary bitmap layers, the bitmap highlight follows the new stacking order. Opaque terrain hides covered outlines and leaves exposed edges visible.

Press Enter in the 2D front view to preview a standalone terrain scene on the timeline. Direct2D reuses block textures throughout a held exposure and updates the terrain display when the exposure changes.

重新从剖面 JSON 生成时，支持的草、蕨类及树叶会按 `biome` 群系染色。标准草方块侧面只染上方草层，保留泥土原色；没有群系的方块、雪面和已有固定颜色的樱花叶不染色。染色独立于光影档位，随工程保存，不会在贴图目录生成新文件。

开启方块光照时，原版透光树叶会按周围叶片与近侧遮挡的分布计算四角环境遮蔽（AO）。树冠密集处、下侧和相互遮挡的叶团会形成更深的阴影，附近实体方块也会接收树叶的部分遮蔽。叶块保留贴图透明度及原有滤光效果。重新生成场景或进入旧工程的区块编辑可刷新初始帧的树叶光照，放置、删除或隐藏叶块会更新受影响的着色。

With block lighting enabled, translucent vanilla leaf blocks use local foliage density and nearby obstructions to calculate ambient occlusion at each corner. Dense canopy interiors, undersides and overlapping clusters receive deeper shadows. Nearby solid faces also receive partial foliage occlusion. Leaf texture alpha and light filtering are preserved. Regenerate a scene or enter chunk editing in an existing project to refresh initial-frame foliage shading. Placing, removing or hiding leaves updates affected shading.

正视图中，原版透光叶块会按方块位置和深度错开贴图采样，让暗处的叶片从前层缝隙露出，并打散叠加后重复的环形空隙。贴图像素按原朝向循环取样，偏移随工程保存。重新生成场景可应用此效果，已有可编辑场景也可进入区块编辑刷新第 0 帧。

In the front view, translucent vanilla leaves use texture offsets based on block position and depth. Shaded leaves can show through gaps in front, and the offsets break up repeated rings of transparency. Sampling wraps around the original texture orientation, and the offset is saved with the project. Regenerate a scene to apply this effect, or enter chunk editing in an existing editable scene to refresh frame 0.

在 **舞台编辑** 里用 **放置** 选择 `minecraft:torch`（需要 `torch.png`），火把放下或用 **删除** 擦掉时，周围的明暗和暖色马上重新计算。堵住开口、移除洞顶也会更新光照。编辑只重算受影响的区域，播放时复用结果。光照结果支持撤销并随工程保存。关闭 **可编辑场景层** 时只生成初始光照，不能用方块工具修改。编辑会露出缺图方块时会被拒绝。旧场景不改外观，要使用新光照请用原 JSON 重新生成。

**Grid layers** retains hidden blocks and uses one timeline layer per depth. Pause playback and switch to the 2D front view. Enable **Edit on Stage**, then select a layer in the timeline, click with **Locate**, or right-click to choose a block. The brush works at frame 0, at block keyframes, and on their held frames. With **Auto Key** enabled, placing or erasing blocks keys the block state at the playhead and preserves the previous frame. MC layers affected by changes in occlusion or lighting can also receive a keyframe. With Auto Key off, edits update the block keyframe held at the playhead. Opening a chunk adds **Block Paint Tool** and **Block Erase Tool** to the drawing toolbar and to the native **Tools** page, but the extension panel's **Block tool** list is what decides between **Locate**, **Remove block** and **Place block**. In a chunk the black and white arrows always mean **Locate**: clicking with an arrow only reads blocks and switches the list back to **Locate**, so an earlier place or remove choice never turns an arrow into a block brush. Changing blocks therefore needs **Place block** or **Remove block** in the list (or the toolbar/tools page icons), and all entry points share one tool state. Pick a block tile under **Block material** (search supported) as the pigment, then press and drag on the Stage: nothing is written while the drag runs, every cell the pointer crosses gets a square with a cross as a marker, and releasing the button lands those cells at once with one lighting pass. Crossed cells are filled in. Both tools act on the layer selected in the timeline: paint replaces the block in that cell with the current pigment and erase clears it, without locking the depth first (a depth lock does not stop the block brush). Hovering shows the target cell as a square with a cross and the pointer becomes a precise crosshair whose tip is the exact point, so the cell stays snapped to the grid without the hand losing its reference. One drag is one undo step, and switching tools, frames or returning to the main scene ends the stroke (what was already applied stays). The translucent layer tint stays visible while you hold the left mouse button to place or erase blocks. When you release the button, the tint disappears for about 1.5 seconds and then fades back in. Starting another stroke restores it immediately. The highlight follows the block state at the playhead. When scrubbing across block keyframes in an editable 2D front view, the Stage switches directly to the blocks for that frame. This also applies when a camera is selected in All for a block scene without symbol instances, lights, or masks. **Erase** and **Stamp block** are gone from the panel: every block edit now runs through the stroke brush of **Remove block** or **Place block** on the layer selected in the timeline. **Block lighting** calculates sky light, common emissive blocks such as torches, and contact shadows from the section geometry. No exported light levels, shadow textures, or overlays are used. The top admits sky; the calculation does not model lighting or obstructions beyond the section or the game's day/night cycle. The lighting volume is limited to 8,388,608 cells, including air.

After saving and reopening a project, double-click a block on the Stage to select its depth within the opened chunk. Painting and erasing snap to the grid shown on the Stage. If a texture was deleted from the Vault, you can still erase its cells, paint them with another material, or edit nearby blocks.

Under **Scene layout → Lighting quality**, **Low** retains the original high contrast, **Medium** preserves more texture in shadows, and **High** (default) adds display-only fill on the front cut and detailed local shadows under nearer ledges. The fill does not add a light source to the cave. Torches and light points illuminate exposed cave surfaces. Solid cut faces retain skylight, cut fill and their own emission without picking up brightness or warmth from nearby sources. Edits update lighting in every grade. Regenerate from the source JSON to change the grade or use the revised High profile on an older scene.

**Scene layout → Night vision** is on by default. It lifts dark tones in any quality grade without replacing contact shadows, skylight or live torch lighting. Turn it off before generating for darker shadows. Regenerate older scenes from the source JSON to apply it.

**Terrain range** records a fixed horizon per column on import. Front-slice cells at or below it use cut-face fill; cells above it use ordinary face shading. Non-occluding foliage and vanilla logs, wood, stems, hyphae and bamboo blocks do not raise the horizon; their existing occlusion, filtering and light propagation remain intact. Optional `covered` marks are supported; OrthoCamera exports without them fall back to the topmost occluding non-trunk front-slice block. Overhangs remain a limitation of this inference. Exported light levels are not used as burial markers. Deeper visible faces sample their adjacent front air, not the section's front opening or an artificial distance falloff. Skylight travels down unobstructed shafts without loss. Roof edits update the whole affected shaft, and torch edits update the front cut as well as deeper faces.

Legacy columns whose horizon incorrectly starts at a tree trunk migrate once to the terrain below. The correction version is saved, so replacing ground with timber later does not move the boundary again. Entering chunk editing recomputes regular block shading, and the first edit also synchronizes unrefreshed saved shading, keeping imported and painted trunks consistent at the same depth and exposure. Refreshing preserves block content, order and biome tint; individually transformed or broken-apart bitmaps are not rewritten. Saved lighting quality and night vision settings remain unchanged.

Above the fixed horizon, newly placed blocks on the front slice sample unobstructed exterior skylight for their visible faces, not their own solid interiors or coplanar neighbours as occluders. An 8×8 dirt wall therefore has no artificial bright rim and dark centre. This display sample does not inject skylight into the volume or rear caves; rear occlusion, torch light and contact shadows retain the volume calculation.

When digging a vertical shaft, actual skylight still travels down unobstructed shaft air. Display fill on the artificial cut excludes shaft-air brightness below the fixed terrain horizon, avoiding pale bands across solid walls, the shaft floor and ore boundaries. Surface-edge smoothing, torch propagation and actual lighting on exposed rear faces remain intact. Regenerate existing scenes or edit the affected area to refresh stored shading.

Displayed skylight on shaft walls attenuates with accumulated enclosure along the air column: deeper, narrower passages appear darker, while wider openings attenuate less and unobstructed outdoor areas do not darken solely with absolute height. This is a display-lighting approximation, not full path tracing or a shader-mod reproduction. Actual skylight levels still travel down open shafts without loss; local torch light is independent and night vision retains its shadow brightness floor. Widening, closing, reopening and undo restoration recompute the result. Regenerate older scenes or edit affected areas to refresh stored shading.

In the front view, nearest-neighbor block textures share screen-pixel edges when zoomed, preventing lines between adjacent tiles. The Stage grid opacity controls only the reference grid.

When regenerated from section JSON, supported grass, ferns and foliage use the exported `biome` to resolve their tint. A standard grass-block side colors only the upper grass layer; dirt, snowy faces, fixed-color cherry leaves and blocks without a biome are left unchanged. Tint is saved with the scene, works independently of lighting quality, and does not create any texture files.

**Place** or **Remove** `minecraft:torch` (requires `torch.png`) to change the surrounding brightness and warmth. Only the affected area recalculates, and playback reuses the result. Lighting supports undo and survives save/reopen. Without **Grid layers**, the same initial lighting is generated but cannot be edited with these tools. Edits that would reveal a missing texture are blocked. To use the new lighting in an older scene, regenerate it from its original JSON.

已保存的场景不依赖扩展安装包。 / Saved scenes do not require the extension package.

### 场景画布与背景 / Scene Canvas And Background

在左上角横向主菜单中选择 `File → Canvas & background… / 文件 → 画布与背景…`，或未选择对象时的文档信息面板点击 **Canvas & background… / 画布与背景…**，设置当前活动场景的画布。主菜单使用紧凑文字和中性悬停底色，高对比度模式沿用系统选中色。变换与设置在编辑菜单，文本与导入在插入菜单，面板和层级入口在视图菜单。每个场景独立保存；基础绘制中的元件仍保持透明，画布设置不改变元件内容或编辑器外围的工作区底色。

空场景尚未设置画布时，切换到场景与动画工作区会立即弹出“画布与背景”对话框，询问是否设置画布。可以点击“取消”继续使用无画布场景；取消或关闭弹窗会记住本次选择，之后切换工作区不再反复询问。点击“应用”完成设置后同样结束提示。未选择对象时的文档信息面板仍保留“画布与背景…”入口，可随时重新设置。平移、缩放和切换工具不会自动创建画布或背景。

Switching to Scene & Animation with a scene that has no canvas immediately opens the Canvas & background dialog. Cancel keeps the scene canvas-free and remembers that choice, so later workspace switches do not ask again; Apply also ends the prompt. The document info panel keeps the Canvas & background… entry for later changes. Panning, zooming and switching tools never create a canvas or background automatically.

- **画布**：提供标准 `640 × 480`、高清 `1280 × 720`、全高清 `1920 × 1080`、4K `3840 × 2160`、竖屏 `1080 × 1920` 和方形 `1080 × 1080` 预设，也可输入 1–32768 像素的宽高，锁定比例或交换横竖。改变尺寸以场景原点为中心改变边界，不缩放、移动或删除已有对象，不改动关键帧或镜头位置；镜头“跟随场景”使用所设画布比例，独立画幅预设不变。
- **背景**：可选无背景、纯色或图片。无背景在编辑器中以棋盘格表示透明；纯色支持自选颜色和不透明度。背景位于内容下方，不参与普通选择、擦除、图层遮罩或场景灯光。需要透视、受光或动画的背景图，应作为普通图片对象放入场景。
- **图片**：可以选择项目内图片或外部文件。外部文件仅在点击“应用”后导入素材库，随工程保存，不依赖原电脑上的图片路径。完整显示保留整张图片，铺满画布等比裁切超出部分，原始大小按源像素放置。缩放、显示宽高始终等比；偏移使用画布像素，可居中、对齐或让画布匹配图片尺寸。图片背景的留白/透明区域还可设置底色。原图尺寸只读。
- **编辑与预览**：舞台可以压暗画布外区域，但仍允许在画布外编辑；背景不被误选。2D 前视画布随视图平移缩放，Reference 3D 和非前视参考视图以画面底图显示，不是三维平面。应用后可 `Ctrl+Z` 撤销画布设置，`Ctrl+Y` 或 `Ctrl+Shift+Z` 重做；文字/数值编辑框仍保留自身编辑按键。取消弹窗不修改画布或背景设置；首次进入场景时的取消只记录“不再自动弹出”，不会创建画布或背景。旧工程不会自动增加白底或画布。

画布尺寸、背景缩放、偏移和不透明度使用统一数值输入，分别显示 px 或 %。选择背景图片后在后台加载预览，加载期间不能应用未完成的图片设置；切换图片或关闭窗口后，旧请求不再覆盖当前预览，其资源会释放。底层已开始的图片解码可能继续完成，但结果不会重新显示到已关闭或已切换的窗口。

Canvas size, background scale, offsets and opacity use the shared numeric controls with px or % units. Image previews load in the background; Apply waits for a usable preview. Switching the image or closing the dialog invalidates older results and releases their resources, although an already-started decoder may finish its work.

左侧上方显示画布预览和当前尺寸，下方的预设卡片采用横向排版，显示画幅示意、名称和像素尺寸。右侧集中显示画布尺寸和尺寸参考：宽度、高度上下排列，沿用检查器“位置与大小”面板的浅底输入框，比例锁位于两行之间，下方显示宽高比、横竖方向、像素总量和宽高比参考。背景类型及对应选项按状态显示：无背景时隐藏颜色与图片行，纯色时隐藏图片行；项目内没有可用图片时不再显示空的项目图片下拉框，只保留浏览外部图片。图片适配、显示宽高、偏移、对齐和原图尺寸等图片专属项只在选择图片后出现。「高级设置」默认折叠；折叠只隐藏控件，不重置已有设置；右侧滚动时，左侧预览和底部应用按钮保持可见。

参数行按标签 48% / 输入 52% 分配宽度，字段标签使用与检查器一致的浅色次级文字；画布宽度和高度上下排列，输入框使用轻量外观、强调数值和 32 像素逻辑高度，未悬浮或未聚焦时隐藏输入框底色，两行之间居中放置比例锁。背景类型、项目图片和图片适配的下拉框沿用标准字段高度与标签字号，收起状态与相邻输入框对齐；展开菜单保留原有字号、行高及键盘选择行为。首次设置画布时默认选择白色纯色背景；已有画布的无背景、纯色或图片设置保持原值，取消弹窗不会创建背景。

Parameter rows use 48% label / 52% input columns, with the same muted secondary field labels as the inspector. Canvas width and height are stacked vertically; the fields use a lightweight look, accent values and a height of 32 logical pixels, hiding the field fill and border until hover or focus, with a ratio lock centered between the two rows. The reference row shows the reduced ratio, orientation and megapixel count. Background type, project image and image-fit selectors use the standard closed-field height and label typography, aligned with adjacent inputs. Popup typography, row heights and keyboard selection remain unchanged. A newly configured canvas defaults to a white solid background; existing None, Solid and Image settings are preserved, and canceling never creates a background.

相机观察窗包含场景背景，透明棋盘格、画布外压暗和边框属于编辑辅助，不烘焙进相机预览。当前元件 SVG 导出仍只导出元件本身，不附带场景画布或背景。从 **文件 → 导出动画…** 可以选择是否包含画布背景。

启用 **MC 场景生成** 扩展并重启后，在场景工作区打开 **文档 → 画布与背景 → 背景类型 → MC 环境**。应用后会打开右侧 MC 图标下的云月子栏。也可以直接点云月图标，选择 **启用 MC 环境**。相邻的场景子栏负责导入和方块编辑。切换背景类型会保留环境参数，关闭扩展后已保存的天空仍可显示。

在 **世界** 中选择主世界、下界或末地。主世界支持晴天、雨天、雪天和雷暴。**时刻** 可选日出、正午、日落或午夜，也可直接输入小时和分钟。含 `dayTime` 的新导入场景会预填对应时刻。开启自动昼夜后，1 倍速下播放 20 分钟经过一天。在两个不同帧打开 **时刻关键帧** 并分别设置时间，天空就会按时间向前过渡，例如从 23 点经过午夜到次日 1 点。关键帧优先，首尾以外保持最近的时刻。清除关键帧后可再次开启自动昼夜。

**天空** 可调地平线高度、星空和晨昏霞光。展开 **天体** 可分别开关太阳和月亮、调整大小和选择月相。**云层** 可调云的厚度、移动速度和镜头视差。天空绘制在场景内容后方，方块保留原有光照。拖动数值可预览，松开后可一次撤销。导出动画时勾选画布背景即可包含天空。

太阳、月亮和云朵的大小以画布短边为基准。**100%** 表示当前画布的默认大小，调整画布尺寸后会保留你设置的倍率。加宽画布时，云层向两侧延伸，星星的数量随画面面积调整。长边超过短边的 8 倍时，云朵和星星改用长边的八分之一作为缩放基准。

在 **扩展 → Minecraft Scene → 天气贴图目录…** 选择本地资源包的 `assets/minecraft/textures` 或结构相同的 `textures` 目录。目录下应有 `environment/rain.png`、`environment/snow.png` 和 `particle/splash_0.png` 至 `splash_3.png`。重启生效。目录按 Windows 用户保存，换机后需重新选择。选择 **使用扩展自带天气贴图** 可恢复到扩展的 `Textures` 目录。缺图时对应效果会缺失，阴天色调仍可见。

使用支持方块采样的天气模块时，相机画面中的雨雪叠加在普通图层和烘焙远景上方。二维正面画布和未旋转的二维镜头按方块尺寸缩放雨雪，贴图横向每格重复一次，纵向每四格重复一次。开启视差后，雨雪的落点跟随各层地形移动和缩放。每个深度独立计算露天顶面，远处的树冠和近处的台阶都可以接雨。同一深度的屋顶遮住下方的地面。地平线滑块只调整天空。下雨和雷暴时，露天表面的水花随机选用四张粒子贴图之一，向上弹起后回落。雪在表面截止。旋转镜头、三维镜头和没有方块网格的镜头使用覆盖整个取景画面的雨雪，不计算方块遮挡和水花。

将时刻设为午夜，在 **天体 → 月相** 预览八种月相。舞台、镜头和导出自动读取插件 `Textures/environment/celestial/moon` 下的独立 PNG 或旧版 `Textures/environment/moon_phases.png`（四列两行）。缺少某一相时使用内置月面，新月缺图时隐去。

After enabling **Minecraft Scene** and restarting, select **Document → Canvas Background → Background type → MC Environment** in Scene & Animation. The cloud-and-moon subpage under the MC icon also offers **Enable MC environment**. The adjacent scene subpage handles import and block editing. Switching backgrounds retains the settings. Saved skies still render when the extension is disabled.

Choose a dimension under **World**. The Overworld supports clear skies, rain, snow and thunderstorms. **Time of day** accepts presets or hours and minutes. Newly imported scenes with `dayTime` start with that time as a preset. A 1× day cycle takes 20 minutes of playback. Set **Time keyframe** at two frames to interpolate forward through midnight when needed. Keys override the cycle and hold their first and last values outside the keyed range. Clear the keys to enable the cycle again.

Use **Sky** to adjust the horizon, stars and twilight glow. Expand **Celestial Bodies** to toggle and resize the sun and moon independently and select a moon phase. Use **Clouds** to adjust cloud thickness, speed and camera parallax. The sky appears behind the artwork. Blocks keep their existing lighting. Drag a value to preview and release to commit one undoable change. Include the canvas background in animation exports to render the sky.

The sun, moon and clouds scale with the shorter canvas edge. **100%** uses the default size for the current canvas. Resizing the canvas preserves your percentages. Wider canvases reveal more clouds on either side, and star counts adjust to the area in view. For aspect ratios beyond 8:1 in either orientation, clouds and stars use one eighth of the longer edge as their scale reference.

Choose **Extensions → Minecraft Scene → Weather texture folder…** and select your local resource pack’s `assets/minecraft/textures` directory or an equivalent `textures` folder. It must contain `environment/rain.png`, `environment/snow.png` and `particle/splash_0.png` through `splash_3.png`. Restart the editor to apply the change. Each Windows account stores its own path. Choose **Use extension weather textures** to return to the extension’s `Textures` directory. Missing images leave the corresponding effects hidden while the sky remains overcast.

With a grid-aware weather module, cameras draw rain and snow over ordinary layers and baked backdrops. The front 2D canvas and unrotated 2D cameras repeat textures once per block horizontally and every four blocks vertically. With parallax enabled, precipitation follows each terrain layer as it moves and scales. Each depth has its own exposed surfaces. Distant treetops and nearby steps can both receive rain. A roof shelters the ground at the same depth. The horizon setting adjusts the sky only. During rain and thunderstorms, splashes on exposed surfaces use one of four randomly selected particle textures and rise before falling back. Snow stops at the surface. Rotated cameras, 3D cameras and cameras in scenes without a block grid show precipitation across the frame without block occlusion or splashes.

Set the time to midnight and use **Celestial Bodies → Moon phase** to preview the eight phases. The Stage, camera and exports automatically use the PNGs under `Textures/environment/celestial/moon` in the extension or the legacy four-column, two-row `Textures/environment/moon_phases.png` sheet. Missing phases use the built-in moon, with the new moon hidden when its texture is missing.

选择纯色背景时，底色随相机铺满整个镜头画幅。镜头移动、缩放或视差露出画布外区域时，观察窗、相机取景和包含背景的相机导出继续显示同一底色。锁定相机时，纯色背景覆盖整个预览区域。

A solid canvas background fills the camera frame as it moves. The camera monitor, Camera View, and camera exports with backgrounds enabled keep the same color when camera motion, zoom, or parallax reveals areas beyond the canvas. In Lock Camera mode, the solid color covers the preview area.

镜头预览及拖动时间轴时，未变化的位图复用解码缓存，不逐帧读取、解码和计算整张源图的哈希。源文件大小、修改时间、创建时间或导入设置变化时重新解析；缓存仍受原有内存预算限制，不降低图片分辨率，也不修改动画帧。

镜头预览优先跟随显示器的刷新信号，无法获得可靠信号时按显示器刷新间隔计时。镜头采样率、工程时间轴帧率和显示器刷新率各自独立。
展开的监视器播放时，绘制耗时仍在一个镜头采样间隔内的画面可以连续提交。

二维正视方块场景中，切换方块关键帧时，展开的 GPU 监视器可在播放头更新后立即请求新画面。雨雪沿用未变化图层的遮挡轮廓。连续的空白关键帧可以共用预览缓存，每个关键帧仍可单独编辑。

In a front-facing 2D block scene, the expanded GPU monitor can request a new image as soon as the playhead crosses a terrain keyframe. Rain and snow reuse the surface profiles of unchanged layers. Consecutive blank keys can share a preview cache and remain independently editable.

Camera previews and timeline scrubbing reuse decoded bitmaps while the source file and import settings remain unchanged, avoiding full source reads, decoding and hashing on every frame. Changes to file size, modification time, creation time or import settings trigger a fresh lookup. Existing cache memory limits, image resolution and animation frames are preserved.

全选位图拖动时，同一绘制帧中的原位半透明提示与移动后图片共享资源解析和已验证父目录；下一帧重新检查资源与目录，保留文件及导入设置变化的刷新行为。多个符合条件的普通位图共用一份原位快照，避免开始拖动时为每张图片分配完整场景与索引；每个提示仍保留独立位置、顺序和遮罩。符合条件的位图继续使用批量 GPU 绘制，未选对象的遮挡淡化、遮罩和复杂效果保留原有路径。150 FPS 对应每帧低于 6.67 ms 的验收目标，需结合实际工程、视口与硬件测量平均、P95 和最大耗时，不代表所有工程已达到该帧率。

Dragging selected bitmaps shares asset resolution and validated parent directories within each paint, checking assets and directories again on the next frame so source and import-setting changes remain visible. Eligible ordinary bitmap origins share one snapshot instead of allocating a complete scene and index per image at drag start, while keeping individual positions, ordering and masks. Eligible bitmaps retain batched GPU drawing; unselected occluder fading, masks and complex effects retain their existing paths. The 150 FPS acceptance target requires frames below 6.67 ms, measured with the actual project, viewport and hardware using average, P95 and maximum timings; it is not an achieved frame-rate guarantee.

拖动多个托管图片时，同一帧按目录获取文件元数据，下一帧重新读取；超大目录或目录读取失败时保留逐文件检查。无额外图层效果或遮罩、且全选普通位图只做整体平移时，可见选择轮廓复用平移前的计算结果；非整体平移或场景内容变化时回到原有轮廓计算。原位提示、图片像素、提交及撤销语义保持不变。

Dragging multiple managed images reads file metadata by directory within each paint and refreshes it on the next paint; unusually large or unreadable directories retain individual file checks. When all ordinary bitmaps move together without layer effects or masks, visible selection contours reuse their original calculation with the common translation. Nonuniform movement or scene-content changes retain the original contour calculation. Origin feedback, image pixels, commit and undo behavior are preserved.

位图的 CPU 像素缓存被淘汰后，已上传的 GPU 纹理仍可在源文件元数据和导入设置验证通过后直接复用，避免大批图片每帧重新读取和解码。对象裁剪、采样级别或源文件变化时重新查找相应纹理；CPU/GPU 内存预算保持不变。

After CPU bitmap pixels are evicted, uploaded GPU textures can still be reused after validating source metadata and import settings, avoiding repeated source reads and decoding for large image sets. Object clipping, sampling-level and source changes select the corresponding texture again. CPU and GPU memory budgets remain unchanged.

成叠的普通位图仅在确认前方图片完全不透明、无对象裁剪、轴对齐且覆盖整个下方对象（含边缘余量）时省去被遮住对象的绘制。部分可见的轴对齐图片按露出区域的包围框裁剪纹理，保留原采样级别和滤波边缘余量；区域过于复杂时完整绘制。区域纹理与整图纹理共用原有 GPU 缓存预算，超出容量的区域临时上传，避免依次淘汰整批仍需使用的纹理；区域 CPU 像素也计入原有 CPU 缓存预算。原位半透明提示沿用相同叠放顺序和组透明度。此优化不删除对象、不改变选择轮廓或保存内容。

Stacked ordinary bitmaps omit a covered draw only when proven opaque, unclipped, axis-aligned images in front cover the entire object with an edge margin. Partly visible, axis-aligned images crop textures to the bounding rectangle of exposed regions, preserving the original sampling level and filtering margins; complex region sets retain the full draw. Region and full-image textures share the existing GPU cache budget. Excess regions upload temporarily instead of evicting the entire set of textures still needed by the layer. Cropped CPU pixels share the existing CPU cache budget. Translucent origins retain the same stacking and group opacity. Objects, selection contours and saved content remain intact.

拖动普通图片时，符合条件的固定原位提示缓存为透明的屏幕像素，避免每帧再次渲染整组图片。该缓存最多占用 32 MiB，并计入原有图片 GPU 缓存预算；素材、视图、画布大小或拖动会话变化时重建，结束拖动或重建设备时释放。不支持的组合继续使用原绘制路径。

While dragging ordinary images, eligible frozen origins retain their transparent screen pixels instead of rendering the entire group every frame. This cache is capped at 32 MiB within the existing bitmap GPU cache budget, rebuilds when sources, view, canvas size or drag session change, and releases when the drag ends or the device resets. Unsupported combinations use the original drawing path.

当前工程素材的轻量源图标识与不透明信息随素材对象保留，不因全局缓存超过 512 个记录而丢失；每帧仍校验文件元数据和导入设置，关闭或替换工程后可回收这些记录，不额外保留完整 CPU 像素。

Lightweight source identities and opacity information follow live project assets instead of disappearing when the global cache exceeds 512 records. File metadata and import settings are still validated each paint. Closing or replacing a project allows these records to be collected without retaining full CPU pixel buffers.

放大查看大量图片时，图片遮挡判断先限制到实际视口；图层内容高亮只提交视口外保留描边余量后的线段，保留每个对象的颜色、透明度、轮廓和叠放顺序。高亮缓存随视图变化重建，避免平移后缺边。150 FPS 仍须按具体工程、缩放、分辨率及平均/P95/最大帧耗时验证。

When zooming into many images, bitmap occlusion is limited to the actual viewport. Layer highlights submit segments within a padded viewport while preserving each object's color, opacity, contours and drawing order. Highlight caches rebuild when the view changes so panning does not leave newly visible edges missing. The 150 FPS target still requires validation against the actual project, zoom, resolution and average/P95/maximum frame times.

大型像素场景连续滚动缩放时，符合条件的位图图层复用逐块绘制指令。缩放停稳后按当前比例重新绘制，校正最近邻采样的像素边缘。

During continuous wheel zoom in large pixel-art scenes, eligible bitmap layers reuse per-image draw commands. When zoom settles, the stage redraws at the current scale to resolve nearest-neighbor sampling at pixel edges.

镜头工作区的“相机视图”和“锁定相机”在硬件可用、场景效果受支持时直接使用 Direct2D/GPU 绘制指令，避免每帧通过 GDI 录制位图、CPU 合成并整帧上传。镜头旋转、微动、视差、遮罩与场景背景沿用同一相机计算；需要软件合成的效果或设备不可用时仍走原有回退。180 FPS 是每帧约 5.56 ms 的性能验收目标，不是所有工程和硬件的保证值；应同时核对实际内容、视口、平均、P95 和最大耗时。

Camera View and Lock Camera use Direct2D/GPU draw commands when hardware and scene effects support them, avoiding per-frame GDI bitmap recording, CPU composition and full-frame uploads. Rotation, micro-motion, parallax, masks and scene backgrounds share the same camera evaluation; unsupported effects and unavailable devices retain the software fallback. The 180 FPS target corresponds to approximately 5.56 ms per frame, not a guarantee for every project or device. Evaluate actual content, viewport size, average, P95 and maximum frame times together.

拖动时间轴指针时，舞台、相机参数和镜头微动继续按当前帧更新；层级面板不逐帧重新绑定，而在松手或鼠标捕获丢失时同步。运动轨迹开关和范围未变化时不再触发整条时间轴重绘；局部反馈只绘制实际需要更新的区域。画质、动画帧、关键帧和补间语义不变。性能验证走时间轴的实际切帧事件，并包含界面更新和绘制，不把纯 GPU 绘制耗时或重复呈现频率当成拖动帧率。

While scrubbing the playhead, the Stage, camera settings and micro-motion continue to follow the requested frame. The hierarchy panel rebinds on release or capture loss rather than on every frame. Unchanged motion-track controls no longer invalidate the entire timeline, and partial feedback paints only the affected regions. Image quality, animation frames, keyframes and tween semantics are unchanged. Performance checks use the timeline's frame-change event and include UI updates and painting, rather than substituting GPU-only timing or repeated presentations for scrub throughput.

时间轴拖动切到新帧后，舞台直接提交该帧绘制，不等待后续空闲绘制消息；停在同一帧不会为了提高 FPS 读数而重复绘制。底部帧号仍实时更新，但使用独立、按当前工程帧数预留宽度的读数区域，避免逐帧重新布局整条状态栏。水平跟随播放头时只刷新帧网格、标尺和滚动条，不重绘固定的图层名称和工具区。验证分别覆盖相机运动／微动与画面静止的位图场景；120 FPS 对应完整切帧约 8.33 ms 的验收预算，原有 180 FPS 严格检查仍保留。目标不是所有工程、输入设备或硬件上的已达成保证。

Dragging to a new timeline frame presents that Stage frame directly instead of waiting for a later idle paint. Holding the same frame does not trigger repeated painting to inflate the FPS counter. The bottom frame readout remains live in an independently painted region sized for the current timeline, avoiding per-frame status-bar layout. Horizontal playhead following repaints the frame grid, ruler and scrollbar rather than pinned layer names and tools. Validation covers bitmap scenes with camera motion/micro-motion and stationary artwork separately. The 120 FPS acceptance budget is approximately 8.33 ms for the complete frame transition; the existing strict 180 FPS check remains available. These targets are not achieved-performance guarantees for every project, input device or computer.

Use **File → Canvas & background…** from the top menu, or **Canvas & background…** in document information, to configure the active scene. Top-level menus use compact labels and a neutral hover surface; high-contrast mode uses system selection colours. Edit includes transforms and settings, Insert includes text and imports, and View includes panels and hierarchy. Canvas sizes and transparent/solid/image backgrounds are scene-owned and travel with saved projects. Presets, locked dimensions, proportional image sizing, fit modes, alignment, opacity and canvas-pixel offsets do not rescale artwork or rewrite animation. Applying commits once; Cancel leaves the project unchanged. The empty-scene guide dismisses on actual work or **Start creating**, while settings remain available. Editor checkerboards, outside dimming and borders stay out of camera previews; symbol SVG exports remain transparent and do not acquire scene backgrounds. Canvas settings support undo and redo without taking shortcuts away from text editors.

The left pane shows the canvas preview and dimensions above the preset cards. Each card shows its name, dimensions and aspect ratio. The right pane holds the canvas and background settings. Color buttons show swatches, with a checkerboard for transparency. Advanced settings starts collapsed and contains opacity, proportional image sizing, offsets, alignment, source details and outside dimming. The preview and Apply button stay visible while the settings scroll.

设置和画布与背景的默认窗口尺寸为 900 × 700 逻辑像素，导出动画为 576 × 556，图层组管理为 1000 × 640。

Settings and Canvas & Background open at 900 × 700 logical pixels, Export Animation at 576 × 556, and layer group management at 1000 × 640.

## 4. 视图操作

2D 舞台：

- 元件绘制和场景编辑都支持平滑滚轮缩放。元件绘制以光标为中心，每格放大约 1.25 倍。场景的正视、侧视和顶底参考视图保持视图中心不动，每格放大约 1.11 倍。
- Wheel zoom is smooth in both Basic Drawing and the Scene Editor. In Basic Drawing, each notch zooms in by about 1.25× around the pointer. In front, side, top and bottom scene views, each notch zooms in by about 1.11× around the view center.
- 鼠标中键拖动：平移。
- `Ctrl+鼠标中键` 上下拖动：连续缩放。
- 按住 `Space` 再左键拖动：临时手形平移，松开后恢复原工具。
- `Fit Stage`：显示完整舞台。

硬件加速的二维舞台会在中键或临时手形平移产生位移时立即提交第一帧，后续移动按正常节奏刷新。

在绘制画布上滚动滚轮或按住 `Ctrl` 拖动鼠标中键缩放时，普通笔刷、压感笔刷、混色笔刷和橡皮擦的轮廓会跟随指针，大小随画面逐帧变化。点擦除模式不显示轮廓。中键平移、`Space` 临时平移或指针离开画布时，轮廓会隐藏。

平移和缩放期间，舞台暂停其他工具的悬停提示、填充区域预览及相关命中和吸附查询。拖动结束或连续缩放停止约 250 ms 后恢复这些反馈。点击舞台会停止缩放，当前工具随即接管。连续滚动时，整格和不足一格的输入都会累积到同一目标，舞台逐帧靠近该目标。在没有触及缩放限制时，反向滚动相同的量可恢复原倍率。工具栏、快捷键和 `Fit Stage` 仍即时生效。

在 `Scene & Animation` 的 2D 视图中，画布右下角提供上、下、左、右和 Front 参考视图。方向按钮只切换观察方向，不修改实例位置；所有方向均可使用鼠标中键拖动平移。Front 返回正交正视图，并按实例真实的 XYZ 位置、三维旋转和相机深度显示及命中内容。处于侧视或顶/底视图时，同样使用正交投影；在 2D 视图放置的实例默认位于 `Z = 0` 基准平面。

在“场景与动画”中用滚轮、缩放按钮或 `Ctrl+鼠标中键` 调整视图时，舞台按当前倍率绘制矢量图形、文字和选中轮廓。直接绘制的内容和元件按原图层顺序一起重绘。连续放大时，舞台会跳过对当前画面没有影响的空图层，仍会计算画面外延伸进来的发光、模糊和投影。位图的细节仍受源图片分辨率限制。

In Scene & Animation, the wheel, zoom buttons and `Ctrl+middle drag` redraw vectors, text and selection outlines at the current scale. Direct drawings and symbols are redrawn together in layer order. While zooming in, the stage skips empty layers that cannot affect the view and keeps glows, blur and shadows that extend into view from offscreen. Bitmap detail depends on the source resolution.

在“基础绘制”中，如果软件合成耗时较长，连续缩放时可能会短暂显示缓存画面。停止输入后会恢复完整绘制。

含滤镜或混合图层的复杂工程在高分辨率下可能需要软件合成，连续缩放时的刷新速度取决于画面复杂度和设备性能。

3D Scene & Animation：

- 新场景首次进入 3D 时默认使用透视投影；所有 2D 参考视图仍按正交方式显示。
- 鼠标中键：旋转视图。
- 按住鼠标右键拖动：以当前预览摄像机位置为固定点环视，鼠标向右看右、向上看上；松开右键停止并保留当前朝向。与中键绕观察目标旋转不同，右键环视不会移动摄像机位置，也不改变倍率或投影模式。
- 右键单击后松开：打开原有场景菜单；按住但未拖动时，松开也会打开菜单。超过拖动阈值后才进入环视，环视结束时不弹出菜单。`Alt+右键` 仍用于平移，变换操作中的右键仍优先取消变换。
- `Shift+鼠标中键`：在镜头目标平面上跟随鼠标平移；正交视图不受观察距离影响，透视视图随当前深度和倍率调整移动量。
- 切换到 3D 或点击舞台后，按 `←` / `→` 沿镜头横向移动，按 `↑` / `↓` 沿当前镜头中心视线前进 / 后退；旋转或俯仰镜头后，移动方向会随镜头朝向同步改变。按住键位会连续平滑移动，按住 `Shift` 以 4 倍速度移动。
- 滚轮平滑推近或拉远透视视图，在正交视图中平滑调整倍率。按住 `Ctrl` 滚动时只调整倍率，观察距离保持不变。`Ctrl+鼠标中键` 上下拖动可直接推拉透视视图或缩放正交视图。
- In perspective, the wheel moves the camera smoothly toward or away from its target. In orthographic views it smoothly changes magnification. Hold `Ctrl` while scrolling to change magnification at a fixed distance.
- `Numpad 1/3/7`：前/右/顶视图；配合 `Ctrl` 查看反方向。
- 舞台顶部右侧的 `正交` / `透视` 按钮：显示当前投影并一键切换；`Numpad 5` 提供相同操作，`Home` 重置视图。

镜头过渡：切换 `正交` / `透视`、`2D` / `3D`、2D 方向参考视图、`Numpad 1/3/7` 固定视图、使用 `Home` 重置，或在 3D 视图按 `F` 聚焦所选元件时，画面会平滑过渡到目标镜头。快速重复切换会从当前画面继续，不会先跳回上一目标；过渡期间使用滚轮或拖动旋转、平移、推近/拉远时，手动操作会立即接管镜头。系统关闭界面动画或启用高对比模式时，这些切换会即时完成。

播放时切换 `2D` / `3D` 会先停止播放，再立即完成旧镜头过渡并应用新维度，避免两套投影状态同时参与绘制。3D 播放会复用光学 surface，并跳过不会影响当前画面的工作区缓存和 CPU 光栅预加载；2D 播放使用后台光栅帧快速呈现，不会进入 3D GPU 光学通道；硬件光学通道不可用时仍自动回退到原有 Direct2D/GDI 路径。

在 2D 正视图单次或循环播放密集矢量动画时，符合条件的短片段（2 至 8 帧，整段画面按当前视口估算不超过 64 MiB）会在后台按视口分辨率预绘并复用画面。隐藏发光图层后，普通矢量帧也能使用预绘。对于不含图片和外部 SVG 素材、几何数据量在预算内的单场景工程，画布空闲后会优先准备下一帧。刚打开工程或修改后立即播放，首轮仍可能需要等待。符合条件的无配音短片段在首次播放时会等下一帧就绪再前进。播放结束后，画布空闲时会从片段起点准备重播。缩放或调整窗口后会按新视图绘制，停止播放时释放本次播放缓存。工程中的矢量和元件保持可编辑。

切换 `2D` / `3D` 时会同步重建场景组合，重新选择本地绘制表面或空间组合表面，避免空的绘制表面沿用到 3D 或返回 2D 后丢失正视投影。界面按钮与 MCP 维度切换遵循相同规则。

Switching 2D/3D also rebuilds the scene composition and rebinds the appropriate drawing or spatial surface. This prevents an empty drawing surface from persisting in 3D or losing front projection on return to 2D; the UI and MCP use the same rule.

在“场景与动画”中播放时，即使没有打开镜头预览，时间轴播放头、音轨上的播放线和状态栏帧号也会随场景帧一起更新。若后台还没准备好下一帧，画面会暂时停留在当前帧，播放器会在下一次计时更新时重试。复杂场景的实际播放帧率可能低于设定值。

During playback in **Scene & Animation**, the timeline playhead, audio cursor, and status bar frame number follow the scene even when the camera preview is closed. If the next frame is still being prepared, the player holds the current frame and retries on the next timer tick. Complex scenes may play below the selected frame rate.

在 2D 正视图中，平面轮廓与填充、描边混排时，播放器会按平面深度和图层顺序绘制。带元件滤镜的矢量场景可在后台按当前视口分辨率预绘制。若播放中改变视图、窗口尺寸或图层外观，播放器会重新绘制不再匹配的帧。预绘制不会改写工程中的元件或关键帧。

In the 2D front view, flat outlines, fills, and strokes are drawn in depth and layer order. Vector scenes with symbol filters can be prepared in the background at the current viewport resolution. Changing the view, window size, or layer appearance during playback causes mismatched frames to be redrawn. This leaves the project's symbols and keyframes unchanged.

播放自然结束或手动停止后，时间轴拖动会立即恢复当前帧预览；此时可以继续播放、拖动 3D 镜头，或切换 `2D` / `3D`。若后台预加载仍在收尾，界面不会等待其完成。

CPU 光学回退的后台播放准备沿用前台播放的光学预览分辨率，避免预加载帧与正在显示的预览不一致；停止播放后恢复编辑态完整分辨率。

Background playback preparation on the CPU optical fallback uses the same optical preview resolution as foreground playback. Stopping playback restores full editing resolution.

反复播放并切换 `2D` / `3D` 后，可以继续调整窗口或面板大小、返回 `Drawing` 编辑；画布会持续更新并显示当前帧。

从场景绘图切换 `2D` / `3D` 时，会同步重建当前组合并重新绑定对应的绘图或组合场景，避免保留上一维度的 Stage 绑定。编辑器按钮与 MCP 维度切换使用相同的组合同步规则。

Switching scene dimensions rebuilds the current composition and rebinds the appropriate drawing or composed scene. The editor button and MCP dimension changes use the same composition synchronization rule.

3D 播放对均匀环境光和没有局部光照层的对象使用等价的矢量 Direct2D 光照，避免空的逐像素 GPU dispatch；GPU 光学 surface 会按播放计划复用，编辑态仍保留完整光学 surface 契约。投影 SVG 的纹理按内容和尺寸复用缓存，播放期间不会降低纹理分辨率。

右键环视只在 3D 场景视图中启用，不修改场景实例，也不产生撤销记录。按 `Escape`、失去焦点或切换帧、工具、工作区时会结束环视，不补弹右键菜单；`F`、`Home` 和小键盘视图命令会先结束环视，再切换镜头。环视期间滚轮不改变摄像机距离。

机制：视图缩放和平移只改变观察方式，不修改对象坐标。工程内部使用矢量单位，`1 px = 25 vu`；线宽以 pt 输入，`1 pt = 0.5 px = 12.5 vu`。

顶部和底部状态栏的 `Zoom` 百分比随当前工作区切换。元件绘制使用绘制相机倍率（2%–6400%），场景编辑的正视、侧视、顶底视图和 3D 视图以及导演台使用参考相机倍率（25%–800%）。顶部工具条的放大和缩小按钮调整当前视图的倍率。透视视图中，单独滚动滚轮会改变观察距离，`Zoom` 百分比保持不变。

大量选中对象时，Basic Drawing 的 GPU 绘制路径会复用完整的矢量选区绘制指令；平移只改变这些指令的屏幕偏移，不隐藏选框或将场景截图拉伸。滚轮和拖动缩放复用世界坐标矢量选区几何，选框线宽和控制点尺寸保持屏幕像素大小。对象、选区、帧或图层变化后重新生成，设备重建时释放并重建缓存；非 GPU 路径保留原有绘制。鼠标拖动和连续滚轮缩放期间固定选区高亮相位，交互结束后恢复动画。全部对象已选中时直接绘制原始矢量场景，避免缩放预览先画 LOD、随后重复画全部选中对象；纯画布导航不执行对象命中所需的延迟覆盖层准备。

选中的对象数量很大时（数万对象），选区高亮仍保持交互流畅：轮廓按高亮颜色合并为极少数矢量几何，一帧只需个位数绘制调用；整对象拖动直接平移已录制的选区指令，不再逐帧重建；每个选中对象被上方不透明填充遮挡的细化会按预算裁剪，裁剪预算用尽后仍绘制完整轮廓，不会跳过任何选中对象。选中超过 512 个对象时，上述遮挡细化不再参与，轮廓照常绘制。合并的选区轮廓会按当前缩放做亚像素抽稀（容差约 1/3 屏幕像素），顶点减少但轮廓外观不变。

在“场景与动画”中，平移和缩放只改变编辑视图。图层顺序、遮罩、元件几何和导出尺寸保持不变。

## 5. 绘制工具

浅色（White）主题采用 Google 风格的白色面板、浅灰顶栏与字段、蓝色选中反馈；画布外围使用更沉稳的中灰，避免大面积亮底刺眼，同时与白色内容面板明确分层。未选中的工具栏图标使用清晰的灰色轮廓。时间轴普通帧格线加深，每五帧的主刻度进一步加深，曝光色带上下的短刻度也更明显，但不会贯穿遮挡曝光内容。深色与炭灰主题配色不变，高对比度模式沿用系统颜色。The White theme uses Google-inspired white panels, light-gray chrome and fields, blue selection feedback, and a calmer medium-gray workspace surround. Timeline grid lines and five-frame divisions have stronger contrast, with longer edge ticks beside exposures. Dark, Charcoal, and system high-contrast palettes remain unchanged.

常用工具：

- `Shape`：Rectangle、Ellipse、Triangle、Polygon、Star。拖动时实时显示当前填色（含透明度与渐变）和描边（含颜色、透明度与线宽）。按 `Shift` 保持等比，按 `Ctrl` 从中心绘制。 Shape previews use the current fill, including transparency and gradients, and the current stroke color, opacity, and width. Hold `Shift` to keep proportions or `Ctrl` to draw from the center.
- `Line`：绘制按二次贝塞尔编辑的独立线段。光标圆圈按当前线宽和画布缩放显示。移到当前层的端点时，光标圆圈切换为与箭头工具相同的端点方块，落笔和收笔都自动贴合端点，无需按键。开启对象吸附或按住 `Ctrl` 可扩大吸附范围。拖动时只预览实际描边，不显示光标圆圈、选中高亮或编辑手柄。松笔后不会自动选中新线。黑白箭头悬停在端点上时显示端点标记。拖动预览直接使用当前 `Stroke` 颜色和线宽，`Shift` 按当前角度步长约束方向。切换到 `Select` 后，直接拖动端点手柄或未选中线段的中段可拉出平滑弧线，保持单控制点的二次编辑；`Ctrl+拖动` 中段会从命中处拆成两条独立线段并拖动它们共享的角点，`Alt+拖动` 端点会延伸出相连的分支线段。
- `Pen`：连续建立直线或三次贝塞尔路径；拖动新锚点建立方向手柄，单击首锚点闭合。
- `Simple Pen`：逐段绘制二次贝塞尔曲线，使用一个控制点调整曲率。
- `Pencil`：生成开放描边，使用 `Stroke` 材质。右侧 `Pencil` 面板的 `Smoothing` 支持 `0–100%`，数值越高，拖动预览和最终路径越平滑，并会在误差允许范围内使用更少的贝塞尔曲线段。用鼠标或数位笔持续绘制时，预览保留已稳定的轨迹，平滑拟合集中在笔迹末端。绘制后切换到 `Select`，将指针移到目标曲线段即可显示该段的贝塞尔锚点与控制柄。
- `Brush`：生成闭合填色轮廓，使用 `Fill` 材质。
- `Pressure Brush`：使用数位笔压力；鼠标按满压力绘制，可用速度和锥度参数调节粗细。
- `Mixing Brush`：以当前 `Fill` 颜色作为载色，沿笔迹拾取活动图层中的已有填色；可选择光学混色或颜料混色。
- 编辑文字时，拖选字符后使用填色可给这些字符单独换色。左／中／右对齐应用到选区触及的段落。 / While editing, select characters to change their fill independently. Left, center, and right alignment apply to the paragraphs touched by the selection.
- 编辑框与舞台选中框共用文本布局边界，进入和退出编辑时保持相同的位置与尺寸。编辑时沿布局边缘显示连续的主题强调色边线，在白色画布上也能辨认框的范围；拖动和缩放时边线随布局更新。拖出新框时的最小宽度随显示 DPI 调整。新输入与重新编辑沿用所选字体，保持相同的行距和折行位置。编辑框的行距使用舞台文字相同的字体行高，提交时保持逐行间距。 / The editor and Stage selection share the text layout bounds, preserving position and size when entering or leaving editing. A continuous accent-colored outline marks the editing bounds on white canvases and follows layout resizing and view zoom. The minimum width for a new text box scales with display DPI. Typing and reopening use the selected font consistently, preserving line spacing and wrapping. The editor uses the Stage font line height to preserve line spacing when committing.
- 舞台文本框获得焦点时，按 `Ctrl+Z` 撤销输入或删除。提交后，可用项目撤销恢复本次编辑。 / While the Stage text box has focus, press `Ctrl+Z` to undo typing or deletion. After committing, use project undo to revert the text edit.
- 编辑文字时，拖动文本框手柄会合并连续输入，按最新指针位置刷新文字与手柄，松手立即应用最终位置。拖动上下边或角点调整高度后，松手时高度自动贴合当前宽度下的文字内容，收回多余空白；空文本框回到一行高度。缩放视图时，字体、编辑框和背景一起刷新。选中一个或多个字符后，可在颜色面板修改所选字符的填色，先前使用的渐变色标不影响文字改色。 / While editing text, handle dragging coalesces pointer input to refresh the text and handles at the latest position, applying the final position immediately on release. After dragging a top, bottom or corner handle, releasing fits the height to the text at its current wrapping width and removes extra empty space. An empty text box returns to one line. View zoom refreshes the font, editor bounds and backdrop together. Select one or more characters and use the color panel to change their fill color, including after editing a gradient stop.
- `Text`：在舞台上拖出矩形，松手后按框选尺寸创建文本框。新建或重新编辑文本时，四个角和四条边的中点都会显示手柄。拖动这些手柄会调整文本框范围并自动换行，保留字号和字形。自由变换和扭曲工具的控制框则用于变换舞台几何。松手后光标立即出现，可以直接输入。输入首个字符时，宽度保持当前值，高度调整到当前字号的一行；按 `Enter` 换行、自动折行或粘贴多行文字时，编辑框立即留出新行所需高度，已有文字保持原位，插入光标跟随文字换行。编辑框使用纯白色不透明背景。对比度不足的文字在编辑时以黑色显示，提交后使用所设填色。提交后，舞台使用字形本身的抗锯齿填充，保留小字号的细笔画和字腔。用文本工具单击已有文本即可编辑。用黑箭头、白箭头、自由变换或扭曲工具双击已有文本，工具栏会切换到文本工具并进入编辑。`Ctrl+Enter` 提交，`Esc` 取消。 / Drag a rectangle on the Stage to create a text box of that size. New and reopened text boxes show four corner and four edge handles. Drag them to resize the layout and reflow the text while preserving font size and style. Free Transform and Distort handles transform the stage geometry. Release the mouse to place the caret and start typing. The width stays fixed as the height adjusts to one line at the current font size on first input. Pressing `Enter`, wrapping text, or pasting multiple lines immediately provides enough height for the new lines, keeping existing text in place. The caret follows the insertion point onto the next line. The editor uses an opaque white background. Low-contrast text appears black while editing and uses the assigned fill when committed. After committing, the Stage uses the glyphs’ antialiased fill to preserve thin strokes and interior openings at small sizes. Click existing text with the Text tool to edit it. Double-click with the Black Arrow, White Arrow, Free Transform, or Distort tool to switch to the Text tool and start editing. Press `Ctrl+Enter` to commit or `Esc` to cancel.
- `Fill`：修改对象填色；点击活动图层当前 Cel 中由描边和已有填色边缘共同围成的空白区域可创建填色，其他图层的边缘不会参与边界计算。按住 `Alt` 时临时切换为吸管，可吸取对象的渐变色（含各色标位置）与 alpha 通道，松开 `Alt` 立即回到填色；吸取后仍处于填充工具，点按即可用吸取的材质继续填色。
- `Ink Bottle`：给填色边界应用当前 `Stroke` 颜色与线宽。
- `Eyedropper`：吸取填色、描边或渐变；点在放置的图片上时吸取该处像素颜色（含透明通道，图片裁剪掉的区域与全透明像素不取样）。
- `Gradient`：给填色或线条应用并调整渐变。
- `Snap Point Tool / 吸附顶点工具`：为当前元件配置可复用的吸附点。左键点击添加，右键点击已有点删除；创建后的点可再次左键拖动。指针靠近可见线段端点时优先使用端点，靠近填色轮廓时使用轮廓上的最近点，否则使用点击位置；悬浮点、活动点和自动检测候选会以固定屏幕尺寸高亮。
- `Eraser`：可分别启用擦除 `Stroke`、`Fill` 或同时擦除；启用 `Fill` 时也会擦除 Mixing Brush 区域，中段擦除会把剩余的顶点色网格拆成可独立选择的连通区域。形状渐变会沿切割后提交的边界重新分布。 / Shape gradients follow the committed contours after erasing.

操作提示：

- 工具按钮右下角有分组标记；悬停分组按钮后可在右侧弹出区选择子工具。
- `Tab` / `Shift+Tab` 在当前工具组中前后切换。
- `[` / `]` 调整铅笔、笔刷或橡皮擦宽度。
- 笔刷激活时按住 `Shift` 可在指针周围选择最近使用的颜色。
- 填充工具激活时按住 `Alt` 可临时使用吸管，松开即回到填充；按住期间不会取消已在进行的拖动或平移手势。吸管同样可吸取放置图片的像素颜色。
- 拖动期间显示半透明预览，通常在松开鼠标时才正式写入工程；按 `Esc` 可取消尚未提交的操作。
- 调整混色笔刷参数后可直接在舞台落笔；开始笔触时舞台会重新接管键盘焦点，松手提交后可立即按 `Ctrl+Z` 撤销该笔区域。

### Pressure Brush 参数 / Pressure Brush options

压感笔刷的工具页参考 AN 截图，按以下顺序提供参数；大小和其他参数独立于普通笔刷，工具切换后保留本次会话设置。新笔触默认连续绘制，沿用颜色／透明度、撤销和闭合 Path 存储流程。

| 参数 / Option | 范围 / Range | 默认 / Default | 行为 |
| --- | --- | --- | --- |
| 大小 / Size | 0.1–128 pt | 10 | 笔尖直径 |
| 防抖 / Stabilizer | 0–100 | 12 | 适用于鼠标和数位笔，默认约 3 个屏幕像素的跟随距离。0 表示关闭防抖 |
| 曲线平滑 / Curve smoothing | 0–100 | 100 | 平滑轨迹与宽度，并用短曲线衔接急转和回钩。0 保留输入的转折 |
| 圆度 / Roundness | 1–100 | 100 | 椭圆短轴与直径的百分比；100 为正圆 |
| 角度 / Tip angle | 0–180° | 90 | 旋转椭圆笔尖；正圆外观不随角度变化 |
| 锥度 / Taper | 0–100 | 0 | 控制笔触首尾渐细的距离；0 不添加锥度 |
| 速度 / Velocity | −100–100 | 0 | 正值使快速笔触更细，负值使其更粗；0 不受速度影响 |
| 压力 / Pressure | 0–100 | 100 | 数位笔压力对粗细的影响；0 为恒定压力，鼠标视为满压力 |

Pressure Brush has independent session settings in the order shown above. Size starts at 10 pt. Stabilizer defaults to 12, giving about three screen pixels of lag for mouse and pen input. Set it to 0 to turn off stabilization. Curve smoothing filters position and width. Roundness and angle shape an elliptical tip. Taper narrows both ends of the stroke, and the tail updates within the taper distance as the stroke grows. Positive velocity makes faster strokes thinner and negative velocity makes them thicker. Pressure controls tablet influence. A mouse uses full pressure. These settings describe the engine's own implementation. The reference's stage and instance scaling toggles are not included.

截图中的随舞台缩放和元件实例缩放选项暂未加入；参数效果为本引擎的实现，不表示与 AN 内部算法完全一致。

### Mixing Brush 参数与行为

- `Mode`：`Optical` 在线性光 RGB 空间混合，并以可累积覆盖率沉积，同色反复涂抹会逐步增加色彩密度；`Pigment` 持续保存 Kubelka-Munk 颜料吸收状态，纯色和同色混合保持当前 `Fill` 色值，跨越不同底色时逐点计算连续过渡色，互补色混合会更暗。
- `Strength`：控制从已有填色中拾取颜色的力度。
- `Viscosity`：控制颜色进入笔刷的速度；数值越高，颜色沿笔迹变化越缓慢。
- `Paint Load`：控制当前 `Fill` 颜色的保持量；数值越高，笔刷载色越不容易被底色替换。
- `Influence`：控制笔刷离开采样颜料后，所携带颜色恢复到当前 `Fill` 颜色的速度；数值越高，恢复越快。

行为规则：

- 新 Mixing Brush 笔触保存为区域顶点和三角形索引。顶点包含坐标与实时计算后的 ARGB 色值，最小顶点间距为 `25 vu`；底色、混色历史和预览缓存不会写入工程。
- Optical 使用线性光覆盖计算，同色反复涂抹会稳定增加密度；Pigment 使用颜料吸收状态计算过渡色。两种模式都通过顶点 alpha 和颜色插值形成柔滑边缘。
- 折返、自交或再次涂抹已有区域时，会结合当前区域与活动图层底色重新计算覆盖结果。长笔触只降低预览重建频率，不改变最终顶点色。
- 同一帧、同一图层顶部的连续混色结果会合并为区域对象。重叠位置只保留最后一次计算结果，普通对象会阻断跨对象合并。
- Select 或 Free Transform 只选择实际命中的连通岛；`Shift` 可追加。移动、变形、删除或局部框选时会拆出所选岛，未选岛保持不变，操作仍可一次撤销。
- Eraser 在启用 `Fill` 擦除时直接裁切区域网格，并把不再连接的剩余部分拆成独立区域。旧工程中的轨迹式 Mixing Brush 数据仍可读取和渲染。

使用 Brush 或 Pressure Brush 时不显示活动图层内容高亮；切换到这两种工具会清除已有选择，松笔后也不会自动选中新笔迹，包括 Object Drawing 模式。需要选择笔迹时请切换到选择工具。

缩放二维舞台时，各对象的选框随视图重新定位。

Each selection frame follows its object when you zoom the 2D stage.

Brush and Pressure Brush do not highlight the active layer contents. Activating either tool clears the existing selection. Releasing a stroke does not automatically select it, including in Object Drawing mode. Switch to a selection tool to select strokes.

普通 Brush 使用笔尖面板的 `Smooth`（0–100%，默认 70%），适用于软圆、传统和导入笔尖。Pressure Brush 使用独立的“曲线平滑”（默认 100%）和圆形／椭圆形笔尖。普通笔刷的数值越高，防抖的距离范围和可圆滑的转弯范围越大。压感笔刷的数值同时控制轨迹与宽度的平滑。连续模式沿拟合轨迹扫掠笔尖。

Brush uses the tip panel's `Smooth` control (0–100%, default 70%) for soft round, traditional, and imported tips. Higher values widen the distance over which Brush stabilizes the path and rounds turns. Pressure Brush has independent curve smoothing (default 100%) for both position and width, with a round or elliptical tip. Continuous mode sweeps the tip along the fitted trajectory.

在「笔尖 → 笔刷预设」中点「应用预设」，选中一项就将保存的参数应用到当前工具。之后可以继续调整工作参数，保存的预设仍可再次应用。右侧齿轮用于给当前参数命名保存，或删除指定预设。各工具显示本机为它保存的预设。普通笔刷预设包含大小、笔尖和笔触参数，压感笔刷还可保存压感控制，混色笔刷则包含混色参数。以前保存的大小预设仍可在各工具中调用。

Under **Brush Tip → Brush presets**, open **Apply** and select an entry to copy its settings to the active tool. You can continue adjusting the active settings and recall the saved preset again later. Use the gear to name and save the current settings or delete a specific preset. Each tool displays presets saved locally for that tool. Regular brush presets include size, tip, and stroke settings. Pressure Brush presets include the pressure controls, and Mixing Brush presets include mixing settings. Any previously saved size presets are available to each tool.

应用后，下拉按钮显示预设名。再次点按钮即可打开列表。切换工具或删除所显示的预设后，按钮恢复为「应用预设」。

After applying a preset, the button shows its name. Click the button again to open the list. Switching tools or deleting the displayed preset returns the button to **Apply**.

普通 Brush 直接记录鼠标事件的位置。开启 `Smooth` 后，按屏幕距离对轨迹两侧等长的邻域做防抖，并用相切的曲线连接转弯。事件密集的区段也按实际长度参与拟合。长笔触的预览复用已稳定的轨迹和笔尖扫掠区域。连续圆形、椭圆形和软圆笔尖在预览和落笔时都会检查轮廓接头，用局部相切的贝塞尔曲线修圆尖角。修圆范围受屏幕距离和笔尖直径限制，并检查孔洞和独立区域。起止点和方形笔尖自身的角保留。`Smooth` 为 0% 时保留轨迹中的急转细节。

The ordinary Brush records the position of each accepted mouse event. With `Smooth` enabled, it stabilizes the path over equal screen distances on both sides of each sample and fits tangent curves around turns. Each portion contributes according to its length even when mouse events arrive closer together. Long previews reuse the settled trajectory and swept coverage. For continuous round, elliptical, and soft round tips, the live preview and committed stroke use local tangent Bézier curves to soften sharp outline joins. Screen distance and tip diameter limit the rounding, and the result is checked for holes and separate regions. Stroke endpoints and square tip corners are preserved. At 0%, sharp turns in the mouse path are retained.

连续圆笔刷的轮廓拟合会尝试合并密集的短贝塞尔段，以减轻放大后可见的微小凸起和凹陷。合并后的曲线延续两端方向，并检查边缘偏差、孔洞和独立区域。

Fitting a continuous round brush outline can join clusters of short Bézier segments to reduce small bumps and dents visible at high zoom. The replacement follows the original endpoint directions and is checked for edge deviation, holes, and separate regions.

预览保留完整轨迹和压力，不按整笔长度重新抽取固定数量的点；预览更新受节流保护。Direct2D 与 GDI 复用既有预览、Path/贝塞尔填色与软边透明层接口；最终笔触仍为可编辑的闭合 Path，不引入新的绘制后端。关闭 `Continuous` 时保留独立盖章效果，由 `Freq` 控制间距。

Previews retain the complete trajectory and pressure without selecting a fixed sample count over the growing stroke; updates are throttled. Both renderers reuse the existing preview and editable Path/Bezier fill interfaces, including soft-layer opacity. Turning `Continuous` off keeps separate stamps with spacing controlled by `Freq`.

普通 Brush 在预览刷新间隔已到时直接处理当前鼠标采样，不再额外排队到后续 UI 消息；预览采用固定 16 ms 刷新节流，不随笔画增长额外延长到 160 ms，这不是实际帧率保证。连续轮廓预览会保留上一帧完整笔迹，直到新轮廓可显示。连续与独立盖章模式都会保留等待中的尾段，暂停移动后由定时器补画，不必再动一下鼠标。笔尖、平滑、透明度及最终矢量路径规则不变。

The ordinary Brush processes the current mouse sample directly when its preview refresh interval has elapsed, without an extra queued UI message. Preview throttling uses a fixed 16 ms interval rather than adding delays of up to 160 ms as the stroke grows; this is not a frame-rate guarantee. The current continuous outline stays visible until its replacement is ready. Both continuous and separate-stamp previews retain pending tail samples for a timer retry when the mouse stops. Tip shape, smoothing, opacity and final vector-path rules remain unchanged.

普通画笔与压感笔刷均接收 Windows 原生数位笔事件和历史采样，接触时即建立预览，不依赖驱动提升的鼠标拖动事件。普通画笔不使用压力改变宽度，没有压力数据也可绘画。画布窗口禁用 Windows 数位笔长按与轻拂手势识别，不修改系统或驱动设置；其他控件和实际右键操作不变。仅提供鼠标事件的驱动仍使用鼠标输入。设备和驱动上的实际起笔效果需实测确认。

Brush and Pressure Brush both accept native Windows pen events and historical samples, starting a preview on contact rather than relying on promoted mouse-drag events. Ordinary Brush keeps its configured width and accepts samples without pressure data. The canvas disables Windows pen press-and-hold and flick recognition locally, without changing system or driver settings; other controls and actual right-click input are unchanged. Mouse-only drivers retain the mouse input path. Actual pen-down behavior still requires verification with the device and driver.

压感笔刷持续绘画时，轨迹和宽度按相邻采样局部平滑，不再按不断变化的整笔总长度重新分配压力；已经稳定的笔迹不会随新采样来回摆动。平滑只重算笔尖附近的有界影响范围：100% 时最多 24 个采样（原来最多 8 个），并保留当前笔尖端点。启用锥度时，首尾渐细另按笔尖尺寸和锥度比例计算，尾部未稳定范围还包含该渐细距离。较高平滑值会让可调整的笔尖尾段更长。形状笔尖的未稳定尾段会替换旧预览，而不是叠加旧宽度；松笔使用相同的压力和平滑流程，不改写既有图形或底层绘制后端。

Continuous pressure strokes smooth positions and widths locally without redistributing pressure over the changing total stroke length. Completed samples stay fixed; only the tip's bounded smoothing neighborhood can change (up to 24 samples of look-ahead at 100%, previously eight). With taper enabled, the mutable tail additionally includes its diameter-based taper distance. Higher smoothing values leave a longer mutable tail. Shape-tip previews replace their mutable tail instead of accumulating obsolete widths, and committed strokes use the same pressure processing. Existing artwork and render backends are unchanged.

压感笔刷按鼠标或数位笔的输入节点构造轨迹。开启曲线平滑后，急转处取两侧等长的一小段路径做局部平滑，保留转角处的笔迹覆盖。宽度单独平滑，减轻采样密集时短暂的压力峰值造成的外侧鼓包。实时预览和落笔使用同一轨迹。

Pressure Brush builds its trajectory from mouse or pen input knots. Curve smoothing uses a short, equal-length section of the path on both sides to round sharp turns while retaining coverage through the bend. It smooths width independently to soften brief pressure spikes where samples cluster. The live preview and committed stroke use the same trajectory.

压感笔的纯色实时笔迹使用独立增量预览：已完成段保留，活动尾段替换，Direct2D 复用已完成段几何；GDI 使用相同曲线与非零绕组规则。整笔以一次填充显示，半透明笔迹的重叠段不会重复叠加透明度。松笔时才把显示曲线合并为可编辑路径。渐变笔迹保留原有预览流程。曲线插值与轮廓重建使用屏幕距离容差；这不是对 Adobe Animate 内部算法的完整复制，实际手写效果仍须结合输入设备与缩放检查。

压感笔的纯色预览在每批数位笔采样或鼠标采样处理时更新，不再等待后续 UI 消息才显示最新一段。渐变预览保留刷新节流，但等待中的尾段会由定时器补齐，即使停止移动也不需要再动一下笔；稳定器设置、最终矢量路径和一次手势一次撤销的规则不变。

Solid Pressure Brush previews update within each pen-sample batch or mouse-sample update rather than waiting for a later UI message to show the newest segment. Gradient previews retain their refresh throttle, but a timer completes the pending tail even when the pointer stops. Stabilizer settings, final vector paths and one undo step per gesture remain unchanged.

Solid Pressure Brush ink uses an incremental preview with retained completed pieces and a replaceable tail. Direct2D reuses completed geometries; GDI draws the same curves with nonzero winding. One fill per stroke avoids repeated alpha accumulation at overlaps. Editable paths are extracted from the displayed curves on release. Gradient strokes retain their existing preview flow. Screen-space tolerances govern interpolation and contour construction; this is not a complete reproduction of Adobe Animate, and device/zoom behavior requires visual verification.

松笔时补齐尚未显示的末尾输入，从显示曲线提取可编辑边界并保留颜色；输入几何未变时实时预览直接复用已有结果。对象绘制、颜色渐变、与已有填色合并及一次撤销沿用原流程。

On release, pending input is completed and editable boundaries are extracted from the displayed curves while preserving color. Unchanged input reuses its live preview. Object drawing, gradients, merging with existing paint and single-step undo retain their existing workflows.

Brush 和 Pressure Brush 保存为闭合 Path 填色。关闭对象绘制并开启填色覆盖时，同一图层、同一 Cel 内颜色和透明度相同的纯色填色可以合并，边界接近时沿用 `10 vu` 的规则。补画同色时，编辑器会尽量保留远处与其他颜色的交界和叠放顺序。如果合并会让被遮住的旧颜色重新露出，两笔会保持独立。重复覆盖同一轮廓可复用原有贝塞尔曲线，独立岛屿之间保留空隙。

Brush and Pressure Brush are stored as closed Path fills. With Object Drawing off and Overwrite fills on, solid fills on the same layer and Cel can merge when their color and opacity match, including boundaries within the existing `10 vu` rule. Extending a fill can preserve its original stacking order at distant edges shared with other colors. If merging would expose a hidden color outside the new stroke, the two fills stay separate. Repainting identical coverage can reuse the original Bézier curves, and separate islands retain their gaps.

笔刷提交时会把预览轮廓拟合为更少的可编辑锚点。曲线拟合受局部偏差限制，并检查孔洞与独立区域。橡皮擦使用笔尖面板的 `Smooth` 设置做轨迹防抖和曲线拟合。连续擦除时，预览绘制贝塞尔轮廓，裁切使用这条轮廓的采样。圆形、椭圆形和软圆笔尖会修圆扫掠中的尖角。整条擦除边界都落在填色内时，切出的孔洞直接保留该曲线。

Brush commits fit the preview outline to fewer editable anchors, with checks for local deviation, holes and separate regions. Eraser uses the tip panel's `Smooth` setting for pointer stabilization and curve fitting. In continuous mode it draws a Bézier outline and samples that same outline for clipping. Round, elliptical, and soft round tips soften sharp sweep joins. A cut enclosed by a vector fill retains the original eraser curves as the hole boundary.

### 线段覆盖、填色覆盖与单点橡皮擦 / Overwrite and point eraser

在右侧 **工具 → 工具设置** 中分别切换。开关影响之后的绘制，适用于同一绘图层、同一 Cel 的可编辑矢量。开启 **对象绘制** 后，独立组不会裁切宿主图形，两个覆盖开关暂时禁用。

- **线段覆盖** 默认关闭。直线、两种钢笔、铅笔和形状描边重描已有线段时，开启后只用新线替换重合部分。普通交叉保留两条线。形状、笔刷和压力笔刷新画的不透明填色也会裁掉内部的旧线段，保留边界、孔洞中的线和外侧部分。半透明填色和填色桶不会擦线。
- **填色覆盖** 默认开启。形状、笔刷、压力笔刷与填色工具按同色合并、异色裁切的规则绘制。即使一笔跨过多块填色，松笔时也会从旧填色中裁掉本笔覆盖的部分。移开或删除新笔后，原交叉处会留下缺口。关闭后再画，底下的填色会保留。重新开启只影响之后的绘制。填色桶点已有分区仍给该分区改色。移动已有图形时沿用原有合并绘制规则。
- **单点橡皮擦** 默认关闭。选橡皮擦并开启此项，单击当前图层的一段描边或一块填色即可擦除，笔尖大小不影响范围。可分别开关 **擦除线条** 和 **擦除填色**，两项同时开启时优先擦线。删除外边保留填色，交点另一侧的线仍在。关闭单点模式后按原笔尖范围擦除。单点模式跳过图片、文字、整体 SVG、混色笔刷与带扭曲包络的对象。
- 两个封闭区域共用顶点时，用黑箭头选中一侧描边按 `Delete` 或 `Backspace`，也可以用单点橡皮擦删边。另一侧的描边仍与填色相连。取消选区后拖动共用顶点，填色会跟随，删掉的边保持缺口。
- 选中整圈或单段描边都可以调整线宽，线条中心位置保持不变。局部改宽后，取消选区再拖动该边端点，原填色会跟随。可用 `Ctrl+Z` 撤销。

In **Tools → Tool Settings**, the switches apply to subsequent drawing on the same layer and Cel. **Object Drawing** disables overwrite while drawing independent groups.

- **Overwrite lines** is off by default. Line, Pen, Simple Pen, Pencil and shape outlines replace retraced intervals and keep ordinary crossings. New opaque shape and brush fills also trim older lines inside them, leaving their borders, holes and exterior lines intact. Translucent fills and the Fill tool leave lines alone.
- **Overwrite fills** is on by default. Shapes, Brush, Pressure Brush and Fill merge matching paint and cut other colors. Even when a stroke crosses many fills, releasing it cuts its footprint out of the older fills. Moving or deleting the stroke leaves a gap at each crossing. Turn the option off to keep underlying fills. Turning it back on affects subsequent drawing only. Clicking a painted region with Fill still recolors it. Moving existing artwork retains the usual merge behavior.
- **Point eraser** is off by default. Enable it to click a single segment or filled region on the active layer. **Erase Lines** takes priority when both targets are enabled. Removing an outer edge preserves the paint and stops at intersections. Tip size applies only with Point eraser off. Images, text, whole SVG objects, mixing paint and warped objects are excluded.
- When two closed regions share a vertex, select an edge with the black arrow and press `Delete` or `Backspace`, or use Point eraser. The other outline stays attached to its fill. Clear the selection and drag the shared vertex to reshape the fills while keeping the gap open.
- Changing the width of an outline or a single edge keeps its centerline in place. After resizing one edge, clear the selection and drag its endpoint to reshape the original fill. Use `Ctrl+Z` to undo a gesture.

### 对象绘制 / Object Drawing

- 绘图工具栏的 `Object Drawing` 是模式开关，默认关闭。开启后，形状、Line、Pencil、Brush、Pressure Brush 和 Mixing Brush 每次提交生成一个独立组，组不显示在 Vault 中；软边笔刷的多层轮廓整体属于同一组，不会裁掉或合并宿主原有图形。Pen / Simple Pen 在闭合、双击、右键或结束路径时把本条路径的所有已提交曲线段组成一个组，而不是每段一个组。
- 用箭头工具整体选择、移动和变形组，双击按现有元件编辑设置进入内部编辑；内部仍使用原有绘图和拓扑工具，`PageUp` 返回上层。一次 `Ctrl+Z` 撤销整次创建。复制／粘贴组或复制包含组的元件时，组内内容独立复制，编辑副本不修改原组。沿用现有工程格式保存组类型、内容、位置和 Cel 曝光；通用绘图重做及跨编辑上下文的历史不由此开关扩展。
- 支持 `Current` 和场景二维绘图层；不用于遮罩、碰撞地形、文字/填充改色、橡皮擦或已有几何编辑。`Open` 范围不承载嵌套实例：在 Open 点击此按钮会明确切回 Current 并开启对象绘制，不移动 Open 的既有内容。关闭开关仅影响之后的绘制，不转换现有对象。
- 新对象遵循当前实例层序规则，后画的实例位于先画的实例上方；宿主原始图形与实例之间仍沿用现有组合顺序，不引入任意混排的新渲染机制。

`Object Drawing` defaults to off. On Symbol Canvas or a scene's 2D drawing layer, each shape, line, pencil or brush gesture becomes one independent group hidden from the Vault; all soft layers stay together. Pen tools collect the complete path before wrapping it. Groups support selection, movement, transforms, double-click editing (following the symbol-edit preference), PageUp to return, single-step creation undo and Save/Open. Copying or pasting a group, or copying a symbol that contains groups, copies private group contents independently. Free Canvas switches explicitly to Symbol Canvas without moving its contents. Masks, collision terrain, text/fill editing and erasing are not wrapped; raw geometry and instances retain their established composition order.

在舞台右键菜单或编辑菜单选择 `Group / 组`（`Ctrl+G`），可将同一未锁定绘图层顶部连续选中的绘制形状成组，不询问元件名称、不加入素材库。此入口当前不接受元件／组实例与形状混选，也不支持跨层或实例成组；它沿用现有绘制对象与实例的叠放契约。`Convert to Symbol / 转换为元件` 仍用于创建可复用的库元件。

`Group` (`Ctrl+G`), available from the stage context menu and Edit menu, wraps a continuous topmost selection of drawing shapes from one unlocked drawing layer without a name dialog or a Vault entry. Instance grouping, mixed shape/instance selections and cross-layer selections are not supported by this command. `Convert to Symbol` continues to create reusable library symbols.

`Break Apart / 打散`（`Ctrl+B`）将组或元件当前帧的可见内容转换为本地几何；产出的矢量不再随原组或库元件编辑而变化。为保留动画，其他帧的原实例／库引用可能保留；这不是整段动画脱离库的命令。位图打散仍复用图片素材作为纹理，不意味着删除或内嵌图片依赖。含遮罩、图层特效、滤镜或不支持内容的实例会拒绝打散并保留原内容。

`Break Apart` (`Ctrl+B`) materializes the visible current-frame contents of a group or symbol as local geometry. Resulting vectors no longer follow edits to the original group or library symbol. Other frames may retain the original instance and library references to preserve animation. Bitmap fills retain their image texture assets. Unsupported masks, effects, filters or contents prevent conversion without removing the original artwork.

### 吸附与绘制设置

`Basic Drawing` 的吸附区提供 Snap、Grid、Objects、Tight fit（紧贴）、Align、Angle 六个开关；紧贴位于 Objects 与 Align 之间，与旧版本位置一致。宽窗口将工作区切换与画布工具合为一行，元件操作紧接工作区按钮。窄窗口恢复分行。宽窗口可直接调整网格间距和角度步长。空间不足时，右键吸附按钮可打开数值设置。若六个开关也放不下，点击合并后的吸附按钮即可打开同一菜单。总 `Snap` 关闭时其他吸附不生效。

- `Grid`：吸附到当前缩放级别的可见网格。
- `Objects`：吸附到附近对象或线端点。
- `Align`：使用已有锚点的 X/Y 对齐位置。
- `Angle`：按设定角度步长约束线条。

吸附顶点属于当前元件共享信息，不属于任何绘制图层、Cel 或帧，因此切换图层和播放头不会改变点的位置或数量。复制元件时会复制点的位置并生成新的稳定 ID；工程保存、打开和编辑器重启会保留这些点。添加、删除或一次连续拖动各对应一条撤销记录。

操作提示：吸附结果不符合预期时，先临时关闭总 `Snap`，再逐项启用需要的规则。

## 6. 选择与变形

黑、白箭头在二维舞台中使用与工具栏一致的飞镖形光标，点击热点固定在箭头尖端。箭头旁的小标记提示当前操作：四向箭头为移动，端部水平 / 竖直的平滑开放弧线为弯曲，加号为可插入节点。端点 / 节点移动时，黑箭头右下角显示开口朝左、线宽适中的直角符号（┘），主体外接尺寸、位置及黑白描边粗细均与弯曲弧线一致；白箭头保留小方节点及斜线提示。实际拖动期间保持对应提示；对象缩放、文字宽度、空间操纵器和临时平移等专用光标沿用原有反馈。光标以目标尺寸的四倍绘制后，高质量缩小到对应屏幕 DPI 的实际尺寸，改善斜边和弧线的抗锯齿，不改变大小、位置或热点；黑箭头仅用白色描边、白箭头仅用黑色描边，操作标记使用黑色线条和白色外缘，不叠加灰边或重复边框。光标不写入作品或导出。

For endpoint / node movement, the black arrow shows a medium-weight lower-right right-angle mark opening to the left (┘), matching the bend mark's path bounds, placement and black/white stroke widths; the white arrow retains its small square node and diagonal line.

在二维绘图中，无需按下鼠标，悬停在可弯曲的未选线身或未选填色边缘上就显示弧线光标。已选主体仍提示移动，端点、控制柄、Ctrl 插入节点和 Shift 追加选择沿用各自的操作提示；悬停不改写几何或选区。

In 2D drawing, hovering over a reshapeable unselected line body or fill edge shows the bend cursor before pressing the mouse. Selected bodies retain movement feedback, while endpoints, control handles, Ctrl node insertion and Shift additive selection retain their own feedback. Hovering does not modify geometry or selection.

箭头与操作标记采用紧凑尺寸，不照搬工具栏图标的显示大小；箭头左边缘接近竖直并略向左倾，不照搬工具栏倾角，操作标记保持原方向。弯曲提示使用较粗的紧凑四分之一圆弧，平滑连接底部水平短尾与右侧竖直短尾，主体位于箭头下方，弯部沿箭头的斜向延长方向摆放，右端向上弯起，与箭头轮廓保留间隙。缩放和转向围绕尖端热点进行，不改变点击位置。

The black and white selection cursors share the toolbar's dart silhouette and keep their hotspot at the arrow tip. The arrow and operation marks use compact cursor proportions rather than toolbar display sizes. The dart rotates around its unchanged tip to a near-vertical left edge with a slight counterclockwise tilt, rather than copying the toolbar's angle; operation marks retain their orientation. Operation marks indicate movement, reshaping (a smooth upright open curve), endpoint / node movement, or node insertion. The reshaping mark uses a thicker, compact quarter-circle smoothly joining short horizontal and vertical ends; its body sits below the dart along the arrow's diagonal continuation, with its right end curving upward and a gap from the dart outline. Feedback follows the active drag; dedicated resize, text-width, spatial-gizmo and temporary-pan cursors remain unchanged. Cursors render at four times the target dimensions before high-quality downsampling to the display-DPI size, improving diagonal and curve antialiasing without changing their dimensions, placement or hotspot. Black darts have a single white outline, white darts a single black outline, and operation marks use black strokes with white edging, without extra gray or duplicate borders. Cursors are editor feedback only.

选择工具组区分 `Black Arrow`（黑箭头，传统键位 `V`）与 `White Arrow`（白箭头，传统键位 `A`）。黑箭头默认分别选择填色与描边。选择高亮只用于编辑提示，不会写入作品或导出。拖动沿用既有填色/描边分离与撤销流程。打散状态的填色、线条和描边可用黑箭头框选局部，沿框边切分并只选中框内部分；未编辑就取消选区会恢复临时切分。组、元件实例、文字、未打散图片和整体 SVG 保持整体选择，不因局部框选被拆开。黑白箭头共享线身弯曲、端点移动、曲率与节点插入等几何交互；黑箭头默认不显示悬停路径、节点或控制柄轮廓。黑箭头弯曲、插入节点和移动端点期间不显示选框；松手后结束临时几何选中，不自动转为可移动的整条线，再次拖线身仍可继续弯曲。单击不拖动才选中描边并显示雪花膜，之后拖动已选主体才是移动；`Shift` 追加选择不启动弯曲。白箭头保留可见路径、锚点和控制柄的编辑反馈。上述区别跟随设置中的箭头角色，交换角色后也随之交换。选择多个对象不会自动建立组。

在二维舞台上，无论用哪种工具选中打散图形，显示选框时都只有一个最外围的框。填色、描边和独立路径不会各画一个小框。任意变形时，点纹标出选中的打散部分，整个选区共用一个带八个方形手柄的外框。混选时，组和元件实例各自保留细框，框会跟随对象移动。原生元件和 FLA 导入元件遵循相同规则。

黑箭头和白箭头待机时保持原样。移动、旋转、调整弧度、编辑锚点或按住 Shift 加选时，小三角下方的操作符号带有白色描边，在深色图稿上也能看清线条两端。三角尖端是实际操作位置。黑箭头右下角的圆角「╯」表示弯曲线段，直角「┘」表示调整端点或角点。

任意变形时，拖动四角和四边中点的方形手柄可缩放。从框外靠近手柄，出现环形箭头时可旋转。沿边线外侧移到角点与边中点之间的中段，出现两支错开的箭头时可倾斜。手柄间距过小时，放大画布即可留出倾斜操作空间。拖动圆形准星可移动变形中心，在框内其他位置拖动可移动整个选区，包括从成员之间的空隙起拖。

进入元件编辑原始图形时，黑箭头用点纹标出填色或描边，白箭头显示路径和编辑手柄。要给矢量图形显示矩形框，请在「设置 > 编辑 > 选择与编辑」中开启「显示矢量选区线框」并保存。此项默认关闭。「框选边框」单独控制拖框时的虚线或实线。

On the 2D stage, all tools use a single outer frame whenever selection boxes are shown for broken-apart artwork. Individual fills, strokes and paths have no separate boxes. Free Transform stipples the selected artwork and places eight square handles on the outer frame. In a mixed selection, each group and symbol instance keeps its own thin frame as it moves. The same rules apply to native and imported FLA symbols.

The Black and White Arrows keep their usual idle shapes. When moving, rotating, bending, editing anchors or Shift-selecting, a small triangle points to the target and the symbol below it indicates the action. A white outline keeps the ends of each mark visible against dark artwork. On the Black Arrow, a rounded corner (╯) indicates bending a segment and a square corner (┘) indicates editing an endpoint or corner.

In Free Transform, drag a corner or edge midpoint handle to resize. Approach a handle from outside the frame to rotate when the circular arrow appears. To skew, move just outside the edge halfway between a corner and the edge midpoint until two offset arrows appear. Zoom in if the handles are too close together. Drag the circular crosshair to move the pivot. Drag elsewhere inside the frame, including gaps between members, to move the whole selection.

When editing raw artwork, the Black Arrow stipples selected paint and the White Arrow shows editable paths. To add rectangles to raw artwork, enable `Show vector selection boxes` under `Settings > Editing > Selection and editing`. It is off by default. `Marquee border` controls the border during a drag.

黑箭头普通点选填色或描边仅更新选区，不会因为边缘命中检查就把矩形、椭圆等转换为路径；实际拖动弯曲时才进入几何编辑。白箭头路径编辑仍沿原有流程准备几何。Black-arrow selection hit testing is read-only; primitive-to-path conversion is deferred until reshaping.

黑箭头选中后，在选中的填色内部、边缘、描边或端点拖动，均移动原有选区，不切换为弯曲、节点插入、端点编辑或分支延伸；`Ctrl` / `Alt` 不会绕过此规则。移动时保留多选和局部框选范围，不因点到边缘缩成单个描边。`Shift` 追加选择、空白处取消选区及未选中区域的编辑仍保留；要编辑已选区域的形状，先取消选区或切换白箭头。规则跟随设置中的箭头角色。

A Black Arrow selection is move-only. Dragging its fill, edge, stroke or endpoint translates the existing selection instead of bending, inserting nodes, editing endpoints or extending branches, including with Ctrl/Alt held. Multiple and partial selections stay intact. Shift-add, deselection on blank space and editing unselected regions remain available; deselect or switch to White Arrow to reshape selected artwork. This rule follows the configured arrow role.

黑箭头移动二维绘制选区时，填色、描边与选区提示同步移动；原位保留 25% 不透明度的作品参照，不显示高亮边线、节点或选框。移动对象保持真实叠放顺序：若被其他对象覆盖，仅将上方对象与移动选区重叠的部分临时以 35% 不透明度显示，便于定位；非重叠区域、选区孔洞及下方对象不变。松开、取消、切换工具或帧后清除原位参照并恢复正常遮挡，不改写作品颜色、透明度、层级或导出结果。

Black-arrow drags move 2D paint and its selection feedback together. A plain 25%-opacity reference remains at the original position, without highlights, nodes or selection bounds. Moving objects retain their real stacking order; only overlapping portions of objects above the moving selection are temporarily drawn at 35% opacity for positioning. Non-overlapping areas, selection holes and lower objects stay unchanged. Release, cancellation, tool changes and frame changes clear this feedback and restore normal occlusion without changing artwork colours, opacity, stacking or exports.

黑白箭头拖动未选中的线身或填色边界来调整弧度时，越过拖动阈值后首次预览即更新，包括直线首次变弯。弯曲增益不随按下位置靠近端点而放大：相同光标位移对线段中部产生相同的弯曲位移；端点保持固定，因此靠近端点的被按位置不会被强制拉到光标下。拖回按下位置恢复原始曲线，撤销仍按一次手势记录。

Arrow body reshaping updates the first drag preview, including straight-to-curve edits. Bend gain is uniform along the segment rather than amplified near its ends: equal pointer deltas move the segment midpoint equally. Endpoints stay fixed, so an off-center grabbed point is not forced onto the cursor. Returning to the press position restores the original curve; each gesture remains one undo step.

黑白箭头的单击拾取容差按屏幕像素计算，不随舞台缩放变小。未直接命中时，可在设置的容差内拾取真实可见填色的最近边缘，因此缩小到亚像素宽度的填色也可单击选择；不使用外接框代替轮廓，不拾取隐藏、锁定或完全被遮挡的填色，孔洞深处与超出容差的位置仍为空白。容差补偿不会启动端点、边界弯曲或分离编辑；直接命中细小填色内部时也不会仅因邻近边缘而丢失填色选择。

Arrow click tolerance stays in screen pixels at every supported zoom. A missed direct hit can pick the nearest visible fill contour within that tolerance, including subpixel-thin fills, without selecting empty bounding-box corners, deep holes, hidden/locked content or fully occluded fills. Compensated picking only changes selection; it does not arm a deformation tool.

框选或套索选取复杂笔迹的一部分时，曲线恢复使用本次操作的空间索引，并复用内外区域的曲线准备数据，避免逐条边扫描整笔曲线。仍按原精度切分并保留贝塞尔控制柄、孔洞、材质、透明度及撤销行为，不通过简化节点或改变底层绘制来加速。

Partial marquee/lasso selection reuses prepared curves and a per-operation spatial index instead of scanning every source curve for every clipped edge. Exact matching, Bezier handles, holes, materials, opacity and undo remain unchanged; acceleration does not simplify nodes or change the render backend.

移动打散填色并松手时，不透明填色会沿真实填色边界截去同图层、同 Cel 内被覆盖的未选中描边，保留填色范围外的线段及曲率；孔洞中的线段不被截去。恰好沿填色边界的描边不视为被内部覆盖：弯曲带缺口的填色边缘后保留其余原有描边，不自动补齐缺口。Boundary-aligned strokes survive fill-edge bending, and existing outline gaps remain open. 一起移动的所选描边、其他图层/Cel、锁定内容、元件实例与未打散的图片/文字/SVG 不受该切分影响，半透明填色不破坏下方描边。移动与截断沿用同一次撤销，不在拖动预览期间破坏原描边。

完整配置统一放在右上角 `Settings > Editing > Selection and editing`（设置 > 编辑 > 选择与编辑），工具面板只提供黑白箭头快速切换。可分别把两个箭头配置为“填色 / 描边选择”或“路径编辑”，并设置双击进入元件编辑、显示矢量选区线框、整体选框四角标记、整体选框标签、整体选框粗细与屏幕像素命中容差；矢量选区线框、角标与标签默认关闭。恢复推荐设置后，仍需在设置主窗口点击保存。整体选框强调色沿用全局高亮颜色，快捷键沿用已有快捷键方案编辑器，不另建一套映射。共享元件始终需要显式进入编辑；关闭双击进入后仍可通过已有元件编辑入口打开。

Black Arrow selects fills and strokes independently. Selection feedback never changes artwork or exports. Its marquee cuts raw fills and strokes at the rectangle and selects only the enclosed portions; cancelling an unedited selection restores temporary cuts. Groups, instances, text, bitmaps and whole SVGs remain whole selections. Both arrows share curve bending, endpoint movement and node insertion. Black Arrow shows no hover path or handle outlines, suppresses stipple during geometry edits, and releases the temporary selection afterward so the next body drag can keep bending. A plain click explicitly selects the stroke for movement; Shift preserves additive selection. White Arrow retains visible path and handle feedback. These differences follow the configured arrow roles. Committing a moved opaque raw fill cuts covered unselected strokes in the same layer and Cel, preserving holes, outside curves, jointly selected strokes and other layers; translucent fills do not cut strokes. The cut belongs to the same undo operation as movement. Settings > Editing > Selection and editing owns arrow roles, symbol entry, vector selection boxes, optional whole-selection corner marks/labels, outline width and hit tolerance. Vector selection boxes, corner marks and labels default to off. Shared symbols require explicit editor entry.

绘图工具栏开头依次是“选择”“套索”和“变换”三个工具组。“选择”包含黑箭头和白箭头。“套索”包含 `Polygon Lasso` 和 `Freehand Lasso`。“变换”默认使用 `Free Transform`，还包含 `3D Transform`、`Distort` 和 `Gradient`。可用工具跟随当前视图变化。

带小三角的按钮会记住组内上次使用的工具。悬停或右键可展开列表，横排时向上展开，竖排时向右展开。单击按钮会同时启用当前工具。选中子工具后，列表收起。窗口变窄时，按钮间距和宽度会缩小，整条工具栏仍保持一行。拖动时间轴上沿会收起列表，最大化窗口时，时间轴向上覆盖左侧工具栏下部，按钮大小和间距保持不变，向下拖动可重新露出按钮，右侧标尺开启时也会同步更新刻度。按 `F2` 收起时间轴后，工具栏仍然可见。

The first three groups on the drawing toolbar are Select, Lasso and Transform. Select includes Black Arrow and White Arrow. Lasso includes Polygon Lasso and Freehand Lasso. Transform defaults to Free Transform and also includes 3D Transform, Distort and Gradient. Available tools depend on the current view.

A small triangle marks a group. Hover or right-click to open its list above the horizontal toolbar or to the right of the vertical toolbar. Clicking the group also activates its last used tool. Selecting a tool closes the list. In narrow windows, spacing and button widths shrink to keep the toolbar on one row. Dragging the timeline divider closes open lists. In a maximized window, raising the timeline covers the lower toolbar buttons without resizing or moving them. Drag down to reveal them again. If the right ruler is visible, its ticks update as you drag. The toolbar stays visible when you press `F2` to collapse the timeline.

开发模式下变更工具栏分组结构时，旧窗口会沿用保状态重启流程以重建工具按钮；新工具组尚未初始化时不会中断旧窗口布局或阻止重启。

In development mode, toolbar group structure changes use the existing state-preserving restart to rebuild tool buttons. A group that has not yet been initialized in the old window does not interrupt its layout or block the restart.

油漆桶工具使用倾斜桶身、提手和水滴的线性图标，桶身与水滴采用主题色半透明填充，复用工具栏统一的线宽、圆角和留白。The Fill tool uses a linear tilted bucket, handle and drop icon with semi-transparent theme-colored fills, sharing the toolbar’s stroke width, rounded joins and spacing.

直线工具使用无端点标记的斜线图标；钢笔工具采用与笔刷一致的斜向笔杆、描边和浅色填充，并保留钢笔尖与中缝以区分工具。Line uses a diagonal stroke without endpoint markers. Pen shares the brush's diagonal handle, outline and tinted fill, with a split nib to identify it.

套索工具图标采用带指针的绳圈造型：自由套索为圆弧轮廓，多边形套索为折线轮廓，颜色跟随界面主题。Freehand Lasso uses a curved rope-and-pointer icon; Polygon Lasso uses its angular variant. Both follow the interface theme.

`Polygon Lasso` 与 `Freehand Lasso` 分别用于逐点绘制直线边界和拖动绘制自由边界；`Free Transform` 用于缩放、旋转和倾斜；`Distort` 用于可编辑三次贝塞尔包络扭曲。下文的 `Select` 路径编辑操作对应默认白箭头。

- 单击对象：选择单个填色、线条、文本或整体 SVG。
- `Polygon Lasso`：单击逐点添加直线顶点，每次松开左键后保留已添加的顶点；双击、按 `Enter` 或在至少三个顶点时点击首点附近提交。移动时会预览当前边；按 `Escape` 或右键取消。
- `Freehand Lasso`：按住左键拖动绘制自定义边界，松开提交；短促单击或退化路径不会改变选择。两种套索都支持按住 `Shift` 追加选择。
- 打开元件后，在 Basic Drawing 内可沿实际套索边界选出局部填色、线段和描边；完整圈住的填色也可与线段同时选择。切换到 `Select` 后可移动所选内容；取消未编辑的选区会恢复临时切分，圈选和移动均可撤销。元件实例、导入的 SVG、文字及带扭曲包络的对象仍按整体圈选；混合画笔按连通色块选择。Scene & Animation 的 2D 前视图支持套索，侧视与顶视保留投影选择工具。
- 在舞台选择绘制元素或整体对象时，时间轴会自动激活其实际所在图层；目标位于折叠文件夹或当前滚动范围外时，会自动展开并滚动到该图层。
- 点选和框选不限于活动图层。锁定图层不会抢占点选命中；下层内容仍可在未被不透明填色遮挡的位置选中，包括透过锁定的半透明上层。锁定的不透明填色仍保留遮挡，不会穿透选择完全隐藏的内容。
- 遮挡填色在透明与不透明之间切换后，可见选框会随之更新，不复用旧的遮挡结果。Selection outlines update when covering paint switches between transparent and opaque.
- 画布尺寸不是选择边界：平移或缩小视图后，画布外可见的图片和绘制对象仍可点选、框选；无需先移动回画布内。

  Click and marquee selection are not restricted to the active layer. Locked layers do not claim click hits, so exposed lower-layer content remains selectable through translucent locked layers. Opaque locked fills still occlude hidden content.

  Canvas dimensions do not restrict selection: visible images and drawing objects outside the canvas remain selectable by click and marquee after panning or zooming out.
- 黑白箭头在空白处拖框均可截取打散形状的局部填色和描边；选择框穿过 Line 或 Pencil 时，会沿框边把描边拆成框内与框外的开放曲线，并只选中框内部分。未打散图片、文字、整体 SVG 与元件仍按整体选择；已打散图片按纹理填色局部切分。Mixing Brush 只选择与框选范围实际着色相交的连通岛，外接矩形中的透明区域不会误选；按 `Shift` 追加选择。
- 在二维画布上，黑箭头（传统键位 `V`）和白箭头（`A`）的框选碰到未打散图片、文字、整体 SVG、分组或元件实例的一部分，就会选中整个对象。旋转画布后也按屏幕上的框选范围判断。
- 在二维正视图，用黑箭头或白箭头可以从空白处拖框，包括已选元件之间的空隙。使用任意变形时，在外框内拖动可移动整个选区，包括从透明处或成员之间的空隙起拖。手柄和变形中心仍可单独拖动。从框外空白处起拖可重新框选。框碰到元件的可选内容就会选中当前编辑层级的整个实例。`Shift` 单击可追加或取消单个元件，`Shift` 拖框可追加选择。如果变形手柄或变形中心盖住了对象，按住 `Shift` 单击仍能切换下方对象的选中状态。拖动手柄或中心仍执行变形或移动中心。右键单击已选元件保留多选，右键单击其他元件会先选中它，再打开菜单。
- In the 2D front view, either arrow can start a marquee in empty space, including gaps between symbols. With Free Transform, drag anywhere inside the frame to move the entire selection, including from transparent areas and gaps. Handles and the pivot retain their own drag actions. Start a new marquee in blank space outside the frame. The marquee selects each instance it touches at the current editing level. Shift-click a symbol to add or remove it. Shift-drag a marquee to add more. Shift-click through a handle or the pivot to toggle the artwork underneath. Drag the handle to transform the selection or drag the pivot to reposition it. Right-clicking a selected symbol keeps the selection. Right-clicking another symbol selects it before opening the menu.
  On the 2D canvas, a marquee with the Black Arrow (traditional shortcut `V`) or White Arrow (`A`) selects a whole bitmap, text object, intact SVG, group, or symbol instance when it touches part of the object. The marquee follows the screen rectangle when the canvas is rotated.
- 框选期间清除先前悬停曲线的控制柄；框选切分重排对象或切换画布后，旧悬停目标失效，需重新悬停才显示对应曲线的控制柄，避免残留控制柄误指向其他线段。
  Marquee selection clears previous hover handles. Geometry changes or canvas switches invalidate old hover targets; hover again to show the current curve's controls instead of retaining handles for a reused object index.
- 拖动已选对象：移动。指针悬停在已选直线、描边、填色或整体对象的主体上，以及整体移动期间，显示四向交叉箭头；移动已选边界描边或运动轨锚点时同样显示该光标。端点和曲率编辑使用十字光标，缩放手柄使用对应方向的双向箭头。
- 舞台获得焦点时按 `Ctrl+A`：仅全选当前帧实际曝光、可见且未锁定的内容；不会跨帧选择。Basic Drawing 优先选择本地对象，该帧没有本地对象时选择实际可见的嵌套实例；Scene & Animation 选择当前帧实际可见的可编辑场景实例。
- `Delete`：删除全部所选内容；Basic Drawing 可在一次操作中同时删除本地图形和嵌套元件实例，Scene & Animation 可删除一个或多个场景元件实例。
- `Ctrl+C` / `Ctrl+V`：复制并带小偏移粘贴全部所选内容，支持多选以及同时选择本地图形和嵌套元件实例；Scene & Animation 中可复制粘贴多个场景元件实例。场景实例和嵌套元件实例均粘贴到粘贴时当前选中的图层；一次粘贴多个元件时，全部使用该目标图层。
- 舞台选区可以跨工程标签粘贴到目标工程当前可编辑的内容图层。目标素材库会复用文件内容、像素规格与导入设置均相同的贴图，自动导入缺少的贴图和所需元件。撤销会移除这次放置，导入的库素材仍可继续使用。 / Stage selections can be pasted across project tabs onto the active editable content layer. The destination library reuses images with identical file content, pixel metadata and import settings, and imports required images and symbols. Undo removes the placements and keeps the imported library assets available.
- `F8`：把同一绘制图层中的所选对象转换为新元件，并在当前元件、当前图层和原位置留下该元件的嵌套实例。新元件以选区中心作为注册点；跨图层选区不会被压平转换。为保持遮挡关系，图层中仍有未选对象时，选区需是当前 Cel 的顶部连续对象组；新实例保留在已有嵌套实例后方。Convert to Symbol preserves stacking by accepting the topmost contiguous local objects and placing the new instance behind existing nested instances.
- 绘画与场景模式的画布右键菜单均提供 `Convert to Symbol / 转换为元件`，与 `F8` 使用同一转换命令；右键未选对象会先选中它，右键已选对象保留多选。二维场景中同一内容层内连续排列的一个或多个实例可转换为普通元件，三维场景保留为三维元件；实例位置、动画和层内顺序保留，支持一次撤销。混合本地绘制与实例、跨层或不连续的实例选区不转换。开放绘画画布沿用“添加元件”流程，保留原画布内容。

  Drawing and Scene canvas context menus expose Convert to Symbol, sharing the F8 command. Contiguous instances from one scene content layer become a reusable 2D or 3D symbol without changing their placement, animation or stacking, with one-step undo. Mixed local/instance selections, cross-layer selections and noncontiguous instance selections are rejected; the open drawing canvas keeps its existing non-destructive Add Symbol workflow.

- 方块地形转为元件后，沿原轴缩放时，完整贴图和薄地被贴图沿共享边缘对齐。二维正视时，透明轮廓透出下方图层。进入元件仍可逐张编辑贴图。选中元件时显示实例选框，图层的地形高亮框会在取消选择后恢复。
- 在二维正视图中，使用调色和排除混合（Exclusion）的地形元件可在 Direct2D 上按图层顺序合成，包括复制到其他图层后相互重叠的元件。拖动元件、缩放、平移和播放二维元件动画时，未变化的方块地形可以继续复用区块绘制缓存。

  After terrain is converted to a symbol, full tiles and thin ground cover share aligned edges during axis-aligned scaling. In the 2D front view, transparent outlines reveal the layers underneath. Open the symbol to edit individual tiles. Layer and selection highlights show one terrain outline per instance.

  The 2D front view can composite tinted terrain symbols with Exclusion in Direct2D, including overlapping copies on separate layers. Unchanged terrain chunks can stay cached during symbol dragging, zooming, panning, and 2D symbol playback.
- `Ctrl+Z`：撤销。
- 框选或套索产生的临时填色、线段切分会随首次实际编辑一起撤销，一次撤销即可恢复选择前的完整形状、材质和描边，不需要再次移动来触发合并。连续多次编辑仍逐步撤销，已经实际移开的部分不会提前合并。
- 在场景画布框选笔迹的一部分并按 `Del` 后，再次框选时已删除的区域保持空白。按一次 `Ctrl+Z` 可恢复切分前的完整笔迹。

  In the scene canvas, after selecting part of a brush stroke with the marquee and pressing Delete, the removed area stays empty when you select again. Press Ctrl+Z once to restore the original stroke.

Free Transform 控制框：

- 方形手柄：缩放。
- 已旋转的矩形、椭圆、三角形、多边形和星形进行非等比缩放时，若产生剪切，会自动转为路径以保留真实轮廓，避免形状偏离光标；等比缩放及无需剪切的缩放仍保留参数形状。一次撤销可恢复变换前的形状类型。

  Rotated rectangles, ellipses, triangles, polygons, and stars become paths when nonuniform scaling introduces shear, preserving the affine outline. Uniform and shear-free scaling retain parametric shapes; one undo restores the original shape type.
- 拖动缩放手柄时，`Shift` 会临时切换等比／自由缩放，方向由 `Settings → Editing → Operation preferences...` 中的「使用 Shift 启用等比缩放」决定。该偏好默认**开启**：不按 `Shift` 时自由缩放，按住 `Shift` 时等比缩放。关闭后反过来：不按 `Shift` 时等比缩放，按住 `Shift` 时自由缩放。所有对象（矢量形状、元件、图片、文本与导入 SVG）的角手柄和边手柄都遵循同一规则；拖动中按下或松开 `Shift` 会切换当前缩放模式。
- 将鼠标移到方框角外的旋转区域，出现带圆形旋转箭头的黑箭头光标后，按住拖动即可旋转。

  Hover over the rotation area just outside a corner and drag when the black pointer with a circular arrow appears.
- 旋转时，控制框随图形一起转动。松手后保留拖动结束时显示的框，可以继续使用手柄。点击舞台空白处取消选择，再选中对象时，控制框会按当前几何重新计算。

  The frame rotates with the artwork and keeps its final shape when you release the pointer. Its handles remain available for further edits. Click empty Stage space to deselect, then select the artwork again to fit a new frame to the current geometry.
- 将鼠标移到方框边中点外侧附近，出现倾斜光标后按住拖动即可倾斜。

  Hover just outside an edge midpoint and drag when the skew cursor appears.
- 元件倾斜拖动时直接预览剪切后的轮廓，首次拖动与松手后的结果保持一致；源元件几何不受预览修改。
- 位图仍是整体对象，没有可编辑顶点，但支持自由变换倾斜、旋转后的非等比缩放以及水平／垂直翻转；已有包络扭曲会一起变换。变形只作用于当前放置对象，不改写共享图片资源；含位图的元件实例在场景中倾斜或翻转也保留真实图像形状。导入 SVG 与文本的整体编辑限制不变。

  Placed bitmaps support Free Transform skew, nonuniform scaling after rotation, and horizontal/vertical flips, including existing envelope distortions. These edits affect the placement rather than the shared image asset; sheared or mirrored scene symbol instances preserve bitmap geometry as well.
- 中心十字：旋转中心，可拖到任意位置。

选中元件实例后，属性面板中的 `Restore original size / 恢复原始大小` 仅将所选实例的 X/Y/Z 缩放恢复为 100%，保留位置、旋转、倾斜、滤镜和其他属性；仅旋转或倾斜且缩放已为 100% 时不需要此操作。操作支持多选，一次撤销即可恢复；关闭 Auto Key 时修改当前曝光的源关键帧，开启时在当前帧创建或编辑关键帧。

Restore original size resets only the selected placements' X/Y/Z scale to 100%; position, rotation, skew and effects remain unchanged.

Distort 控制框：

- 方形锚点：拖动角点或边界锚点修改包络；拖动框内可整体移动包络。
- 圆形方向柄：用三次贝塞尔控制边界曲率；拖动方向柄时按住 `Shift` 可保持锚点两侧切线连续。
- 按住 `Ctrl` 单击包络边界：在命中位置添加扭曲锚点。插点使用精确曲线分割，添加瞬间不会改变当前扭曲形态。整个包络全局只允许存在一个插入锚点：四个角点属于固定结构锚点，不占用该名额；已有一个插入锚点时再次单击边界不会添加第二个锚点。旧工程中已存在多个插入锚点的包络会在下次写入时自动折叠为单个锚点，折叠会保留边界曲率而不是把曲线拉直。
- 未预先选择对象时，第一次点击对象会先建立扭曲选择框；随后即可直接拖动锚点、方向柄或包络内部。
- 扭曲支持当前帧中的基础图形、文本、普通对象、导入 SVG、混色区域和嵌套实例，也可在 `Scene & Animation` 中用于场景实例。
- 场景实例在投影 2D 视图中也会显示可编辑的扭曲包络；撤销变换后重新选择实例仍可直接扭曲。
  Scene instances expose an editable Distort envelope in projected 2D views, including after undoing a transform and reselecting the instance.
- 位图扭曲只作用于当前放置对象，保留透明区域，不改变 Vault 中共享的原图。切回 `Select` 后可以整体移动，包络跟随图片。支持 GPU 预览的二维舞台在拖动时直接绘制原图纹理，其他场景可使用软件预览。扭曲参数支持保存和撤销。
- 位图按原素材精度生成透明贴图，同时缓存选择轮廓和场景裁剪边界。缩放、平移、窗口尺寸、帧号、背景、舞台遮罩或透明度变化时可复用贴图。图片内容、擦除范围、采样设置、位置、尺寸、旋转或包络变化时重新生成。编辑一个图形不会清空其他图片的扭曲结果。结果缓存最多保留 4,096 项、合计 64 MiB。超出尺寸、内存或网格精度预算的图片在缩放时仍可能重算。放大后的细节受原图精度限制，`Point` 采样保持最近邻。
- 扭曲普通纯色图形或闭合路径后，松手即得到可编辑的贝塞尔路径，复合路径保留孔洞。普通线条和铅笔笔画保持开放，多段圆头线会转为一条可编辑的自由线。再次扭曲时从当前轮廓开始，工程中不再为这些结果保存扭曲包络。撤销可回到变形前的图形。
  Distorting a solid shape or closed path commits editable Bézier curves with their holes intact. Pencil strokes and lines stay open. A round-ended line that needs several curves becomes one freehand stroke. The next drag starts from the new geometry. Undo restores the previous shape.
- 在普通图形的控制框上用 `Ctrl` 插点后，可以直接拖动新锚点。单独插点不改变图稿。拖动时，简单二维场景可用 Direct2D 绘制矢量预览，同一位置的填色和描边共用拟合曲线。
- 渐变、文本、位图、未拆散的 SVG、混色区域、元件实例和无法完整转成路径的特殊描边等仍保留必要的包络参数。旧工程中的扭曲继续按原有顺序显示，单独选择带包络的对象可调整最后一层扭曲。
  Gradients, text, images, intact SVGs, mixed paint, symbol instances and strokes that need special endpoint styles retain their mappings where necessary. Existing projects keep their original envelopes until you edit them.
- 包络锚点和方向柄可以越过相邻边或对边，可形成凹陷、自交、局部折叠、整体压平和反向翻转；这些形态会按偶奇规则显示重叠区域。折叠位置存在多个可能源点时，编辑器会稳定选择重映射误差最小的源点继续操作。只有坐标成为非有限值、锚点数据损坏或所有锚点完全缩成同一点时才会拒绝本次拖动。

机制：选择可能落在完整对象，也可能落在填色、描边或由交点分割出的局部。移动局部时，软件会把虚拟拓扑部分实体化为可编辑对象；一次拖动仍只生成一个撤销步骤。

图形调整提交时，按既有 Adobe Animate 风格的合并绘制规则重新计算局部拓扑：自交填色拆成有效轮廓，同色填色合并、异色填色覆盖，独立描边在新交点处分割。端点、曲率、移动、变换及边界拉弧复用同一套规则。计算以被修改对象及其关联填色为起点，通过空间查询寻找同图层、同 Cel 的相关邻居；不对远处无关图形执行全场景布尔运算。拖动预览结束后提交，拓扑变化包含在原操作的一步撤销中。
On commit, shape edits recompute local topology using the existing Adobe Animate-style merge drawing rules: resolve self-crossing fills into valid contours, merge matching fills, overwrite different fills, and split independent strokes at new intersections. Endpoint, curvature, move, transform, and boundary-arc edits share these rules. Edited objects and linked fills seed spatial queries for relevant neighbours in the same layer and Cel; distant objects do not undergo a scene-wide Boolean pass. Topology commits after the drag preview and remains part of the same undo step.

单条封闭边界自交形成两个封闭填色区域时，两块填色均保留，边界曲线在交点处切分并建立端点；不会通过删除回环来消除自交。
When a closed boundary crosses itself into two filled faces, both faces remain, with boundary curves split into endpoints at the intersection. The loop is not discarded.

黑箭头移动填色时不临时置顶，而通过无高亮的原位半透明参照及上方对象重叠区域的淡化确认位置；纯色与渐变保留原有外观，多选对象保留相对顺序。白箭头的路径编辑反馈保持原有规则。Black-arrow fill movement uses a plain translucent origin reference and faded occluders rather than promoting the fill to the front. Solid and gradient paint keep their appearance and multi-selections retain relative order; White Arrow path-editing feedback is unchanged.

### 锚点与曲线

- 基础绘制中的移动、端点/方向柄、弧度与折角拖动以松开左键的位置作为最终位置，即使最后一次鼠标移动消息尚未送达；已经开始的移动或变形拖回按下位置时会还原到起始状态。`Ctrl` 框选不会被当前选中对象的普通句柄抢占，可编辑曲线原有的 `Ctrl` 插点/折角手势仍优先。
  Basic Drawing commits move, handle, arc and corner drags at the left-button release position. Returning an active move or transform to its press position restores its starting state. Ctrl-marquee bypasses ordinary selected-object handles while existing Ctrl curve-edit gestures retain priority.

- 选择独立 Line、Pencil 描边、Path 描边或可编辑填色边界后，会显示锚点和贝塞尔控制柄；Pencil 只显示指针所在曲线段的四个手柄，避免长笔迹同时显示过多锚点。
- `Simple Pen` 与 `Line` 新建的线段按二次贝塞尔编辑：两个端点的蓝色辅助线汇聚到同一个蓝色控制方格，选中轮廓使用浅金黄色与较深的金色光晕。`Pen`、Pencil、形状边界及其他生成来源使用三次贝塞尔与默认的两个独立方向柄，其高亮不变。复制、拆分、撤销和保存重开保留编辑类型；未记录来源的旧工程线段默认按三次编辑，已有曲线几何不变。
- 位图、导入 SVG 与文本不显示锚点和方向柄；它们按整体对象选择，只显示整体包围框。
- 直线绘制、延伸分支、拉弧和折点拖动会立即处理首个移动位置，后续高频输入按显示帧合并为最新位置，减少重复吸附和几何计算。松手仍以实际松手位置提交；取消操作或丢失鼠标捕获时清空排队预览。
  Line drawing, branch extension, arc reshaping and corner drags respond to the first move immediately, then coalesce rapid input to the latest position for each preview frame, reducing repeated snapping and geometry work. Release commits the actual release position; cancellation or capture loss clears queued previews.
- 拖动共享端点时，相连线条会保持连接；拖动过程中实际描边与黄色编辑线、端点手柄同步刷新，直线折角也保持重合。端点及折点编辑的对象吸附半径为屏幕上的 8 像素，关闭吸附后可自由调整这些编辑点。直线工具始终可以直接连接当前层的端点，开启对象吸附或按住 `Ctrl` 时吸附半径扩大到 32 像素。拖动新拆出的折点时排除正在编辑的两段，按住 Ctrl 创建折点不会强制开启对象吸附；抓取偏移在整个拖动中保持，回到按下位置恢复原锚点。
  Connected endpoints stay joined during dragging; the actual stroke, yellow editing outline and endpoint handles update together, including straight corners. Endpoint and corner editing snaps within 8 screen pixels, while drawing retains its 32-pixel radius. Disabling snapping allows free adjustment. A new corner excludes both edited segments from snap targets; holding Ctrl to create it does not force object snapping on. The initial grab offset is preserved, and returning to the press position restores the original anchor.
- 线段（`Line`、Pencil 描边、未填充的 Path 描边）作为独立对象编辑：**调整曲率**时可让重合的填色边界一起变化——拖动曲率方向柄（三次线段的两条方向柄、二次线段的单个控制方格）、在未选中线段上拖动中段拉弧、`Ctrl+拖动` 拉折角、拖动 Pencil 锚点，以及与边界重合的端点共享关系，都会同步该填色的对应边。拖动独立绘制的线条端点、移动整条已选线段，或用变换框缩放、旋转、倾斜线段时，填色边界保持在原处。单独改过线宽的原始边界仍属于填色，拖动它的端点会同步调整轮廓。填色也可以随时通过自己的边界控制点单独编辑。
  Strokes (`Line`, Pencil freehand, unfilled Path strokes) are independent objects: dragging a **curvature** handle (either direction handle of a cubic stroke, the single control of a quadratic one), pulling the arc of an unselected stroke, `Ctrl`+dragging a corner, dragging a Pencil anchor, or moving an endpoint shared with the fill boundary keeps a coincident fill edge in sync. Dragging the endpoint of a separately drawn line, moving a selected stroke or transforming the stroke leaves the fill in place. An original boundary with its own width still reshapes its fill when you drag the endpoint. Fills stay editable through their own boundary controls.
- 独立线段（包括封闭填色外的线段）的端点命中优先于曲率控制柄和中段拉弧；端点与曲率调整区域重叠时，拖动会调整端点，未选中线段也遵循此规则。
  Independent Line endpoints, including lines outside closed fills, take priority over curvature handles and arc dragging. When their hit areas overlap, dragging edits the endpoint, even when the line is unselected.
- 封闭填色的边界描边同样优先命中黄色端点，避免曲率手柄或未选中边界的拉弧手势抢占端点拖动。拖动这种边界端点会同时调整填色轮廓与相连边界，不会把描边分离成独立线段。
  Closed-fill boundary strokes also prioritize yellow endpoints over curvature handles and unselected-edge arc dragging. Dragging a boundary endpoint reshapes the fill and connected boundary edges together, without detaching the stroke into an independent line.
- 拖动曲线锚点会同时平移该锚点附着的控制柄，保留原有曲率；直接拖动控制柄只调整对应切线。
- 直接用左键拖动 Line 的独立端点会重新弯曲该段：被拖端跟随指针，另一端固定，位移沿整段逐渐减弱，带动较大范围的曲线一起移动，避免控制点钉在原处造成局部过度折弯。二次控制点跟随一半位移；三次方向柄从靠近被拖端到远端分别跟随三分之二、三分之一位移，不锁定原切线。二次段保留一个控制点，三次段保留两个方向柄，编辑类型不变；原本笔直的段仍保持新的直线弦。共享折点使用独立的角点拖动：所有相连端点一起移动，外侧端点及按下时的控制点保持固定，允许尖角左右摆动、切线转向和反向回弯；不会把独立端点的整段跟随规则套到折点上。单独拖动外侧端点只重塑对应线段。弯曲段可以拉平后继续反向回弯，拖回按下位置可恢复原形，一次拖动作为一步撤销。
  Dragging an unshared Line endpoint reshapes its curve: the dragged endpoint follows the pointer, the opposite endpoint stays fixed, and displacement decreases linearly along the segment so the curve body follows instead of folding around stationary controls. The quadratic control follows half the displacement; cubic handles follow two thirds near the dragged end and one third near the fixed end, allowing the tangent to change. Quadratic segments retain one control and cubic segments retain both handles without changing degree; originally straight segments remain straight. A shared corner moves all connected endpoints together while keeping the outer endpoints and gesture-start controls fixed, allowing the tip to swing left and right and its tangents to reverse. The distributed motion used for free endpoints does not apply to shared corners. Dragging an outer endpoint reshapes only its own segment. Curves can pass through a flat position and reverse their bend. Returning to the press position restores the original shape, and each drag uses one undo step.
- 拖动未选中线段的中段会拉出平滑弧线：被拖到的曲线上那一点按鼠标位移移动，控制点由原曲线求解，不会在第一帧跳到光标位置；控制方格从偏离中心的位置抓取时也保留初始偏移。已选中线段的本体拖动则移动整段。`Ctrl+拖动` 中段会改用角点手势：原线段在命中处拆成两条独立 Line，两条线共享命中点的端点，拖动时该共享端点跟随指针、两条线的另一端保持不动。原本笔直的线段仍得到由两条直线段组成的折角；原本弯曲的线段按 de Casteljau 精确分割，拆分瞬间不改变形态，拖动时两半各自保留拆分得到的曲率——二次段保留自己的单控制点，三次段保留两个方向柄——只移动角点而不会把弧拉直，与 Animate 的角点行为一致。拖动过程中即使某一半暂时拉平，继续拖动仍沿用切分时的控制点，拖回起点可恢复切分时的弧形。拆分只在指针移动超过拖动阈值后提交，未拖动就松手会还原为原来的一条线段，一次 `Ctrl+Z` 可撤销整个手势。
- `Ctrl+左键` 点击可编辑曲线可插入锚点；`Ctrl+右键` 点击真实锚点可删除。
- `Alt+单击` 曲率控制柄可把该段恢复为直线。
- 拖动线段端点时按住 `C`，可在 8 屏幕像素内吸附连接同图层的其他线段端点，即使对象吸附已关闭；松开 `C` 后恢复原吸附设置。该手势只吸附端点，不吸附线身。
  Hold `C` while dragging a line endpoint to connect to another line endpoint in the same layer within 8 screen pixels, even with object snapping disabled. Release `C` to restore normal snapping. This gesture targets endpoints only.
- 调整矩形等填色形状的一条边后，可直接拖动同一形状的另一条未选边继续调整弧度；快速连续操作不会切换为整形移动或连通描边选择。已选边的主体拖动仍保留原有移动/分离行为。
  填色边界弯曲沿用按下时的两个控制点与抓取位置，根据指针位移调整弧度，不再把两个控制点直接吸到鼠标处；第一帧立即响应，拖回按下位置恢复原边界。拖动填色边界上的锚点（含 `Ctrl` 插入的折点）时，填色区域同样随指针实时更新，取消拖动会恢复原边界。分离已选边时也保留从按下开始的完整位移。
  Fill-boundary bending preserves the original controls and grab offset, responds on the first drag sample and restores the original edge when dragged back. Dragging a fill-boundary anchor — including the corner Ctrl inserts — reshapes the filled region live as the pointer moves, and cancelling restores the original boundary. Detaching a selected edge also preserves the full displacement from the press position.
  连续弯曲后分离并移动边线时，快速双击不会改选连通描边；松手后线段停止跟随鼠标。分离线被交点物化或再次拆分后仍与原填色独立。弯曲期间失去鼠标捕获会取消该次弯曲并清理操作状态。
  Rapid clicks during edge detachment do not select connected strokes. Detached strokes stop moving on release and remain independent after intersection materialization or splitting. Losing mouse capture cancels an active boundary bend and clears its pointer state.

机制：Pencil 保存为开放的三次贝塞尔节点，并同步维护采样折线供渲染、命中、框选、擦除和填色边界计算使用；编辑、框选切分或交点切分都不会把笔迹转换为闭合 Path，也不会生成末点到首点的额外线段。Pencil 的预览和最终提交使用同一套连续平滑与拟合误差，平滑值越高，允许合并的轨迹跨度越长，但首尾点和误差边界保持稳定。旧工程中只有采样折线的 Pencil 会在首次实际拖动控制柄时生成精确节点，单纯悬停不会修改工程；一次拖动只产生一个撤销步骤。Pencil、独立 Line、填色边界和形状描边使用同一套交点关系；新笔画经过交点时会物化为可独立选择的开放曲线段。由平滑 Pencil 描边围成的新 Fill 会在误差范围内拟合为少量贝塞尔段，不会把每个采样点显示成锚点；自相交 Fill 的交点也会作为共享锚点同步移动。

已选填色或线段在检测到首个位移时，会先平移已经缓存的选择几何并立即提交一个 GPU 覆盖层帧；CPU 随后准备轻量撤销状态、局部拓扑实体化和边界关系，完成后由真实模型帧接替预览。首次可见反馈以 `30 ms` 为预算，不再等待复杂拆分事务结束。后续指针输入按显示帧合并，并在松手前应用最后位置；层级、检查器和复杂覆盖层刷新会继续延迟到指针交互结束。舞台在低缩放倍率、缩放操作和拖拽画布期间保持逐对象完整预览，不切换为摘要色块；密集场景的交互帧率可能因此降低。

复杂场景中的选择轮廓保持静态高亮；较小场景保留脉冲动画，避免大型画布为了装饰动画持续整帧重绘。

### 控制框类型

选中对象后显示哪一种框，由对象类型决定：

| 控制框 | 适用对象 | 可做的操作 |
| --- | --- | --- |
| 橙色路径轮廓（锚点 + 方向柄） | Line、Pencil 描边、Path 描边 | 编辑曲线锚点与曲率 |
| 绿色填色边界（锚点 + 方向柄） | 可编辑填色 | 逐顶点变形 |
| 薄荷矩形包围框（四角缩放手柄） | 矩形、椭圆、多边形、路径、位图、导入 SVG、文本等填充 / 整体对象 | 整体移动、四角缩放 |
| 蓝色细框（方柄缩放、角外旋转、边中点外侧倾斜、中心十字） | `Free Transform` | 缩放、旋转、倾斜 |
| 绿色虚线网格包络（方锚点 + 圆方向柄） | `Distort` | 包络扭曲 |
| 薄荷矩形框（中心十字锚点，与主舞台填充对象同款） | 元件 / 组合实例 | 整体变换 |

整体对象（位图、导入 SVG、文本、未拆散的混色笔画）没有可编辑顶点几何，选择工具不显示填色边界的锚点或方向柄。它们支持整体移动、缩放和旋转，也可使用 `Distort` 编辑扭曲包络；扭曲后的选择轮廓按实际边界显示，缩放和旋转使用 `Free Transform`。

## 7. Fill、Stroke 与基础着色

停靠着色面板随调随生效；设置中的工作区颜色浮层实时预览，随设置保存或取消。独立的专业颜色对话框会实时预览，点击 `OK` 提交；点击 `Cancel`、窗口关闭按钮或按 `Esc` 恢复打开前的颜色。合法 RGB Hex 输入更新预览，不完整或非法输入保留最后有效颜色。对话框 `Reset` 将预览恢复原色。对象、灯光、图层和分组颜色沿用各自撤销机制，一次确认的颜色窗口编辑合并为一条记录。

Docked color editors apply changes directly. The workspace-color picker previews changes within Settings; Save persists the draft and Cancel restores the saved color. The modal professional color dialog previews changes, commits with OK and restores the opening color on Cancel, Escape or closing the window.

取消图层或图层组调色不会新增撤销记录；原先未设置自定义颜色的图层组仍使用默认颜色。图层组管理窗口中的颜色子窗口也必须确认才更新暂存配置。

Canceling layer or tab-group color editing adds no undo entry and preserves an inherited tab-group color. The color subdialog in tab-group management updates its draft only after confirmation.

右侧基础着色面板顶部用于切换编辑目标：

- `Fill`：填色、文本和笔刷轮廓的内部材质。
- `Stroke`：Line、Pencil 和形状边界的颜色与线宽。

面板使用传统的二维色域方块和竖向主通道条，并支持 RGB、HSV、HSL、CIELAB（D65）、Hex、透明度、纯色和渐变。模式切换会保留当前颜色与 Alpha：RGB 使用 `R | G/B`，HSV 使用 `H | S/V`，HSL 使用 `H | S/L`，Lab 使用 `L* | a*/b*`；竖条控制分隔线左侧的主通道，方块控制右侧两个通道。拖动标记时颜色会实时预览，一次连续拖动只生成一个撤销步骤，按 `Esc` 可取消本次拖动。

Lab 模式提供可按 0.1 步进编辑的 `L*`（0 到 100）、`a*` 和 `b*`（-128 到 127）通道；超出 sRGB 可显示色域的 Lab 值在转换时按 RGB 通道裁剪，Alpha 保持不变。先选择目标，再修改颜色；修改单个已选对象时会更新选择，未选择对象时会作为下一次绘制的默认材质。

在舞台选择填色时，检查器会优先切换到 `Fill` 颜色；选择独立描边或填色边界描边时会优先切换到 `Stroke` 颜色。选择整体对象时继续按对象类型使用默认材质目标。

操作提示：

- 找不到颜色编辑器时，确认右侧检查器已展开，并点击 `Fill` 或 `Stroke` 目标。
- 文本只使用 `Fill` 和透明度，不使用 Stroke 或渐变。
- 直接修改渐变对象的纯色会把该材质切回纯色。
- 线宽使用 pt；舞台缩放不会改变其工程尺寸。

机制：同一图层内先绘制所有 Fill，再绘制 Line、Pencil 和边界 Stroke，因此描边通常显示在填色上方。图层 0 位于最上方。

## 8. 图层

底部时间轴左侧管理图层：

时间轴顶部的 TabGroup 标签采用与着色面板一致的分段切换样式：标签按文字宽度紧凑排列，图层、地形及自定义时间轴组标签使用较小字号与较矮的标签高度，全部标签保持原有字号与尺寸，文字居中，选中项使用主题实色底并贴齐下沿、底部保持平直，未选中项融入面板背景，悬停时高亮；高对比度模式保留系统描边与颜色。标签按组筛选图层列表：`Layers` 收纳普通图层，`Terrain` 收纳碰撞地形，`All` 显示全部图层。切换标签只改变时间轴中的显示，不改变舞台渲染、图层可见性、遮罩关系或动画播放。可以创建自定义组、重命名组，并通过图层右键菜单将所选图层分配到组；删除自定义组会把其中的图层移回 `Layers`，保留全部内容。分组编辑支持撤销，分组名称、归属和当前标签随工程保存。

分组栏右侧有新增分组和设置按钮。点击齿轮打开图层组管理窗口，拖动标签或按 `Ctrl+左/右方向键` 调整顺序。越靠左的组越靠底层。确认后，“全部”列表与舞台遮挡顺序一起更新，组内顺序保留。取消或按 `Esc` 放弃调整。内置普通图层组和地形组可以排序。`All` 只用于查看，不参与排序。每个时间轴最多新建 32 个自定义分组，已有工程中的分组全部保留。

排序窗口采用紧凑布局：排序带显示序号、分组名称和图层数量；也可点击“向左 / 降低”“向右 / 升高”逐级调整，边界位置自动禁用相应按钮。选中分组的名称、数量、管理操作与图层明细集中在下方；空分组显示明确提示。长名称省略显示，悬停查看完整内容。窗口内的修改仍在点击“确定”后统一应用。

分组使用色标、序号、粗体名称与次级数量区分信息，右上角手柄提示可拖拽；选中项使用主题强调色。明细标题右侧集中显示“重命名、删除、颜色、重置”，其中“重置”恢复默认分组颜色，悬停按钮可查看完整说明。按钮提供悬停、按下与键盘焦点反馈，方角／圆角跟随全局外观设置。

The compact group-order dialog shows each group's position, name and layer count, with a color marker and a drag grip. Use **Move left / lower** or **Move right / higher** for precise steps; unavailable directions are disabled. **Rename**, **Delete**, **Color** and **Reset** appear beside the selected group's heading; **Reset** restores the default group color. Buttons show hover, pressed and keyboard focus states and follow the application's corner preference. Changes apply together when you click **OK**.

直接按住时间轴顶部的分组标签左右拖拽，也可调整分组排序。标签只显示名称，悬浮提示显示序号。拖拽标签跟随鼠标，相邻标签让位，高亮竖线标出落点，松开后同步修改“全部”列表和舞台层级；左侧分组更低，右侧分组更高。拖到标签栏边缘可翻动被折叠的标签，按 `Esc`、失去鼠标捕获或在标签栏外松开则取消，普通点击仍切换筛选。`All` 固定且不可拖动。

分组排序支持一次撤销并随工程保存。旧工程在首次确认排序前保持原来的叠放顺序；启用排序后，调整归属和新增图层会保持分组层级，在“全部”视图中跨组拖动图层或图层组，或通过右键“移动到分组”改变归属时，会先弹出二次确认，无需先启用分组排序；点击“确定”移入目标组，取消则保留原位置，同组内排序无需确认。文件夹及其子图层、遮罩及其关联内容作为整体归属同一个分组，调整其中任一成员归属会移动整个关联块，保留文件夹与遮罩关系。切换分组标签仍只改变列表筛选，不改变舞台内容。

Drag group tabs directly on the timeline’s top tab bar to reorder them. Tabs show names only, with ordinals in hover tips. The dragged tab follows the pointer and neighbours make room; the insertion line shows the destination; releasing updates the All list and stage stacking in one undoable command. Left is lower and right is higher. Hold at the bar edges to reveal hidden tabs. Esc, losing capture, or releasing outside the bar cancels. Clicking still switches filters, and All stays fixed.

The add-group `+` follows the last visible group tab, with the settings gear fixed at the far right of the tab bar. The group order dialog is available from the settings gear or the tab context/overflow menu. The compact dialog has one horizontal tag strip, ordered from left (bottom) to right (top), with ordinals and member layers in hover tips. Confirming updates both the All list and stage stacking while preserving the layer order within each group. `Ctrl+Left/Right` provides keyboard reordering. Up to 32 custom groups can be created per timeline, in addition to Layers and Terrain. All is a view, not a sortable group. Sorting is saved and undoable; Cancel leaves the project unchanged. In All view, dragging a layer or layer group into another group or using Move to tab group asks for confirmation before changing the document, including projects that have not enabled group sorting; Cancel keeps the original placement. Reordering within the same group does not prompt. Folder children and linked mask/content layers move together. Legacy projects keep their original stack until sorting is confirmed.

右键 TabGroup 标签可设置自定义颜色或恢复默认颜色；普通图层组、地形组和自定义组均支持，`All` 保持主题默认外观。颜色显示在标签及分组菜单的色样中。“全部”视图内同组图层使用一致的行底色与色块，优先采用分组自定义颜色；未设置时使用稳定的分组识别色，选中状态仍有高亮。切换到“图层”、地形或自定义分组视图时保留各图层原有颜色显示。分组识别色仅用于时间轴，不改变原始图层颜色、舞台材质或渲染。溢出菜单中也可调整分组颜色。颜色对话框实时预览，点击 OK 提交；取消或按 `Esc` 恢复原色。颜色随工程保存，一次确认调色以及恢复默认均可撤销。

In All view, layer rows in the same group share a background tint and swatch, using the custom group colour or a stable fallback. Selection remains highlighted. Individual group views retain each layer's original colour display. This affects timeline presentation only.

- `+`：新增普通图层并切换到新层，清除此前的帧选区，仅突出新层当前帧；撤销新增会恢复原图层和帧选区。新建 Folder、Mask 或地形层同样清除旧帧选区。
- 在基础绘制、元件和场景与动画的时间轴中，单击文件夹加号图标可新建 Folder。场景时间轴会把当前选中的场景图层及其关联遮罩收纳进去。没有选中场景图层时创建空文件夹。文件夹可展开、折叠，也可接收拖入的图层。新建操作可一步撤销，文件夹归属随项目保存。
- 眼睛：显示或隐藏。
- 锁：禁止选择和编辑。
- 彩色方块：显示图层颜色和 Outline 状态。
- 拖动名称：调整顺序或放入文件夹。
- 右键名称：重命名、新建 Folder/Mask、设置颜色和其他图层命令。
- `Move Layer Up` / `Move Layer Down`：向列表上方 / 下方移动一层；列表越靠上，画面层级越靠前。

时间轴图层列表上方的眼睛、锁和方块列头是图层总控：单击眼睛可显示或隐藏全部图层，单击锁可锁定或解锁全部绘制图层，单击方块可在正常显示与全部 Outline 之间切换。图标会反映当前是否全部开启；存在混合状态时，下一次点击会统一开启。每次总控操作只产生一条撤销记录，元件时间轴中的嵌套实例也会跟随可视总控同步显示或隐藏。

单击图层名称会选中图层。按住图层名称并移出系统拖动阈值后才开始排序。拖动时图层行留在原位，高亮插入线随指针指示落点。拖到 Folder 中部或兼容的 Mask/内容层中部时，整行目标高亮表示放入文件夹或建立遮罩关系。拖动 Mask 行会搬动整个遮罩组；拖动已被遮罩的内容层到普通位置或 Folder 会自动将它移出原遮罩层。松开鼠标后应用调整，整个操作可一步撤销。

多选图层：

- `Ctrl+单击`：追加或取消。
- `Shift+单击`：连续选择。
- 时间轴获得焦点时按 `Ctrl+A`：选择当前可见图层。

眼睛、锁定、Outline、颜色和混合模式可以批量应用，并合并为一次撤销。重命名、新建和移动仍只针对当前目标。

### Folder 与 Mask

- Folder 用于收纳图层。单击文件夹图标或左侧箭头可展开或折叠子层，操作只改变时间轴列表。隐藏、锁定或 Outline 文件夹会影响其子层。
  Click the folder icon or the arrow to its left to expand or collapse its child layers. Add Folder Layer also works in Scene & Animation. It wraps the selected scene layer and its linked mask, or creates an empty folder when no scene layer is selected. Folder membership is saved with the project.
- Mask 位于内容层上方，使用当前 Cel 中的封闭填色裁切内容。锁定 Mask 后隐藏遮罩图形本身，只保留裁切结果。
- 右键已被遮罩的内容层并选择 `Move Out of Mask Layer`，可解除遮罩关系并把该层保留在原 Mask 后方；该操作适用于绘制时间轴和 Scene Mask。
- 空、隐藏或当前帧没有内容的 Mask 不会显示被遮罩层。
- Mask 图层可以和普通绘制图层一样，在两个有内容的关键帧之间创建 `Shape Tween`；中间帧使用现有形状补间规则生成遮罩轮廓。

机制：遮罩先裁切，再执行图层混合和透明度计算。

单元件 SVG 导出会保留锁定 Mask 的裁切；空、隐藏或当前帧为空白曝光的 Mask 会输出透明覆盖，不会露出原始内容。同一个 Mask 被多个内容层引用时，导出只生成一个遮罩定义。工程保存重开会保留已有的共享遮罩引用；当前 UI 建立遮罩关系仍使用单内容层绑定。FLA 可导入锁定遮罩及共享遮罩关系，复杂嵌套效果请核对转换画面。

Single-symbol SVG export retains clipping from locked masks. Empty, hidden or blank-exposure masks suppress their content, and shared masks use one SVG definition. Save/Open preserves existing shared mask references; creating a mask link in the UI still binds one content layer. FLA import supports locked masks and shared mask links. Review complex nested results.

对元件内直接绘制的原生遮罩，重复放置元件时每次放置使用该位置的遮罩变换；同一元件经不同嵌套分支或场景实例出现时，不会与其它位置的遮罩串绑。

Masks drawn directly in a native symbol keep their own transforms when that symbol is placed repeatedly, including placements reached through different nested branches or scene instances.

普通二维矢量组合绘制已接入嵌套遮罩：不同遮罩取交集，同一遮罩内的独立图元取并集，保留曲线与复合路径孔洞；锁定遮罩的嵌套图形不作为正文显示。文件夹的滤镜先接收完整子层输入，再由父遮罩裁剪结果。场景参考投影、播放缓存等路径仍在对齐。

The standard 2D vector composition renderer intersects nested masks, unions separate objects within each mask, retains curves and compound-path holes, and hides the artwork nested inside locked masks. Folder filters receive their complete child input before the parent mask clips the result. Scene reference projection and playback-cache paths are still being aligned.

在 Basic Drawing 中编辑元件时，嵌套实例底图也会使用自身的组合遮罩计划；清除底图或切换编辑元件后会清除对应绑定，避免把旧遮罩用于新场景。宿主图层的原生遮罩仍在宿主绘制边界应用。

While editing a symbol in Basic Drawing, nested instance underlays also use their own composition mask plans. Clearing the underlay or switching the edited symbol clears that binding, preventing old masks from being applied to another scene. Native host-layer masks still apply at the host drawing boundary.

参考投影绘制也已接入组合遮罩计划。正交投影保留曲线和孔洞；穿越近裁剪面的图形及透视投影沿现有裁剪轮廓绘制。隔离滤镜/混合组沿现有 GDI 合成路径，在滤镜完成后的组边界应用遮罩；子层保留自身内遮罩，继承的父遮罩延后到父组。CPU 栅格播放预载和完整选择链路仍需进一步对齐。

Reference projection also uses composition mask plans. Orthographic projection retains curves and holes; geometry crossing the near plane and perspective views use the existing clipped contour representation. Isolated filter and blend groups use the existing GDI compositor, which applies masks at group boundaries after filtering. Children retain their own inner masks while inherited parent masks are deferred to the parent group. CPU raster playback preparation and the full selection pipeline still need further alignment.

播放组合帧绑定保留遮罩计划；播放预载和工作区缓存会区分不同计划。尚未实现组合遮罩的 CPU 栅格预载会交回已有矢量绘制路径，避免套用未遮罩的旧位图；这不表示 CPU 栅格预载已支持遮罩，也不构成该路径的性能验收。

Playback composition frames retain their mask plans, and playback preparation and workspace caches distinguish different plans. CPU raster preparation, which does not yet implement composition masks, leaves these frames to the existing vector renderer rather than reusing an unmasked bitmap. CPU raster mask support and its performance validation remain incomplete.

参考投影的对象点选使用同一组合遮罩覆盖：交集外、孔洞内及曲线轮廓外的内容不可点选，锁定遮罩的嵌套图形保持隐藏。框选和其它预览路径仍需进一步核对。

Object picking in reference projection uses the same composition mask coverage. Content outside intersections or curved boundaries, content inside holes, and hidden artwork within locked masks cannot be picked. Marquee selection and other preview paths still require further verification.

从 Vault 拖入元件时，预览会保留元件的嵌套遮罩，并随拖动位置更新。普通二维和参考投影沿各自的遮罩绘制路径显示预览；取消拖入、普通预览重绑或切换场景会清除旧绑定。

Symbol previews dragged from the Vault retain nested masks as their position changes. Both ordinary 2D and reference projection use their mask rendering paths. Canceling the drag, binding an ordinary preview, or switching scenes clears the previous composition binding.

普通二维组合遮罩中的未畸变文字使用与文字绘制相同的字形轮廓，保留字形内孔；空白文字产生空覆盖。文字畸变和位图遮罩仍需继续核对；SVG 支持范围见下文。

Undistorted text in ordinary 2D composition masks uses the same glyph contours as text drawing, including counters. Whitespace supplies empty coverage. Distorted text and bitmap masks still require further alignment; SVG support is limited as described below.

普通二维组合遮罩中的未畸变 SVG，若可精确转换且只含填色，会使用独立填色的矢量轮廓，保留孔洞、重叠并集及对象缩放／旋转。正交参考视图在整个轮廓位于近裁剪面前时也使用这些轮廓进行绘制和点选。含描边、无法精确转换、透视投影或穿越近裁剪面的 SVG 仍沿原有边界／投影轮廓路径；这些情况尚未对齐 Adobe 遮罩语义。

Undistorted SVG masks in ordinary 2D composition use independent vector fill contours when exact conversion succeeds and all parts are fills, preserving holes, overlapping unions, scaling and rotation. Orthographic reference drawing and picking also use these contours when the entire contour stays in front of the near plane. Strokes, content that cannot be converted exactly, perspective projection and near-plane crossings retain the existing boundary/projected-contour paths. These cases remain incomplete for Adobe mask parity.

普通二维元件点选也使用组合遮罩计划：孔洞或裁剪范围外的内容不会命中，命中后仍选择原始根实例；锁定遮罩的图形不会作为可见内容命中。框选仍沿既有选择裁剪流程，尚未全面接入嵌套遮罩计划。

Ordinary 2D instance picking also uses the composition mask plan: holes and clipped content do not hit, and visible hits retain root-instance ownership. Locked mask artwork does not hit as visible content. Marquee selection retains its existing clipping route and has not yet fully adopted nested composition mask plans.

Scene Building 洋葱皮会保留每个相邻曝光的组合遮罩，合并前后帧时分别重映射遮罩层索引，并保留锁定状态；同一图层的同一保持曝光只预览一次。Basic Drawing 会按相邻曝光一起组合本地图形、嵌套实例和遮罩依赖；锁定遮罩及其嵌套图形用于计算覆盖，普通锁定内容仍不参与预览。遮罩使用相邻帧自身的曝光，空白或已结束的遮罩轨不会沿用当前帧的覆盖。关闭洋葱皮或切换场景会清除对应遮罩绑定。

Scene Building onion skin retains each neighbouring exposure's composition masks, remaps mask layers separately when combining frames, and preserves locked state. Each held exposure appears once per layer. Basic Drawing composes local artwork, nested instances and mask dependencies together for each neighbouring exposure. Locked masks and their nested artwork supply coverage; ordinary locked content remains excluded. Masks use the neighbouring frame's exposure: blank or ended mask tracks do not reuse the current frame's coverage. Disabling onion skin or switching scenes clears the mask binding.

### 图层颜色与 Outline

如果时间轴里的图层名显示不全，将鼠标停在名称上即可查看全名。 / Hover over a layer name in the timeline to see its full text.

图层颜色是编辑标识色，不是对象材质。双击彩色方块或使用 `Layer Color...` 打开颜色编辑器；调整实时预览，点击 OK 提交，取消或按 `Esc` 恢复原色，一次确认调色可用 `Ctrl+Z` 撤销。颜色会以低对比底色覆盖时间轴左侧的完整图层项，并同步显示在 Hierarchy 的完整图层行；帧格区域保持独立底色，便于辨认曝光和关键帧。图层色样本始终保留真实颜色，图层名称、层级引导、图标和焦点框会根据合成后的背景自动选择可读颜色。

单击彩色方块可切换 Outline：填色和原描边暂时隐藏，内容以约 1 px 的图层色轮廓显示。该状态只影响编辑器舞台，不改变材质或工程几何。

修改图层混合模式、轮廓、颜色或名称后，参考视图会显示更新后的状态。

在时间轴图层列表中选中图层后，舞台会自动用该图层颜色为当前帧的可见矢量对象和元件分别画矩形框。多个对象另有一个外围总框。绘制图层和场景图层都会高亮当前帧的本地绘制内容及元件实例。选中文件夹时会高亮其可见子层中的内容，编辑 Scene Mask 时会高亮遮罩内容。播放、镜头/导演工作区和 3D 参考视图下不显示。高亮用于初次选中图层时定位内容；使用选择或变换工具点击舞台空白可取消，活动图层仍保持选中。取消后，切帧、面板刷新或绘制不会重新开启同一图层的提示，切换选中图层后再次显示。高亮只是编辑提示，不会改变舞台选区、活动图层、材质或输出。

Selecting a layer in the timeline layer list shows a rectangle in the layer color around each visible vector object or symbol, with an additional outer rectangle for multiple objects. Drawing and scene layers highlight their local artwork and symbol instances. Selecting a folder highlights content on its visible descendant layers. Scene Mask editing highlights mask content. The outline is hidden during playback, in Shots & Directing, and in 3D reference views. The highlight initially helps locate the selected layer: clicking blank Stage space with a selection or transform tool dismisses it while keeping the layer active. Frame changes, panel refreshes and drawing do not restore a dismissed hint for the same layer; selecting a different layer shows its hint again. This is an editor hint only and does not change the stage selection, active layer, materials, or output.

### 图层混合模式

选择绘制图层或场景图层后，在右侧检查器顶部使用 `Layer > Blend Mode`。下拉菜单包含 29 种模式，包括 Multiply、Screen、Overlay、Difference、Hue、Color、Subtract、Divide、Dissolve、Isolated Group 和 Invert。

选中单个文本对象或编辑文本时，“属性 → 对象”页隐藏顶部的图层区段。仍可在“属性 → 文档”页调整当前图层的混合模式。

机制：

- 当前层与其下方可见内容进行混合，下层不会被移除。
- Folder 和场景图层作为隔离组整体混合。
- Mask 先裁切组内容，再参与混合。
- 非 `Normal` 帧使用精确软件合成；全部恢复为 `Normal` 后使用 Direct2D 硬件路径。
- 混合模式会随保存、复制、Vault、嵌套组合和重启保留。

## 9. 时间轴与关键帧

时间轴的帧格点选、框选和播放头拖动使用黑箭头光标，即使舞台当前使用白箭头或其他工具。移动帧选区、图层排序和图层组排序时显示带四向箭头标记的黑箭头，缩放手柄显示对应方向的光标。

Frame selection, marquee selection and playhead scrubbing use the black arrow regardless of the active Stage tool. Moving selected frames or reordering layers and layer groups uses the black arrow with a four-way move indicator. Resize handles display directional cursors.

框选多个帧格后，在选区内任意一格右键会保留完整选区。“插入帧”按各轨道选中的帧格批量插入。在选区外的帧格右键会选中该格。

After marquee-selecting multiple frame cells, right-click any selected cell to keep the full selection. Insert Frames applies to the selected cells on each track. Right-clicking a frame cell outside the selection selects that cell.

左键点击舞台空白、时间轴标尺或轨道下方的空白可取消帧选区和舞台选取。时间轴中超出当前曝光长度的帧格仍可选中，用于插帧。

- **转换成关键帧**在所选曝光内的原帧建立关键帧，保留该处的内容或空白。已有关键帧保持原样。
- **转换成空白关键帧**在所选曝光内的原帧置入空白关键帧，空白保持到下一关键帧。
- **清除帧**清空选中区间，保留时长、后续帧号与选区外的曝光。选区边界穿过补间时，此命令不可用。
- **清除关键帧**移除选中的关键帧，继承前一段曝光。首帧清除后保留空白关键帧。

这四项右键命令可作用于多轨选区，每次操作可一步撤销。

Click empty Stage space, the timeline ruler, or the empty area below the tracks to clear the frame and Stage selections. Cells beyond the current exposure remain selectable as insertion targets.

- **Convert to Keyframes** creates keys at the selected exposure cells, preserving their content or blank state and leaving existing keys intact.
- **Convert to Blank Keyframes** places blank keys at the selected exposure cells. Each blank exposure holds until the next key.
- **Clear Frames** blanks the selected ranges while preserving duration, later frame numbers, and exposure outside the selection. The command is unavailable if a selection boundary cuts through a tween.
- **Clear Keyframes** removes selected keys and extends the preceding exposure. Clearing the first key leaves a blank key at the first frame.

Each context-menu command can act on a multi-track selection and can be undone in one step.

在已有曝光范围之后选中远处帧格并插入普通帧（`F5` 或右键“插入帧”），会把该轨道最后一段曝光连续延长至目标帧，保留原有关键帧与内容／空白状态，不会额外创建关键帧。曝光显示与横向滚动范围按真实轨道帧长更新，不受自定义播放结束帧截断；自定义播放范围保持原有设置，默认跟随时间轴末尾的播放范围继续随帧长更新。

Select a distant cell after an existing exposure and insert ordinary frames (`F5` or Insert Frames in the context menu) to extend the track's final held exposure through the target frame without adding a keyframe or changing its content/blank state. Exposure rendering and horizontal scrolling follow the actual track duration, independently of a custom playback end. Custom playback ranges remain unchanged, while a range already following the timeline end continues to grow with it.

帧格线与曝光范围边界按每行的实际底色配色，适用于深色、浅色、炭灰及自定义配色。普通网格线使用比行底色更深的柔和辅助色，不使用提亮的白线，每五帧的主刻度稍深；曝光色带旁只显示短刻度，避免网格抢过帧长轮廓。保持曝光使用清晰、连续的上下边线和起止端线表示帧长；空白曝光也保留边界，隐藏图层仍显示帧格与曝光轮廓。关键帧继续以实心／空心标记区分内容与空白。系统高对比度模式继续使用系统颜色。

Frame grid lines and exposure outlines adapt to each row's actual background in dark, light, charcoal, and custom palettes. Ordinary grid lines use subtle shades darker than the row background rather than brightened white lines, with slightly darker marks every five frames and short ticks beside exposure bands so the grid does not compete with duration outlines. Clear, continuous top/bottom edges and end caps show held-frame duration, including blank exposures; hidden layers retain frame grids and exposure outlines. Filled/hollow keyframe markers still distinguish content from blank frames. System high-contrast mode retains system colors.

时间轴面板左上角使用左侧双圆环与分段竖线、右侧两组长短圆角横线组成的时间轴图标标识，悬停显示 `Timeline / 时间轴` 提示；图标颜色随界面主题调整，浅色主题使用柔和灰色，高对比度模式使用系统颜色。图标与添加图层、独显、全部按钮紧邻排列并垂直居中，按钮仅在悬停时显示高亮底色；拖动图层列宽不会移动这组控件。相机轨道模式继续显示 `Cameras / 相机` 标题。

时间轴顶部与图层栏分界处的拖动手柄采用短三点提示，替代长线和密集刻度；原有高度与列宽拖动区域保留。固定表头的“图层”文字采用浅灰辅助色，随主题变化。图层显示／隐藏、锁定和轮廓按钮位于图层名称右侧，对应的表头按钮可批量操作。隐藏或锁定图层的名称弱化，当前行显示短图层色标。时间轴左侧图层区默认宽度为 360 像素，拖动图层区右边的分隔线可继续调整列宽；窄窗口会限制图层区宽度，为帧格保留空间。

在“全部”标签中，当前图层的轨道背景和选中图层的名称栏保持高亮，并以短色标辅助区分。图层色块显示实际图层颜色。创建图层的短暂反馈沿用界面强调色，不再闪现大面积高饱和绿色；图层颜色不会改变作品材质。

时间轴网格上方同时显示秒数和帧号。秒刻度根据工程的播放 FPS 换算，并随帧宽和横向滚动调整。两行标尺采用相同高度，播放头手柄和当前帧标签位于秒数行，竖线贯穿秒数、帧号和网格。工具栏的播放／暂停键位于范围输入右侧，循环键与播放设置同步。新建或打开工程时，循环均为关闭。首次开启时，如果尚未设置局部循环范围，会从播放头起选取连续四帧。靠近末帧时范围向前补齐，不足四帧的时间轴使用全部可用帧。关闭循环后，播放和首尾跳转使用当前时间轴的完整范围。重新开启循环会沿用已设置的循环范围。

The timeline ruler shows elapsed seconds above the frame numbers using the project playback FPS. The toolbar plays or pauses the animation and toggles looping. Looping starts off whenever you create or open a project. If no shorter range is configured, first enabling it selects four consecutive frames starting at the playhead. Near the end, the range shifts back to fit. Timelines shorter than four frames use all available frames. With looping off, playback and the first/last frame shortcuts use the full timeline. Turning looping back on restores the configured loop range.

时间轴的核心概念：

- 播放头：竖线表示当前帧，颜色跟随个性化中的强调色，顶部手柄与旁边的小标签使用同一强调色，标签文字自动选择可读的深色或浅色；高对比度模式下改用系统高亮色。播放头标记当前帧，暖色帧格表示实际的帧选区。点击图层名称会清除原有帧选区。在帧网格中使用 `Ctrl`、`Shift` 仍可追加或扩展跨层帧选区。拖动帧选区越过网格左右或上下边缘时，时间轴会持续滚动，便于跨越多屏帧或大量图层；指针离边缘越远，滚动越快。拖动选区边缘的缩放手柄时按整帧对齐，指针移动一格即增减一帧。
- 实心关键帧：该 Cel 有内容。
- 厚边空心关键帧：该 Cel 为空；外形与实心关键帧一致，均在帧格中居中。
- 普通内容轨道的空白曝光仅保留浅淡底带与厚边空心标记，不叠加白色底线或段尾短线。
- 曝光：从一个关键帧保持到下一个关键帧之前的区间。
- Cel：某个绘制图层在某个关键帧拥有的独立内容。

移动已有关键帧时，原位置移除该关键帧，由前一个未移动的关键帧继续曝光，不会逐格补成空白关键帧。例如五个连续关键帧中，将后三个向右移开，中间间隔保持第二个关键帧的内容。首帧仍保留必要的空白关键帧；移动普通保持帧单元和缩放选区沿用原有行为，整次拖动只需撤销一次。

Blank keyframes use the same centered silhouette as populated keys, with a thick outline and an open center. Moving existing keys removes their original keys and lets the preceding unmoved key hold through the gap instead of inserting blank keys in every vacated cell. For example, moving the last three of five consecutive keys to the right extends the second key through the gap. Frame zero retains its required blank key. Moving held frame cells and scaling keep their existing behavior; the drag remains one undo step.

Blank exposures on ordinary content tracks use only the faint band and thick outlined key marker, without an additional white baseline or end cap.

图层名称可上下拖动以调整叠放顺序，拖到图层列表上下边缘时视窗会自动滚动；上方图层覆盖下方图层。编辑元件时，本地绘制和嵌套元件共同遵循所属图层的顺序；同一图层中元件显示在本地绘制之上，点击及双击也优先命中可见的上层元件。该规则在元件编辑和场景组合中保持一致。

使用时间轴“添加图层”时，新图层插入当前图层上方并自动选中，保留当前图层所属分组；文件夹内的新图层保持同级，选中被遮罩图层时插在遮罩组上方，不拆开遮罩关系。添加操作仍可一次撤销。新建文档保持当前工作区：场景与动画继续显示场景时间轴和“镜头”分组，选择普通图层不会误切到元件编辑上下文或丢失对应工具。

Adding a timeline layer inserts and selects it above the current layer in the same tab group. New layers inside folders remain siblings; masked layers stay together, with the new layer above their mask block. The addition remains a single undo step. New documents retain the current workspace: Scene & Animation keeps its scene timeline and Shots group, and selecting a normal layer does not switch to a symbol-editing context or lose its tools.

When dragging a layer name to reorder it, the rows stay in place and the insertion line shows where the layer will land. Release the mouse to apply the reorder. Dragging past the top or bottom edge of the layer list scrolls the view. Upper layers cover lower layers. Local drawing and nested symbols follow their host layers in both symbol editing and scene composition. Within one layer, symbols appear above local drawing, and clicks or double-clicks target the visible symbol first.

场景与动画以场景图层中是否存在元件实例来判定关键帧内容。空场景图层始终显示空心关键帧，包括旧工程中残留了有内容曝光标记的情况；实例仅被隐藏时仍属于图层内容。

机制：复制关键帧后，新 Cel 与旧 Cel 相互独立。修改后面的 Cel 不会反向修改前面的关键帧。

在帧网格中选中一个或多个帧格后，舞台会自动全选这些帧格实际曝光的可编辑内容。多选时会合并各 Cel 的对象或元件实例，同一保持曝光只计入一次；空白曝光、隐藏或锁定的绘图内容以及不可见实例不会进入选区。所选帧格没有可选内容时，舞台选区会清空。跨帧内容会保留在同一选择集合中，舞台只在当前播放头帧显示其中当前活动内容的选中轮廓。自动检查器在选择场景实例或补间时保留对应的实例参数／补间曲线面板，不会误切换为无选择的文档信息页。

包含大量图层的工程在播放时，时间轴只重绘顶部播放时间、相关标尺列、播放头和当前可见帧格，帧摘要在底部状态栏更新。播放头到达可见范围边缘后，视窗会按区段向前跟随，而不会在之后的每一帧滚动并重绘整个时间轴面板。播放调度同时只保留一个等待或执行中的界面更新；繁忙帧不会继续向消息队列堆叠刷新请求，绘制和输入仍可获得处理机会。

拖动时间轴上沿分隔条或改变窗口尺寸时，时间轴文字与帧格按刷新区域重绘。时间轴尺寸变化时更新可见轨道和滚动范围，保留帧选区、曝光及播放状态。

上下拖动舞台和时间轴之间的分隔条可实时调整底部面板。向上拖时，时间轴增高，画布围绕当前视野中心等比缩小。向下拖时，画布按比例放大。在缩放范围内，上下可见的画面范围保持不变，图稿尺寸和位置不变。快速连续拖动时，画布按最新位置刷新，矢量图形和图层高亮随视图一起重绘。拖动过程中图形保持原有宽高比，松手后画面与松手前一致。按 `Esc` 可同时恢复拖动前的高度和倍率。

拖动时，时间轴底边固定，边框、表头、图层和帧格一起移动。时间轴四周和右侧检查器面板之间的间距固定为 3 个屏幕像素。按 `F2` 收起或重新打开时间轴，重新打开时使用上次确认的高度，空间不足时按当前窗口尺寸调整。

时间轴只占舞台下方的中间一列，左右两端分别止于右侧检查器和窗口边缘，调整检查器宽度、折叠面板或缩放窗口时同宽适配。舞台保持整块画布，不再额外包一层卡片；时间轴与右侧检查器采用内缩卡片，四周只留一条很窄的接缝，卡片按圆角绘制并带一道淡描边，内容缩进到描边以内，四角始终露出工作台底色而不会被方形子控件盖住。检查器主体与右侧分类条拆成两张独立卡片，中间同样只留一条细缝。素材库从舞台左侧展开，避开绘图工具栏，时间轴的可用宽度保持不变。

Drag the top edge of the timeline up to zoom the canvas out or down to zoom in. The view scales evenly around its current center, keeping the same vertical area in view until you reach a zoom limit. During fast drags, the canvas redraws vector artwork and layer highlights together at the latest divider position. Shapes keep their proportions throughout the drag and stay in place when you release the divider. Press `Esc` to restore the previous height and zoom. The bottom edge stays fixed. The horizontal toolbar follows the top edge without rearranging its buttons.

The timeline occupies only the column under the Stage: its right edge stops at the inspector and follows that panel or the window width. The Stage stays a single full-bleed canvas without a surrounding card; only the timeline and the right inspector use the inset card treatment, with a very narrow seam around each panel, a rounded surface and a faint outline, and content inset inside the outline so the corners keep showing the workbench background. The inspector body and its category rail are two separate cards with the same thin seam between them. Vault opens from the left edge of the Stage, leaving the drawing toolbar and the full timeline accessible.

选中的帧格使用暖色半透明高亮，配合持续缓慢的呼吸效果和流动虚线边框；清空帧选区后，播放头继续标记当前帧。播放头的竖线与光晕也随呼吸同步呈现柔和亮度变化，关键帧标记、曝光条和补间类型仍可辨认。动画只重绘可见帧区，隐藏或禁用时间轴后停止；系统关闭界面动画或启用高对比时保留静态高亮。播放头帧号标签与拖动标签遵循局部重绘裁剪；跳帧时同时刷新旧、新帧号标签的完整范围，避免多位数帧号留下残影。

常用操作：

| 操作 | 结果 |
| --- | --- |
| `Enter` | 播放/暂停 |
| `,` / `.` | 上一帧/下一帧 |
| `Shift+,` / `Shift+.` | 播放范围首帧/末帧 |
| `F5` | 延长当前曝光，后续帧右移（播放头保持原帧不动） |
| `Shift+F5` | 删除当前帧，后续帧左移 |
| `F6` | 插入关键帧并复制当前保持内容（按住时合并为一条撤销记录） |
| `Shift+F6` | 清除关键帧，重新继承前一曝光 |
| `F7` | 插入空白关键帧（按住时合并为一条撤销记录） |
| `Ctrl+C` / `Ctrl+V` | 时间轴聚焦时复制/粘贴 Cel；从系统剪贴板粘贴图片或 Adobe Animate 舞台选区时，放在当前视图中心 |
| `Reverse Frames` | 将选中时间范围内的帧按时间倒序排列 |

在时间轴末帧执行 `F6` 时，如果末帧仍是保持曝光，会直接在末帧创建关键帧而不延长时间轴；如果末帧本身已经是关键帧，则先延长一帧，再在下一帧创建关键帧。

按住 `F5`、`Shift+F5`、`F6` 或 `F7` 连续插帧/删帧/插关键帧时，键盘重复只推进帧模型：每次重复仍会插入或删除一帧、或插入一个关键帧，但整段按住过程合并为一条撤销记录，时间轴、镜头检查器和属性面板的结构刷新在松开按键后统一执行一次，避免长按时的面板卡顿。单次点按的行为不变，仍是立即刷新并产生一条撤销记录。

`F5` 插入帧时播放头保持不动，与 Adobe Animate 的插入帧行为一致：命令只改变播放头所在位置的曝光并右移后续帧，不会把播放头带到新的曝光末尾。插入点之前的帧没有变化，因此播放头下的内容也不变；在播放头位置或其后插入时，播放头仍停在原来的帧号。需要移动到别处时请继续使用 `,` / `.` 或直接点击帧格。

在帧网格拖动可框选多个图层和帧；`Shift` 扩展矩形选择，`Ctrl` 追加或取消。右键帧网格可执行复制、粘贴、插入/删除帧和关键帧命令。

框选拖动期间，选框和时间轴游标实时更新；舞台内容与检查器在松开鼠标后统一同步到最终选区和帧，避免逐格重建复杂场景造成卡顿。同一帧格内移动不会重复计算选区；鼠标移出控件后松开仍会采用边界内的最终位置。
选中至少两个时间帧后右键选择 `Reverse Frames`，会按每条轨道的选中范围翻转帧顺序，并同步处理空白帧、绘制 Cel、场景实例状态、灯光和遮罩内容；一次 `Ctrl+Z` 可撤销整个操作。
框选后，选区四周会显示变换框。从已选帧格上拖动可整体平移。点按不连续选区中间的空格或紧邻选区的普通帧格，会从该格开始新选择。要调整大小，请拖动左右手柄水平拉伸，或拖动四角手柄同时调整两个方向。松开鼠标的位置决定最终落点。移动和拉伸后，每段连续的保持曝光只在目标位置的第一格建立关键帧，其余帧延续该曝光。超出时间轴或图层边界会自动夹取。移动和缩放覆盖目标格，不推动后续帧。变换同步处理绘制 Cel、实例状态、灯光和遮罩内容。跨图层时实例状态按实例 ID、元件 ID 和图层内顺序映射，目标帧中未匹配的旧状态会被覆盖清除。不兼容的轨道类型不会执行。一次拖拽产生一条撤销记录，按 `Escape` 可取消预览。

Drag a selected cell to move the selection. A gap between selected cells or an adjacent cell starts a new selection. Drag a side handle to scale horizontally or a corner handle to scale both dimensions. The release position determines the destination. Each continuous held exposure starts with one keyframe at its destination and holds through the remaining cells in that exposure. Destinations are clamped to the timeline and track bounds. Move and scale overwrite destination cells without shifting later frames. The operation carries drawing Cels, instance states, lights and masks. Across layers, instance states map by instance ID, drawing-object ID and order within the layer. Unmatched destination states are cleared. Incompatible track types are rejected. One drag creates one undo entry. Press `Escape` to cancel the preview.

### 镜头与导演

相机帧的复制、粘贴、反转及帧选区拖动同时处理取景参数与空白曝光，支持撤销和重做；相机帧仅在相机轨道之间转移。 Camera frame copy, paste, reverse and selection transforms carry framing and blank exposures, support Undo/Redo and transfer only between camera tracks.

相机已并入“场景与动画”：进入后默认显示时间轴“全部”，点击“镜头”可集中编辑相机；选中相机显示右侧面板，选回普通图层恢复原检查器。镜头轨道在“全部”中始终置顶，且不能与普通图层互换分组。旧工程打开时补齐镜头分组，原有相机和关键帧保留。

Cameras are integrated into Scene & Animation. The timeline opens on All; choose Shots for camera-only rows. Selecting a camera opens its inspector; selecting a regular layer restores the scene inspector. Camera rows stay above regular layers in All, independently of tab-group ordering. Camera and regular-layer groups cannot exchange tracks. Existing projects retain cameras and keys and gain the built-in Shots group. Ctrl+3 opens this group.

在“镜头”或“全部”中，右键相机轨道名称，选择“删除图层”即可删除相机及其动画；支持多选删除，一次 `Ctrl+Z` 可撤销。最后一台相机也可以删除，不会删除场景物体；固定“镜头”分组仍然保留。普通场景图层仍须至少保留一层。

In Shots or All, right-click a camera row name and choose Delete Layer to remove the camera and its animation. Multi-selection deletion is supported and one Ctrl+Z restores the operation. The last camera can be removed without deleting scene objects; the built-in Shots group remains. At least one regular scene layer must still remain.

#### 默认 2D 与实验性 3D

2D 相机的旋转输入不显示 Z 轴标记，仅保留画面旋转角度；开启实验性 3D 后恢复轴标记。

The 2D camera rotation input shows only the picture rotation angle, without a Z-axis badge. Experimental 3D restores the axis badge.

默认 2D 相机面板隐藏描述、相机类型、投影模式、焦距、正交尺寸、位置 Z 和旋转 X/Y。基础参数包括名称、画面比例、二维位置、画面旋转和“缩放”；相机列表不再显示透视／正交术语。打开“高级相机参数”可调整投影模式、位置 Z，以及当前投影对应的焦距或正交尺寸，无需启用实验性 3D；旋转 X/Y 仍不可编辑。缩放百分比越大，取景越近，并与镜头参数同步。新建、定位、排序、删除、重置及简化相机样式入口保留。仅打开高级参数不会改变工程；“缩放”按原投影调整焦距或正交尺寸，不转换旧工程。启用实验性 3D 后恢复完整参数。

The 2D camera inspector keeps basic framing controls visible. Enable **Advanced camera settings** to edit projection, position Z and the applicable focal length or orthographic size without enabling experimental 3D. X/Y rotation stays locked; zoom and lens values stay synchronized. Expanding the settings alone does not change project data.

在舞台、时间轴或相机列表中按 `Enter` 播放／停止时间轴，相机的位置、旋转、缩放及已建立的补间随播放头正常求值，观察窗同步更新。关闭循环时，播放从当前帧继续，到时间轴末帧停止。已在末帧时，再次播放会从第 0 帧开始。名称、数值和下拉框编辑期间，回车仍用于控件自身操作，不抢占输入。

**文档 → 播放设置** 默认折叠，点击标题可展开或收起；折叠仅隐藏参数，不影响已配置的播放行为。适配模式沿用上方混合模式的左标签／右半栏下拉框布局。展开后提供“保持当前视图”（默认）、“适应播放区域”、“填满播放区域”和“自定义播放比例”。缩放为 10–400%，适应／填满时相对适配后的大小缩放，自定义时以源像素的 100% 为基准；边距为 0–160 逻辑像素，随 DPI 缩放。“停止后恢复视图”默认开启，恢复播放前的编辑视角。参数以本机偏好自动保存，修改后下次回车立即使用，回车播放中修改也会即时刷新。普通 2D 绘图按画布（未设置时按舞台）居中；支持的正面 2D 相机按相机取景适配，始终保持长宽比；填满可能裁掉边缘。3D／侧面参考视图保留原导航方式。这里调整的是编辑器内播放区域，不改变操作系统窗口大小、工程画布尺寸或相机关键帧，也不改动其他播放入口、FPS、播放范围或循环。

**Document → Playback settings** is collapsed by default. Click its disclosure header to show or hide the controls without changing their saved values or playback behavior. The fit-mode row matches the layer blend-mode layout, with its label on the left and a half-width selector on the right. It offers Keep current (default), Fit, Fill and Custom scale. Scale is 10–400%; Fit/Fill multiply the fitted size, while Custom uses source pixels at 100%. Margins are 0–160 logical pixels and follow DPI. Restore view after playback is enabled by default. Preferences are saved locally and changes apply immediately, including during Enter playback. Standard 2D drawing fits its canvas/stage; supported front-facing 2D cameras fit their camera frame without distortion. Fill can crop edges. 3D and side reference views retain existing navigation. These settings affect the editor's playback viewport, not the OS window, document dimensions, camera keys or other playback commands.

Press `Enter` from the Stage, timeline or camera list to play/stop the timeline. Camera position, rotation, zoom and existing tweens are evaluated at the playhead, and the monitor follows playback. Playback respects the existing FPS, range and loop setting; with looping off it stops at the end, and starting again from the end restarts at the range start. Editors retain their own Enter behavior.

### 镜头微动 / Camera micro motion

2D 镜头预览和导出中的方块贴图随镜头平移、旋转和视差一起采样，保留最近邻像素边缘。镜头移动时，各块贴图采用连续坐标，避免各自吸附到整数像素引起的额外跳动。

在方块场景的 2D 正视图中，观察相机、相机视图和监视器可通过 Direct2D 合成只含色彩变换的元件组。3D 相机的监视器也可用该路径生成正视图取景所需的底图。拖动或播放到同一曝光内的其他帧时，时间轴先更新播放头，监视器可复用相同取景的画面并更新帧号。

In the 2D front view of a block scene, Observe Camera, Camera View and the monitor can composite symbol groups with color transforms in Direct2D. The 3D camera monitor can also use this path for its front-view source image. While scrubbing or playing within a held exposure, the timeline can update the playhead before the Stage paints, and the monitor can reuse an identical camera image while updating its frame number.

Block textures in 2D shot previews and exports use continuous coordinates for camera translation, rotation, and parallax. Nearest-neighbor sampling retains sharp texel edges and avoids the extra jitter from snapping each block independently.

播放 2D 相机时，符合批绘制条件的平面方块地形会按区块绘制。对于在关键帧之间保持内容的场景，播放会预先准备即将切换的图层内容，并在切换后复用像素一致的区块。开启或关闭视差均可使用这条路径，图层顺序和染色按当前帧显示。

During 2D camera playback, eligible flat block terrain is drawn in chunks. For scenes whose artwork holds between keyframes, playback prepares upcoming artwork changes and reuses chunks with identical pixels across the transition. This works with parallax enabled or disabled, and preserves the current frame's layer order and tint.

在「全部」组拖动播放头查看方块场景时，舞台在同一曝光内复用地形区块和已合成的元件。拖到空白 Cel 或其他关键帧时，舞台按目标帧更新内容。

When scrubbing a block scene in the All group, the Stage reuses terrain chunks and composed symbols within the same exposure. Crossing a blank Cel or another keyframe updates the artwork to the destination frame.

播放时间轴时，相机小窗会在每次取景完成后立即刷新。在「观察相机」模式下，方块和图稿混合的图层在同一曝光内可复用舞台底图，取景框和小窗画面仍跟随镜头运动。

During timeline playback, the compact camera monitor refreshes as each capture finishes. In Observe Camera, the Stage can reuse the background for layers containing both blocks and artwork within a held exposure. The framing outline and monitor still follow the moving camera.

展开的 2D 相机监视器可使用舞台的 GPU 设备直接显示镜头画面。拖动播放头时，监视器按显示时钟更新，松手后舞台恢复绘制。需要软件合成或硬件不可用时，监视器使用位图预览。

The expanded 2D camera monitor can present directly on the Stage GPU device. While scrubbing, the monitor updates on the display clock, and the Stage resumes drawing when the playhead is released. The monitor uses bitmap previews when software compositing is required or hardware is unavailable.

在“场景与动画 → 镜头”中选中相机，展开右侧“镜头微动”并打开“启用”。首次启用尚未调整过的微动时，自动按该相机第 0 帧的取景尺寸、宽高比与场景画布比例生成“静止手持”参数：慢速不规则漂移配合轻微侧倾，近景相对明显、广角全景更克制，横竖画幅分别适配。默认速度为 `0.65`，旋转幅度约 `0.11–0.26°`。这是自然手持风格预设，不是按真实机身质量或传感器标定的物理模拟，也不模拟走路颠簸。

首次启用时自动生成参数；微动面板不再提供“恢复自然手持”按钮，后续直接调整各项参数。自动生成只发生一次，后续拖帧、变焦、重开工程或关闭再开启不重新计算、不覆盖手调参数。水平／垂直幅度仍分别表示最大偏移占相机当前取景宽／高的百分比（0–5%），旋转幅度为最大画面旋转角度（0–5°），速度可手调（0.01–20）。关闭开关时保留参数，旧工程和新相机默认关闭。

开启镜头微动时，用时间轴播放按钮开始或暂停播放，舞台仍使用当前选中的相机模式。按回车播放时，文档面板的“播放设置”默认保持当前视图。选择适应、填满或自定义比例时，在支持的 2D 相机视图中临时显示相机取景。播放中手动切换模式时，以手动选择为准。暂停时不继续抖动，只有播放或拖帧才改变取样时间。

微动叠加在浮动观察窗、“锁定相机／相机取景”预览，以及选择该相机导出的动画中。编辑用的相机框、位置和旋转值保持原构图，不把抖动写回关键帧或物体。微动根据场景时间按相机帧率采样，同一采样时间和种子产生相同的结果。每台相机独立保存一组微动参数，不新增、修改或烘焙任何帧，不受 Auto Key／保持曝光影响，也不参与相机补间；调整参数支持撤销，连续数值编辑合并为一次撤销，取消拖动恢复编辑前状态。关闭开关即恢复原始取景。

Select a camera under **Scene & Animation → Shots** and enable **Micro motion** in its inspector. The first enable of untouched settings fits a stationary-handheld preset to the camera's frame-zero dimensions, aspect ratio and scene canvas scale: gentle irregular drift and slight roll, relatively stronger for close framing and restrained for wide framing, with separate landscape/portrait adaptation. Speed defaults to `0.65` and roll to approximately `0.11–0.26°`. This is a handheld-style preset, not a calibrated physical camera simulation or a walking-bounce effect.

The inspector no longer offers a Handheld defaults reset button; edit the individual parameters directly. Defaults are initialized only once: seeking, zooming, reopening or toggling motion never refits them or overwrites manual settings. Horizontal/vertical amplitudes remain percentages of the current camera frame width/height (0–5%), roll is in degrees (0–5°), and speed remains editable (0.01–20). Disabling motion retains its parameters; older projects and new cameras default to disabled.

The timeline play button keeps the selected camera mode when starting or pausing playback with micro motion enabled. Enter playback follows **Document → Playback settings** and keeps the current view by default. Fit, Fill and Custom temporarily use Camera view for supported 2D cameras. Manual mode changes during playback take precedence. Only playback or seeking changes the micro motion sample time.

Motion is applied to the floating monitor, Locked/Camera workspace previews, and animations exported through the selected camera. Framing handles and authored position/rotation remain unchanged. The camera frame rate samples motion in scene time. The same sample time and seed reproduce the same motion. Each camera stores one independent set of motion parameters: edits never add, change or bake frames, ignore Auto Key/held exposures, and do not participate in camera tweens. Parameter edits support undo; a continuous numeric gesture creates one undo entry and cancellation restores its initial state. Disabling motion restores the original framing.

### 2D 相机视差 / 2D camera parallax

镜头微动折叠时，启用开关、开关标签及本区参数一同隐藏；展开后，即使效果关闭，参数仍显示但不可编辑。效果开关只控制效果及参数可编辑性，不控制折叠或下方其他分区的显示。

Collapsing Micro motion hides its enable switch, switch label and parameters together. Expanding shows the parameters even when the effect is off, with editing disabled. The enable switch controls the effect and parameter editability, not expansion or the visibility of sections below it.

展开「2D 视差」等相机分区时，若标题和开头的参数已经可见，检查器保留当前滚动位置。否则面板从当前位置平滑滚动，只移动到能看到开头参数的位置。靠近底部收起分区时，如果内容缩短导致当前位置超出滚动范围，面板会平滑回到新的底部。手动滚动可中断自动定位。若 Windows 关闭动画，面板直接定位。相机下拉框关闭时，滚轮只滚动面板。选择预览模式后，焦点留在下拉框内。

When you expand a camera section such as **2D Parallax**, the inspector keeps its scroll position if the heading and first settings are visible. Otherwise it scrolls smoothly just far enough to reveal the start of the section. If collapsing a section near the bottom shortens the scroll range past the current position, the inspector scrolls smoothly back to the new bottom. Manual scrolling interrupts automatic positioning. With Windows animations disabled, the inspector moves directly to the required position. The wheel scrolls the panel over a closed camera selector. Choosing a preview mode keeps keyboard focus in the selector.

点击相机数值框或其调值箭头时，面板停在当前位置。使用 Tab 切换到可见范围外的字段时，面板会滚动到该字段。

Clicking a camera numeric field or its step arrows keeps the inspector at its current position. When Tab moves focus to a field outside the viewport, the inspector scrolls to show it.

相机面板的「镜头设置」「变换」「显示与预览」「镜头微动」「2D 视差」及「视差响应」沿用文本面板的折叠标题样式。箭头在左，浅色标题在箭头后缩进。点击标题或箭头可独立展开或收起相应分区。「镜头微动」「2D 视差」及「视差响应」默认收起，效果启用开关位于展开后的独立参数行。切换相机或刷新参数时保留各分区的折叠状态。

Lens settings, Transform, Display & preview, Micro motion, 2D parallax and Parallax response use the Text panel’s disclosure style, with a left-side arrow and an inset heading. Both panels give their section headings more emphasis than field labels and less than input values. Click the title or arrow to toggle each section independently. Micro motion, 2D parallax and Parallax response start collapsed. Effect switches occupy their own property rows, and expansion state survives camera changes and parameter refreshes.

相机检查器在窄栏中将新建、定位与重置操作显示为图标，新建按钮的文字宽度随语言适配。参数采用左侧 48% 标签、右侧 52% 输入列；位置轴纵向排列，旋转与缩放各占一行，避免数值与单位拥挤。镜头微动与 2D 视差使用同款启用开关，各自独占参数行，分区间距保持紧凑。高级相机参数直接并入现有分区：投影及对应的焦距／正交尺寸归入「镜头设置」，位置 Z 归入「变换」，不再提供额外的高级相机设置开关。切换 2D／3D 时按实际轴组高度重新排布，滚动区宽度变化后同步更新布局。相机列表为空时显示空态而非空列表底板。

In narrow Camera inspectors, New camera, Locate and Reset use icon buttons, with the creation button's text width adapting to the language. Properties use a 48% label / 52% input split. Position axes stack vertically, while rotation and zoom occupy separate rows to keep values and units readable. Micro motion and 2D parallax use matching enable switches, each in its own property row, with compact section spacing. Advanced camera parameters now belong to the existing sections: projection and its focal-length/orthographic-size fields appear under Lens settings, and position Z under Transform, without an extra Advanced camera settings switch. 2D/3D transitions use the actual axis-group height, and scrolling-content width changes refresh the layout. An empty camera list shows its empty state instead of a blank list surface.

2D 视差按 DPI 排布，不再叠加字体自动缩放；展开或调整宽度后重绘控件，避免复选框文字与旧数值残影重叠。

2D parallax uses DPI-based layout without additional font autoscaling. Expanding or resizing the section repaints its controls, keeping checkbox labels clear of stale numeric text.

右侧文档、颜色、相机及场景页的顶部标题统一为常规字重、次级文字色与细分隔线；颜色页使用静态图标标题，编辑区常驻；颜色通道与和谐色仍可独立折叠。标题保持现有深灰面板风格，不使用大号粗体或强调色底板。

Document, Color, Camera and Scene inspector page headers share regular-weight typography, secondary text and a thin divider. The Color page uses a static icon title and a permanently visible editor; Color channels and Harmony still collapse independently. Headers retain the existing dark-panel styling without oversized bold type or accent-filled banners.

在相机检查器底部展开分区时，面板会按需滚动以显示开头的参数。收起“视差响应”时，图层深度列表随即上移。

When you expand a section near the bottom of the Camera inspector, the panel scrolls as needed to reveal the first rows. Collapsing Parallax response moves the layer depth list up. Collapsible sections in inspector panels, camera and lighting panels, and settings dialogs transition by height when opened or closed: rows reveal or hide in order and the content below slides instead of jumping.

颜色页重新挂载后立即按当前宿主宽度布局，纯色与渐变切换不应保留旧的窄栏宽度。顶部图标、标题与分隔线按标题容器的实际缩放比例定位，避免分隔线落到容器外被裁掉。

The Color page lays out against its current host width immediately after mounting, so switching between solid and gradient modes does not retain a stale narrow width. Its icon, title and divider use the header container's actual layout scale to keep the divider inside its bounds.

相机检查器的 **2D 视差** 默认折叠，效果默认关闭。点击标题或左侧箭头可展开；收起时启用开关、参数、图层列表与深度图一同隐藏，不关闭效果或清空参数，也不影响其他分区。展开后的显示不受效果开关状态影响，视差响应保留自己的折叠状态。标题下方独立参数行用于启用效果，关闭也不丢失参数。可直接调整视差强度（0–200%）、相机 Z、参考平面 Z 和「保持大小」，并编辑图层深度列表与深度图；默认折叠的视差响应提供水平／垂直响应（0–200%）及「推拉产生深度缩放」。只对 2D 相机生效，不需要开启实验性 3D。

图层列表逐层控制是否参与及深度 Z，负向为近、正向为远。图层行随整个相机面板统一滚动，不再使用独立滚动区；鼠标停在深度数值框上滚轮也只滚动面板，不修改深度。数值仍可通过键盘、上下箭头或拖动调整。 Layer rows scroll with the camera inspector without a nested scroll area. The wheel over a depth field scrolls the inspector; use typing, arrow buttons or scrubbing to edit depth.深度图显示相机、视锥和带图层颜色的深度线：上下拖动线调整图层前后，拖动相机点调整推进／拉远；选中后也可用前后按钮或上下方向键调整。`Shift` 精调，`Esc`、失去鼠标捕获或中断手势取消；一次拖动只生成一次撤销。相机与图层间保留近面安全距离，播放时也限制投影比例，防止穿越后反转。深度改变不重排图层，不改写实例缩放；遮罩与其内容保持共同响应，重叠遮罩组采用首个内容对象所在图层的响应。

深度图在选定 2D 相机时确定显示范围。编辑期间和松手后沿用同一刻度。超出显示范围的标记停在图表边缘，数值框显示实际深度。

拖动图层深度线时，深度图和对应数值随鼠标更新。舞台和观察窗预览合并连续移动产生的刷新请求，松手后显示最终深度。

拖动 Minecraft 场景的图层深度时，符合条件的平面贴图可在相机视图和观察窗中直接用 Direct2D 绘制，支持色调与「排除」混合。

While dragging a layer's depth in a Minecraft scene, Camera View and the monitor can draw eligible flat bitmaps directly with Direct2D, including tint and Exclusion blending.

每段 2D 视差从启用效果的相机关键帧取构图基准。开关视差时保留该关键帧的相机位置和镜头参数。开启「保持大小」时，调整图层深度会保留基准帧的构图。关闭「保持大小」后，图层围绕基准相机位置呈现近大远小。后续相机相对移动产生近快远慢的视差。开启推拉深度缩放后，相机 Z 推拉会围绕基准位置产生额外缩放。舞台、观察窗和动画导出都按时间轴上的启用区段取基准。图层深度或参与状态改变后，观察窗同步刷新。启用视差期间，编辑相机 Z 或参与视差的图层深度时应用近面限制。

「保持大小」采用与「启用」相同的开关控件，标签与开关分别对齐参数左右分栏。它保护调整图层深度时的起始构图，不是锁定整段动画的尺寸；开启「推拉产生深度缩放」后，后续相机 Z 推拉仍可产生缩放。

本场景的图层深度与参与开关由所有相机共用，视差强度及响应仍属于各自相机。深度图中的重叠线可重复点击轮换选择，也可用左右方向键选层，长名称悬停查看完整内容。近面安全距离常驻显示，触及限制时提示实际限制值和原因。相机的“重置相机变换”仅重置位置、旋转，保留镜头、宽高比及视差设置。

Layer depth and participation are shared across the scene's cameras. Repeat-click overlapping depth lines to cycle them, or use Left/Right to select a layer; hover for full names. Near-plane limits explain the constrained value. Reset camera transform affects position and rotation while preserving lens, aspect ratio and parallax settings.

「视差响应」位于「保持大小」下方、图层深度列表上方，默认折叠，点击标题或左侧箭头展开；水平／垂直响应与其他参数共用分栏，「推拉深度缩放」使用同款开关（原「推拉产生深度缩放」），简化标签以适应窄栏，功能不变。收起外层视差分区后再展开，会保留响应区自己的折叠状态。

Parallax response sits below Keep size and above the layer-depth list, initially collapsed with a left-side arrow and clickable heading. Horizontal/vertical response retain the existing property columns, and Dolly scaling uses the same toggle style. Its shorter label replaces Dolly depth scaling to fit narrow inspectors without changing behavior. Collapsing and reopening 2D parallax preserves the response section's own expansion state.

Keep size uses the same toggle control as Enabled, aligned to the existing label/input columns. It preserves the initial composition when layer depths change, rather than locking sizes throughout the animation; subsequent camera Z movement can still scale layers when Dolly depth scaling is enabled.

场景图层内直接绘制的图形与 Symbol 实例均按所在场景图层参与视差，混合内容及其遮罩采用相同的图层响应；嵌套实例仍以最外层场景实例所在图层为准。

在「镜头」组或「全部」组选中相机并拖动播放头时，满足批绘制条件的 Minecraft 场景会在同一曝光内复用地形合成、渲染计划和方块贴图。相机位置、补间、镜头微动和 2D 视差随帧更新。选中普通图层或地形层时，符合条件的二维编辑舞台也会在同一曝光内复用方块贴图和地形高亮，跨过关键帧时切换到该帧的内容。取景模式会在帧、相机、场景或尺寸变化时重绘。拖高时间轴时会给舞台工具栏保留空间。拖动观察窗的缩放手柄时，观察窗缩放已显示的画面，松开后按新尺寸重新抓图。

快速拖动播放头时，舞台可以合并相邻的重绘请求，松手后按鼠标松开的位置确定最终帧。启用快速导航预览时，密集位图图层的高亮轮廓在缩放和平移期间暂时收起，停止操作后恢复。二维相机预览中，独立的位图元件加色调后，符合批绘制条件的地形仍可复用方块贴图。

在二维相机中，可以把普通位图图层放在两层 Minecraft 地形之间。选中相机图层后，用滚轮缩放或按住中键平移时，舞台可以复用已绘制的地形区块。给位图加关键帧、移动、翻转或调整色调时，符合条件的同平面地形会按原图层顺序分段绘制，并跨帧复用内容相同的区块。工程保留原始贴图、各个方块和每帧的编辑数据。复杂遮罩、曲面变形和透视场景可能需要逐对象绘制。

In a 2D camera view, you can place a bitmap layer between two Minecraft terrain layers. With the camera layer selected, the Stage can reuse terrain chunks as you zoom with the wheel or pan with the middle mouse button. When you key, move, flip, or tint the bitmap, eligible coplanar terrain draws in sections in the original layer order and reuses identical chunks across frames. The project retains the source textures, individual blocks, and editable frame data. Complex masks, curved warps, and perspective views may require individual object draws.

When a camera is selected in Shots or All, scrubbing a Minecraft scene eligible for tile batching reuses terrain composition, render plans and block textures within each held exposure. Camera position, tweens, micro motion and 2D parallax follow the playhead. With an artwork or terrain layer selected in the All group, an eligible 2D editing Stage also reuses block textures and terrain highlights within the same exposure and switches content at the next keyframe. Camera framing modes redraw when the frame, camera, scene, or size changes. Dragging the timeline taller leaves room for the Stage toolbar. The camera monitor scales its displayed image during a grip drag and captures again at the new size on release.

在符合条件的二维舞台上，切换图层混合模式和预览笔刷时，Direct2D 继续绘制地形与普通图稿。溶解模式仍使用图层名称与像素坐标生成稳定的图案。

On eligible 2D Stages, Direct2D continues drawing terrain and artwork during blend-mode changes and brush previews. Dissolve keeps a stable pattern based on the layer name and pixel coordinates.

观察相机模式保持编辑场景不变，左下观察窗显示视差；锁定相机和相机取景同时显示相同的视差结果。回车仍按原时间轴播放，效果随当前帧相机移动求值。在动画导出中选择该相机时，也会逐帧计算视差。

「2D 视差 → 取景对齐图层」默认使用参考平面。观察相机模式下，选择参与视差的内容图层后，紫色取景框会显示该图层在镜头中实际可见的原始区域，移动或缩放取景框时也按该图层反算相机参数。其他图层仍按各自深度响应。取景对齐图层按相机随工程保存。重开工程后会恢复所选图层，切换对齐图层无需修改关键帧。

**2D parallax → Framing alignment layer** defaults to the reference plane. In Observe Camera mode, selecting a participating content layer makes the editable camera frame outline the source region visible through that layer's parallax transform. Moving or resizing the frame solves the camera parameters against that layer. Other layers retain their own depth response. The project saves the alignment layer for each camera and restores it when reopened. Changing the alignment layer requires no keyframe edit.

相机视图和监看窗口会按各内容图层自己的视差深度绘制画面，包括方块地形图层。

Camera View and the camera monitor render each content layer at its own parallax depth, including block terrain layers.

Direct2D 合批绘制地形视差时，地块保留亚像素位置和图层内统一的绘制比例，避免斜向运镜时地块内部的纹理随边界取整而上下抖动。

When Direct2D draws batched terrain with parallax, chunks keep their subpixel positions and a consistent scale within each layer. This prevents rounded chunk edges from making textures jump vertically during diagonal camera motion.

**2D parallax** starts collapsed with the effect disabled by default. Click its heading or left-side arrow to expand it. Collapsing hides the enable switch, parameters, layer list and depth diagram together without disabling the effect, clearing values or affecting other sections. Expanded content remains visible regardless of the effect switch, and Parallax response retains its independent expansion state. Its enable switch occupies a separate property row below the heading and preserves values when disabled. Strength, camera Z, reference-plane Z, Keep size, layer depths and the depth diagram are directly available. The initially collapsed Parallax response adds horizontal/vertical gains and dolly depth scaling. Each scene layer has shared static participation/depth, while each camera owns its effect settings. Camera scalar parameters follow Classic tweens; switches change at the destination keyframe.

The depth diagram sets its display range when you select a 2D camera and keeps the same scale during and after edits. Markers outside this range appear at the edge of the diagram, while the numeric fields show the actual depths.

When you drag a layer depth line, the diagram and its numeric field follow the pointer. The Stage and camera monitor combine preview requests from successive moves and show the final depth after release.

Direct scene drawings and Symbol instances both participate using their scene layer's depth and participation settings. Mixed content and its masks share the same layer response; nested instances continue to use their outermost scene instance's layer.

Drag colored depth lines or the camera point, or use the closer/farther buttons and arrow keys. Shift is precise, Escape or capture loss cancels, and a gesture creates one undo entry. Depth never reorders layers or rewrites authored instance scale. Mask and content groups share one response. Overlapping mask groups use their first content object's layer. Near-distance and projection bounds prevent inversion. Each enabled stretch of 2D parallax uses the camera keyframe where it starts as its composition reference. Toggling parallax preserves that keyframe's camera position and lens settings. Keep size preserves the reference composition as layer depths change. With Keep size off, depth scales layers around the reference camera position. Subsequent camera displacement drives parallax, and Dolly scaling uses the same reference for Z movement. Depth and participation changes refresh the monitor immediately. While parallax is enabled, near-plane limits apply when editing camera Z or participating layer depths. Save/open and undo preserve settings. Observe mode leaves the editing scene untouched while the monitor shows parallax. Locked and Camera modes show the same projected scene during normal Enter playback. The Stage, camera monitor, and animation export use the reference for the current stretch of enabled parallax.

相机属性顶部的 **预览方式** 提供三种 2D 舞台预览；回车控制播放／停止，播放时的取景缩放由文档面板“播放设置”决定，默认保持所选预览方式：

1. **观察相机**：保持编辑视角与场景坐标，相机框按时间轴移动、旋转与变焦；播放期间仍绘制相机框。
2. **锁定相机**：将切换时的相机框位置、比例与朝向固定在屏幕上，场景按当前相机的逆变换呈现；保留镜头外的内容，方便比较构图。重新切换相机时重新建立锁定基准。
3. **相机取景**：将相机画幅等比适配到舞台，相机框居中固定，框内场景随运镜变化，框外留黑边。窗口尺寸变化时重新适配，不拉伸画面。

“场景不动”仅表示不受相机运动带动，场景对象自身的动画在三种模式中仍正常播放。锁定相机与相机取景是只读预览：舞台不响应拖动编辑、双击编辑或滚轮导航，仍可通过时间轴拖动播放头、通过相机面板调整参数。切换预览不会修改相机关键帧、对象坐标或原编辑视角；退出相机工作区或选择不适用的相机／3D 参考视图时恢复观察相机。本次模式选择仅保留在当前会话，不写入工程。两种模式按当前相机变换渲染完整画面，使用 Direct2D 或 GDI 回退。

The camera inspector's **Preview mode** selector offers **Observe Camera**, **Lock Camera**, and **Camera View**. Observe keeps the editor view while the animated camera frame moves. Lock Camera keeps the frame at its switch-time screen position, scale and orientation and presents the scene relative to the animated camera, including content outside the frame. Camera View fits the frame to the Stage without stretching and clips the scene to its picture area. Switching cameras resets the lock anchor. Object animation continues in every mode. Enter plays or stops the same timeline.

在「镜头」或「全部」组选择相机并使用「观察相机」播放时，舞台上的相机框和可见的相机控件随播放头移动。监视器缩小或展开时，舞台都保持编辑视角，监视器显示相机实际拍到的画面。

With a camera selected in Shots or All, playback in Observe Camera moves the frame and visible camera controls with the playhead. The Stage keeps the editing viewpoint while the compact or expanded monitor shows what the camera sees.

小窗生成画面期间收到的舞台重绘会延后到拍摄完成，舞台和小窗各自使用对应视角的投影几何。镜头视图中的地形块保留亚像素位置，直到绘制到实际预览尺寸时再采样。

Stage redraws requested during a camera capture wait until it finishes. The Stage and camera monitor use projected geometry from their own views. Terrain chunks retain fractional positions until sampling at the final preview size.

Locked and Camera view are read-only 2D previews: Stage dragging, double-click editing and wheel navigation are disabled, while timeline scrubbing and camera inspector editing remain available. Preview switching does not change object transforms, camera keys or the original editor view. Leaving the camera workspace or selecting an unsupported camera/reference view restores Observe. The choice is session-only. Both modes render the complete scene from the current camera using Direct2D or the GDI fallback. The planar camera monitor also renders the camera's world-space coverage, so moving the camera outside the editor viewport does not crop away its content.

放大观察窗仅通过相机面板／观察窗标题的预览按钮或双击观察窗图像／标题切换，`Esc` 可还原；放大状态下的 `Enter` 仍用于播放／停止。放大不改变舞台导航、相机参数或关键帧。播放 2D 相机时，放大的观察窗在抓帧赶得上显示刷新时按显示节奏更新。渲染耗时较长时会给时间轴和输入留出处理时间。

Use the inspector or monitor preview buttons, or double-click the monitor image or title, to enlarge or restore it. `Esc` restores it, and `Enter` plays or stops. During 2D camera playback, the enlarged monitor follows the display cadence when captures fit within the refresh interval. Slower captures leave time for timeline and input processing.

左下观察窗会避开绘图工具栏和展开的 Vault 素材库。改变窗口大小或切换素材库、时间轴的显隐后，观察窗会重新定位。空间不足时暂时隐藏，恢复空间后重新出现并保留首选尺寸。放大预览退出后还原原观察窗尺寸；右下角缩放与失去鼠标捕获后的结束处理均受舞台边界约束。

The lower-left monitor stays clear of the drawing toolbar and the open Vault drawer. Window, toolbar, drawer and timeline layout changes reposition it; insufficient space temporarily hides it without discarding its preferred size. Leaving enlarged preview restores the monitor size. Grip resizing and capture-loss completion respect Stage bounds.

二维“旋转”使用与“缩放”一致的半栏宽、32 逻辑像素高的单值输入框，不显示 Z 轴徽章，参数之间保留 8 逻辑像素间距。镜头属性区不显示滚动条，保留滚轮与键盘滚动；侧栏高度不足时，可在属性区空白或标签处滚轮浏览下方参数。

二维相机样式隐藏 Z 深度移动手柄及其连线，隐藏区域不响应手柄命中；自由变换仍可调整画面旋转。已有镜头深度数据不变，实验性 3D 中的三维相机保留深度手柄。

The default 2D camera inspector hides description, camera type, projection, focal length, orthographic size, position Z and rotation X/Y. It retains name, aspect ratio, XY position, picture rotation and a single Zoom percentage (larger means closer). Creation, locate, ordering, deletion, reset and simple camera style remain available. Existing projection and hidden values are preserved; Zoom adjusts the existing projection's lens or orthographic size without converting the project. Enabling experimental 3D restores the full inspector.

默认仅开放 2D 工作流。在 **设置 → 常规 → 实验功能 → 启用实验性 3D 功能** 中可以手动打开 3D，保存后立即生效，并在下次启动时保留。新设置及未记录此选项的旧设置均默认关闭。

关闭时隐藏／禁用 2D/3D 切换、空间参考方向、3D Transform、灯光与三维材质面板、灯光轨道和 Vault 的 3D 元件分类。场景按正面二维视图显示，不启用三维光学。镜头面板隐藏相机类型选择、位置 Z 与旋转 X/Y，新建及重置相机均使用 2D；仍保留平移、Z 轴画面旋转、画幅及焦距／正交尺寸等二维取景操作。

已有 3D 相机在列表中标记为“已禁用”，不能编辑、重置、删除或预览，其时间轴和舞台辅助图形也不会开放。关闭开关不删除或转换工程内的场景维度、相机关键帧、灯光、材质及三维元件；重新开启后可继续使用。MCP 的 3D 写入同样受此开关约束，读取仍可用。旧工程的二维显示不是原有 3D 效果的等效预览。

Only 2D workflows are enabled by default. Use **Settings → General → Experimental features → Enable experimental 3D features** to opt in; saving applies the setting immediately and persists it across restarts. Older settings without this option also default to off. With the option off, 3D view switching, reference directions, spatial transforms, lights, optical materials, light tracks and the Vault 3D category are unavailable. New/reset cameras use 2D, with position Z and rotation X/Y hidden. Existing 3D cameras are disabled and read-only, without camera-track editing or previews. Project data is not deleted or converted; enabling the option restores access. MCP 3D writes are also gated, while reads remain available. The 2D view of an older project is not an equivalent preview of its original 3D appearance.

镜头与导演面板采用统一主题输入框和紧凑操作栏；相机列表以柔和底色标记选中项，次级信息显示投影类型。名称、描述字段与其他检查器保持相同的底色和圆角风格。

在 `Scene & Animation` 的时间轴中点击“镜头”，管理同一场景中的独立相机。默认仅启用 2D；实验性 3D 开关保持原有行为。相机面板替换右侧场景检查器，舞台继续显示完整场景；选择相机时只操作相机框和手柄，不直接修改场景物体。切到“全部”可同时查看相机和场景动画，相机始终置顶。点击时间轴添加按钮或面板“新建相机”均可在镜头分组中新建相机。

当前相机的取景预览显示为舞台左下角的浮动监视器，位于时间轴面板正上方。它是真正的相机视图：按相机的实际 3D 位置、三轴旋转、投影模式和焦距/正交尺寸渲染，Z 轴推拉会改变取景覆盖范围。可以拖动监视器右下角的斜纹手柄调整大小，松开后按新尺寸重新取景；尺寸会一直保持，除非舞台空间不足。预览随相机选择、播放头和参数变化刷新，不占据右侧检查器空间。预览在播放和拖动取景手柄期间持续更新，以监视器所在屏幕的刷新信号调度；移到另一屏幕时自动跟随。静止画面复用缓存，隐藏预览或最小化窗口后停止调度。实际帧率受场景渲染耗时限制，动画内容仍按工程设定的动画帧率变化。右侧检查器只保留相机列表和相机参数。

The floating shot monitor continues updating during playback and camera drags, paced by the refresh signal of its current display. Moving the window between displays changes the pacing source. Unchanged images reuse cached content; hiding the monitor or minimizing the window stops scheduling. Achievable preview FPS depends on scene render cost; animation still advances at the project's animation FPS.

#### 相机类型

`2D Camera` 的舞台采用简易取景框：只显示当前相机的边框、四角手柄、顶部旋转手柄和名称，隐藏相机机身、视锥、三轴箭头、旋转环、焦距滑杆及其他相机线框。拖边框移动取景，拖四角等比调整范围，拖顶部手柄旋转；框内部和隐藏控件不接收相机拖动。左下角监视器仍显示实际取景。此调整不删除相机参数或已有动画；`3D Camera` 保留原有样式。

The `2D Camera` Stage overlay shows only the active frame, four corner handles, top rotation handle and name. Camera bodies, frustums, axes, rotation rings, lens sliders and other camera outlines are hidden. Drag the border to move, corners to resize with the aspect ratio preserved, or the top handle to rotate. The interior and hidden controls do not accept camera drags. The lower-left monitor still shows the actual view. Parameters and animation are preserved; `3D Camera` keeps its original style.

在普通图层上，舞台保留只读取景框。简易样式显示上次选中的相机，首次使用时显示第一台可用相机。选中相机轨道后可拖动手柄。二维正视图在普通图层和相机轨道之间切换时保留缩放百分比和视图中心。

On ordinary layers, camera frames remain visible as guides. Simple style shows the last selected camera or the first available camera. Select a camera track to edit its handles. Switching between ordinary layers and camera tracks preserves the zoom percentage and view center in 2D Front.

在「观察相机」模式下，切回普通图层后，每台相机的常驻取景框仍按该相机的视差取景对齐图层显示。

In Observe Camera mode, each guide keeps its own parallax alignment layer when you switch back to an artwork layer.

在时间轴「全部」中，框选相机和普通图层的帧，在选区内右键可一起插入帧、关键帧或空白关键帧。相机行的眼睛控制舞台取景框显示，锁定后无法拖动取景框，批量插帧会跳过锁定的相机。两个开关均可撤销，状态随工程保存。

In All, drag across camera and layer cells, then right-click inside the selection to insert frames, keyframes or blank keyframes together. The eye toggles the camera guide. Locking a camera prevents framing drags and skips that camera during batch insertion. Both switches support undo and are saved with the project.

每组相机有 `Type` 参数，可选择 `2D Camera` 或 `3D Camera`。两种类型都保留真实场景与透视纵深，区别在于可编辑的通道：

| 类型 | 可编辑参数 | 手柄 |
| --- | --- | --- |
| `3D Camera` | 完整 XYZ 位置与三轴旋转、焦距/正交尺寸 | 位置三轴箭头、三轴旋转环、焦距滑杆 |
| `2D Camera` | X/Y 平移、**Z 推拉**、**仅 Z 轴旋转**、焦距/正交尺寸 | 简易取景框：四角等比缩放、顶部旋转、边框移动；其他参数在检查器调整 |

`2D Camera` 是平面摄像台：保留 Z 轴的纵深与透视缩放效果，但 X/Y 旋转固定为 `0`，因此取景平面始终与舞台平行。切换为 `2D Camera` 时，原有的 X/Y 旋转会被归零并作为一次可撤销的提交；`Rotation X` / `Rotation Y` 输入框在 2D 类型下禁用，3D 相机手柄上也不再显示 X/Y 旋转环。Z 位置、Z 旋转和镜头参数在两种类型下都可用，经典补间会保持 Z 纵深与 Z 旋转连续。

| 操作 | 结果 |
| --- | --- |
| `New camera` | 在当前场景中添加一组独立相机，并创建对应的相机轨道 |
| 相机列表 | 选择、定位、上移、下移或删除相机；可同时保留多组相机进行不同捕捉 |
| `Name` / `Description` | 编辑当前相机的名称和描述 |
| `Type` | 在 `2D Camera` 与 `3D Camera` 之间切换；2D 保留 Z 纵深并只允许 Z 轴旋转 |
| `Mode` | 在 `Perspective` 与 `Orthographic` 之间选择投影模式 |
| `Camera position X/Y/Z` | 编辑相机在场景世界坐标中的位置 |
| `Camera rotation X/Y/Z` | 编辑相机的三轴旋转角度 |
| `Focal length` | 编辑透视相机焦距；可在时间轴上对焦距做关键帧和补间，实现推拉变焦 |
| `Ortho size` | 编辑正交相机的可视尺寸；可在时间轴上做关键帧和补间 |
| `Reset camera` | 将当前相机恢复为默认 3D 取景 |

场景仍只有一个连续时间轴。相机不会拥有场景内容图层，旧工程中的镜头图层归属只作为兼容数据读取后清空；“镜头”只显示相机轨道，“全部”同时显示相机和场景图层（实验性 3D 开启时也显示灯光轨道），当前场景帧范围仍由同一条时间轴决定。

#### 相机关键帧与补间

在右侧「镜头 → 镜头设置」中，每台相机都可独立设置「相机帧率」，范围为 1–120 fps，默认 60 fps。该设置随工程保存，旧工程未设置时采用 60 fps，也可通过撤销和重做恢复设置。

播放时，传统补间按相机帧率对缓动曲线采样，微动也按该帧率更新。比如场景为 30 fps、相机为 60 fps 时，镜头可以在两个场景帧之间更新。较低的相机帧率会保持上一次取景，直到下一次采样或补间端点。场景帧率决定场景内容的播放节奏和补间时长，时间轴关键帧仍用于精确编辑。相机导出按各输出帧对应的时间轴位置采样。

Set **Camera frame rate** under **Shots → Lens settings** for each camera. The range is 1–120 fps, with a 60 fps default for new cameras and older projects. Classic Tweens and micro motion use this rate during playback. Scene FPS determines artwork playback and tween duration. The setting is saved with the project and supports Undo and Redo.

每组相机在时间轴中拥有独立轨道，取景关键帧用实心短竖片标记，空白关键帧用空心短竖片标记，传统补间使用和普通轨道一致的箭头。补间内只标记起止关键帧。轨道关键帧保存该帧的完整相机状态：投影模式、位置 XYZ、旋转 XYZ、焦距和正交尺寸。选择补间色带后，右侧镜头检查器会显示动画曲线编辑器，可以拖动曲线锚点调整 easing。相机轨道只支持 `Classic Tween`：

- 开启 `Auto Key` 时，编辑检查器参数会在播放头创建相机关键帧；关闭时，编辑当前保持曝光的来源关键帧；
- 选择相机轨道上的两个有内容关键帧后创建 `Classic Tween`，位置、旋转、焦距和正交尺寸会按补间曲线逐帧插值；
- 透视与正交是相机模式，不会把场景拆成两份；补间在数值属性上连续，模式在目标关键帧生效；
- 空白相机关键帧表示该帧没有相机取景；端点、曲线或帧位置变化后，中间取景会重新求值；
- 相机轨道的关键帧、补间和设置随场景时间轴保存，并经过独立的帧序、引用和轨道校验。

相机预览会随相机选择、播放头和参数变化刷新。3D 相机的舞台辅助图形保留相机机身、取景平面和视锥线；透视相机使用会聚视锥，正交相机使用平行引导线。2D 相机只显示上述简易取景框。拖动相机或取景框时不显示浮动操作提示框；悬停提示仍可用于查看操作说明。
Camera tracks use the standard timeline markers and exposure colors. Filled tabs show framing keys, outlined tabs show blank keys, and Classic Tween arrows connect the endpoints. Camera and shot-frame drags hide the floating operation tooltip. Hover hints remain available.

镜头预览的显示时钟限制刷新派发频率，并在预览绘制完成后为界面事件留出处理间隔；显示器垂直同步等待立即返回时，也避免连续投递刷新导致界面操作或撤销等待。

The shot preview display clock limits refresh dispatch and leaves time for UI events after drawing. A display whose vertical-sync wait returns immediately does not continuously queue preview updates ahead of interaction or undo.

切换到镜头组时，舞台和预览小窗使用当前帧的场景合成。回车播放固定地形上的镜头动画时，预览可以在同一段地形曝光内复用地形绘制缓存。

Switching to the Shots group binds the Stage and preview window to the current frame's scene composition. During Enter playback, the preview can reuse terrain rendering across frames that hold the same terrain exposure.

展开 2D 镜头预览后，播放期间由预览窗呈现动画，后方舞台保留为静态背景。恢复小窗或暂停后，舞台会重新绘制当前帧。预览按取景比例和预览区域的像素尺寸生成，像素风素材仍使用各自设置的采样方式。

During playback with an expanded 2D shot preview, the preview shows the animation and the Stage behind it holds a still frame. The Stage redraws the current frame when the preview is restored or playback pauses. The preview fits the camera aspect ratio to its display area, using each image asset's sampling setting.

生成镜头预览时，使用同一张贴图的对象共享素材查询和解码结果，减少创建镜头及重新取景时的等待。

Objects that share a texture reuse the image lookup and decoded pixels within each shot preview, reducing delays when creating or reframing a shot.

在二维前视舞台平移或缩放编辑视图时，预览窗口复用固定二维镜头的画面。镜头参数、场景内容或播放头变化时会刷新画面。

Panning or zooming the 2D front editor view reuses the fixed 2D shot's preview. Changes to the shot, scene content or playhead refresh the preview.

导演台的二维前视舞台会在滚轮刻度之间平滑补帧，连续滚动时累积缩放量，并保持编辑视图中心。

The director's 2D front Stage interpolates between wheel steps, accumulates consecutive input and keeps the editor view centered.

导演台二维前视图、监视器、锁定相机和相机取景会合批绘制符合条件的地块，并按场景顺序绘制其他图形。拖动取景框或调整缩放时可复用地块纹理。

The director's 2D front view, monitor, Locked mode and Camera view batch eligible terrain and draw other artwork in scene order. Dragging or zooming the camera reuses the terrain textures.

镜头与导演工作区始终显示当前场景的所有相机框，包括未选中相机、空白曝光和播放期间。选中的镜头框以橙色加粗高亮显示，未选中的框以普通蓝色细线显示；取消选择不会隐藏相机框。仅选中的镜头显示并可拖动缩放点、旋转环、轴杆和镜头滑杆；未选中的框不显示操作手柄。拖动选中镜头时其他框保持显示，播放期间手柄仅显示、不接受拖动。通过右侧相机列表或时间轴选择镜头，使用相机检查器调整位置、旋转、焦距和正交尺寸；框线随当前帧求值更新。离开导演工作区后隐藏这些辅助框。 同一视图下，绘制和命中查询复用相机框与手柄的投影结果；旋转视图、缩放、窗口尺寸、相机参数或舞台尺寸变化后重新计算，保留全部框线、操作手柄及近裁剪。

### 传统补间与形状补间

在一个绘制图层中选择起止关键帧之间的帧范围，然后右键选择 `Create Classic Tween` 或 `Create Shape Tween`。可以在两个关键帧之间的任意一帧右键，命令会自动使用两侧相邻的有内容关键帧；只选择起始关键帧时会使用右侧下一个有内容的关键帧，右键最后一个端点关键帧时也可以解析其左侧区间。蓝色色带表示传统补间，绿色色带表示形状补间；端点仍显示关键帧标记。

`Scene & Animation` 的普通内容层也可用同一右键菜单创建 `Create Classic Tween`。该层必须恰好包含一个场景实例，且起止帧都是有内容的关键帧；补间会逐帧插值实例的 XYZ 位置、最短方向 XYZ 旋转、XY 倾斜、XYZ 缩放、旋转锚点、缩放锚点、透明度和 RGB 色调。2D 或 3D Transform 修改补间端点后，中间帧会自动按当前端点重算。场景层不支持 `Create Shape Tween`，包含多个实例时请先把实例分到独立图层。

- 传统补间：图层必须只包含一个本地矢量对象，或只包含一个嵌套元件实例。矢量对象要求起止类型及可编辑几何拓扑兼容，位置、尺寸、最短方向旋转、线宽、填色、描边、渐变色标和渐变端点会逐帧插值。嵌套实例要求前后为同一实例，其位置、XYZ 缩放、最短方向 XYZ 旋转、XY 倾斜、透明度和 RGB 色调会逐帧插值；可见性与播放模式在中间帧保持起点设置。
- 形状补间：起止关键帧都必须包含原始矢量内容，但对象数量可以不同。封闭填色和开放描边分别按照相对位置、面积/长度和周长自动配对；圆形或其他形状在编辑后拆分成一个填色与多段边界描边时仍可创建补间。单轮廓填色中，能够在端点确认与填色精确共边的独立线会复用该填色的成对轮廓，新增或消失时沿边界淡入或淡出，不会从线段中心展开并漂离填色；明确脱离填色的线仍按独立对象运动。其他多出对象会从退化几何展开或收缩，同时淡入或淡出。几何未变化的开放描边会优先保持原位，开放描边也会自动校正首尾方向。不同顶点数以及 Rectangle、Ellipse、Polygon、Path 等封闭形状会编译为可编辑 Path 的成对边计划；Line 到 Line 保持原生三次曲线，Pencil、开放笔刷及不同开放描边类型之间的过渡会编译为可编辑 Freeform 描边。复合 Path 支持孔洞与孤岛的增加、消失、移动和合并；轮廓综合嵌套层级、相对位置、面积与周长自动匹配，未配对轮廓会从稳定锚点展开或收缩。填色与描边颜色同时参与补间；补间创建后修改任一端点的填色、描边或渐变会立即重算中间帧。纯色可以过渡到渐变，渐变也可以过渡到纯色，不同数量的渐变色标会按色标位置采样后插值。渐变类型不同时，空间类型在补间中点切换，颜色保持连续变化。
- 起止帧必须是有内容的关键帧，补间范围内不能预先存在其他关键帧。同一图层混合本地矢量与嵌套实例、包含多个嵌套实例，或对嵌套实例创建形状补间都会被拒绝。文本、未拆散 SVG、封闭形状与开放描边之间的直接转换以及 Mixing Brush 区域不参与形状补间。
- 创建补间是一次可撤销操作；插入/删除帧会同步移动补间区间并重新计算实例补间状态，之后在区间内部新建或修改关键帧会取消原补间关系。
- 补间创建后，在任一端点关键帧移动、缩放、旋转、倾斜、修改实例外观或编辑对象控制点，完成交互时会按当前补间曲线重新计算受影响图层的全部中间帧；连续拖动期间不会逐事件重复计算。
- 点击补间色带中的任意帧会选中整个补间区间，并在右侧检查器顶部显示 `Tween Curve`；该面板同时适用于 `Basic Drawing` 的传统/形状补间，以及 `Scene & Animation` 普通内容层的传统补间。曲线横轴为时间、纵轴为补间进度；端点固定为 `0%` 和 `100%`，内部锚点始终保持时间递增、进度不倒退。
- 双击曲线可在指针位置新增锚点，也可使用面板下方的 `+` 按钮在最大空档中新增锚点。拖动锚点时曲线和数值会即时预览，但不会反复写入模型或重新计算中间帧；松开鼠标后才会一次性提交曲线并重新计算受影响的补间。方向键按 `1%` 微调，`Shift+方向键` 按 `5%` 微调；连续按住方向键时同样在松开后只提交一次。
- 选中内部锚点后按 `Delete` / `Backspace` 或使用 `-` 按钮删除。拖动、新增和删除带有弹性反馈；动画只影响界面显示，实际保存的曲线值始终稳定且可重复。
- 在已选补间上右键选择 `Remove Tween` 会删除补间关系及其自动生成的中间关键帧/Cel，并恢复为创建补间前只有原始端点的状态；`Ctrl+Z` 可恢复补间及其曲线。

### Auto Key

时间轴上的带 A 关键帧图标用于切换自动关键帧，开启时显示高亮背景。它与运动轨、洋葱皮一样采用独立图标开关，可同时开启；悬停可查看功能提示。

开启 `Auto Key` 后，在普通保持帧修改画布或调整元件实例的位置、旋转、缩放、倾斜、外观与播放设置，会先为实际受影响的图层创建当前帧 Cel，再提交修改。撤销时，自动关键帧和编辑会一起撤销。

关闭 `Auto Key` 时，在保持帧直接绘制或调整元件实例会修改该曝光来源 Cel，不会在播放头插入关键帧；当前帧本身已有关键帧时则修改该关键帧。如果内容必须从当前播放头才开始，请先按 `F6` 或 `F7`。

`Scene & Animation` 工作区共用同一开关：开启后调整场景实例的位置、旋转、缩放、倾斜、外观与播放设置，以及修改灯光参数，都会先为实际受影响的场景轨道插入当前帧关键帧，再提交修改；关闭时这些编辑作用于当前保持曝光的来源关键帧。

### Onion Skin

时间轴左侧标题图标使用随工具栏背景变化的柔和线条颜色，并保留可辨识的对比度。
左侧标题图标、图层操作（文件夹／新增）、独显与全部之间使用上下留白的短竖分割线，组间保留间距。元件／场景名称及当前帧／末帧移至底部状态栏，位于缩放之后、模块重载提示之前，随当前时间轴上下文和帧号更新。

新建普通图层时，以当前界面语言生成名称并写入项目。中文名称从“图层 1”开始，英文名称从“Layer 1”开始，序号按实际位数显示。切换界面语言时，既有图层照常显示创建时或手动设置的名称。帧高使用紧凑的三档滑块，低、中、高分别为 22、28、34 逻辑像素，默认使用中档，图层名称的字号随档位变化。小窗口重载后，展开的时间轴至少容纳一整行最高档图层。

New content layers store a name in the current interface language, starting at “Layer 1” in English and “图层 1” in Chinese. Existing layers keep their stored names when the interface language changes. The compact frame-height slider snaps to Low, Medium and High at 22, 28 and 34 logical pixels respectively. Medium is the default, and layer label text scales with the preset. In a small window, an expanded timeline has room for at least one full High row after reload.

时间轴的独显按钮使用居中的单图层，右下角带眼睛图标，全部按钮使用叠层右下角带眼睛图标，悬停显示原有操作提示。独显按钮左侧新增“仅解锁选中的图层”按钮，图标为单图层加打开的锁；点击后选中图层及其父文件夹保持解锁，其余图层全部锁定，按压反馈与图标共用固定位置，松开按钮后结束按压高亮。文件夹、新增、父子关系和自动关键帧采用线性图标，按钮命中区域保持原有大小。界面自绘控件统一移除虚线焦点框，键盘焦点改为短实线提示；时间轴图标保持线性轮廓，不添加内部半透明填色，播放和暂停按钮常显主题色底板，其他按钮在悬停与选中时显示底色，键盘操作保持可用。时间轴操作图标的线条粗度和选中圆角底色统一对齐洋葱皮；独显／全部高亮互斥，单图层时按最近一次独显／全部操作区分；其他情况反映实际可见状态，父子关系高亮反映开关状态，新增／文件夹仅在交互时显示底色。左侧操作图标缩为统一紧凑尺寸，独显／全部按钮宽度和组间距同步收紧，保留悬停提示。顶部动画帧率标签完整显示 FPS，数值显示一位小数，采用辅助文字颜色；时间轴新增、独显及帧格控件的中文说明补齐。时间轴工具栏采用 48 逻辑像素高度，图标、输入框和文字垂直居中。循环与播放优先居中，自动关键帧、运动轨、洋葱皮与前后范围输入位于播放控件左侧；图层操作保留在左侧，播放时间保留在右侧可用空间。动画开关与范围输入之间使用短竖线，线与控件之间保留留白；图标之间和前后范围之间保持适度间距。

洋葱皮与运动轨使用加粗的统一矢量线稿，图标保持居中；洋葱皮双层方框逆时针旋转 45° 呈菱形，避免与复制图标混淆。运动轨不再经过位图缩放与横向压缩。两个图标紧凑排列，开启时图标背后显示中性灰色圆角方块底色，图标保持清晰的前景色；关闭时底色消失，不显示下划线或额外边框。保留原有点击区域和图标位置，顶部高度调整条不穿过图标区域。

两个图标不是互斥选项，可以同时开启并分别关闭。工具栏按 Auto Key、运动轨、洋葱皮和范围输入紧邻排列，图标不再随右侧帧宽／帧高控件的显隐左右移动；切换运动轨的范围模式、选中状态或实例可用状态不会改变图标位置。前／后模式使用较窄的数值框和标签间距，开始／结束模式保留可完整显示六位帧号的宽度。窄窗口优先保留播放、循环、动画开关和范围输入，再显示右侧帧尺寸控件；空间仍不足时隐藏范围输入。极窄窗口若连图标也放不下，则隐藏越界图标，不压缩点击区域或改变其他控件位置。帧摘要显示在底部状态栏，不占用顶部图标或输入框空间。

洋葱皮使用可选中的双层菱形图标按钮，不再显示滑块或 `Onion` 文字：左侧前框完整清晰，右侧后框淡化并只露出未被遮挡的轮廓，重叠处没有穿透线。点击切换，选中时显示圆角方块底色；悬停显示洋葱皮提示，聚焦后可用空格切换。`Prev` / `Next` 设置前后范围，数值输入框采用紧凑高度并在工具栏中垂直居中。

- 所有可见且未锁定的绘制图层参与预览。
- 锁定图层和锁定文件夹的子层被排除。
- 前帧为暖色，后帧为冷色；Outline 图层保持轮廓显示。
- 播放时洋葱皮暂时隐藏，暂停后恢复。

机制：洋葱皮只用于参考，不可选择，不会写入当前 Cel。

在 `Scene & Animation` 工作区，洋葱皮按当前场景独立保存：`Onion` / `Prev` / `Next` 控制场景自己的开关与范围，预览内容为相邻帧的场景合成结果。相邻帧与当前帧解析到相同曝光时不会重复显示；范围上限与其他时间轴一致，设置随工程保存、编辑器重启快照和 Vault 场景数据保留。

### 运动轨（Motion）

开启运动轨后，共用范围输入显示为「开始 / 结束」，标签使用主题强调色，数值表示绝对帧号。选中锚点使用单层强调色外圈；悬停帧号保留原有深色提示框的尺寸、圆角和动画，仅将内容改为与时间轴一致的小方点与数字。

运动轨使用带两端圆点的折返路径图标按钮，不再显示滑块或 `Motion` 文字。点击切换，选中时显示圆角方块底色；悬停显示运动轨提示，聚焦后可用空格切换。它在**当前工作区存在元件实例**时可开启（`Basic Drawing` 与 `Scene & Animation` 均是），跟随的实例优先取舞台上的选择；没有选择时自动采用当前工作区的第一个实例，并在开启时把它同步为舞台选择。开启后舞台在正常洋葱皮之上叠加该元件在所选范围内的运动轨，范围与洋葱皮的指针范围（`Prev` / `Next`）一致。

> 前提：工作区里必须已经有一个元件实例（例如从 `Vault` 拖入一个元件，或在当前符号内嵌套放置另一个符号）。若当前符号只有直接绘制的内容、没有任何实例，则没有可跟随的放置状态，开关保持灰显；禁用提示说明需先放入元件实例。

- 每一帧的残影上显示该帧的素材锚点，锚点之间以虚线连接成轨迹。
- 锚点默认取元件在该帧实际曝光内容的中心，再应用实例变换；元件的循环、保持帧及播放 FPS 与舞台一致，不混入其他关键帧的几何。
- 若某帧锚点相对原始锚点被调整过，则该锚点异色显示。
- 空白关键帧与保持帧的锚点比正常帧更浅；补间内部帧之间的轨迹线段以异色虚线显示。
- 鼠标悬停在任意锚点上会显示该帧帧号；锚点按帧序连接，空白帧不可选中。
- 时间轴当前帧对应的运动轨锚点以薄荷绿填充和紧凑光晕标识，轨迹虚线不发光；移动时间轴指针不改变舞台对象或运动轨锚点的实际选择。悬停提示在 Direct2D 和 GDI 中均沿用紧凑深色提示框，内容显示小方点与帧号（如「▪ 1」），数字字体与时间轴一致，靠近画布边缘时自动避让。
- `Scene & Animation` 中运动轨按当前二维或三维相机投影显示，支持正交与透视视图；拖动沿经过锚点的视平面移动实例，取消与撤销会恢复实例及其时间轴关键帧。Direct2D 与 GDI 回退均显示运动轨。

选中与编辑：

- 单击锚点选中该帧，时间轴指针跳转到该帧，洋葱皮渲染中心随之移动，便于在两侧渐隐的残影间操作。
- `Ctrl` 单击可多选或取消选中单帧，`Shift` 单击为追加选择。
- 按住已选中的锚点拖动可整体移动所选各帧的位置，用于快速调整各帧位移；按 `Esc` 或右键取消本次拖动。
- `Ctrl+A` 在运动轨开启时选中范围内全部可选锚点；`Ctrl+Shift` 拖动可框选锚点。
- 选中不超过 3 帧后，用 Free Transform 工具可对所选帧做缩放与旋转；超过 3 帧时只显示选择范围而不显示变换框。

机制：运动轨与洋葱皮一样只用于参考和定位，不会新建绘制几何；拖动锚点与 Free Transform 写入的是所选帧的实例状态，与在舞台上移动实例走同一条编辑与撤销路径。关闭开关后轨道立即从舞台消失。

开启后运动轨绑定到当时的实例，选中其他实例、取消选择、切换工作区、进入其他绘图对象、编辑遮罩或播放均不会重新绑定或重置范围与锚点选择。目标不在当前编辑上下文或已被删除时，轨道仅暂停显示；返回原上下文或撤销删除后自动恢复。只有主动关闭运动轨开关才清空该轨道的编辑状态，且不会删除实例已记录的位置关键帧；若要跟随其他实例，请先关闭开关，选择目标后再开启。轨道暂停显示时开关仍可关闭，延迟到达的范围事件不会覆盖保留的范围。拖动中关闭开关会先取消本次未提交拖动。

选择与自由变形工具下，快速连续点击运动轨锚点只操作轨迹，不会触发下方元件的双击进入编辑；锚点以外的正常双击导航不受影响。拖动未松手时快捷切帧会取消本次未提交拖动，保留此前已记录的轨迹与范围。

With Select or Free Transform, rapid clicks on motion-track anchors stay in the track interaction instead of opening the underlying symbol. Ordinary double-click navigation away from anchors remains available. A frame shortcut during an unfinished drag cancels that drag while retaining previously committed motion and the track range.

开发热重启与编辑器重启会保留运动轨开关、绑定实例、绝对帧范围和锚点选择，不恢复未完成的拖动会话；旧版重启数据缺少该状态时按关闭处理。该状态属于临时编辑会话，不改变工程文件格式。

Development hot restarts and editor restarts retain the motion-track toggle, target instance, absolute frame range and anchor selection, but never resume an unfinished drag. Older restart data without this state defaults to off; the project file format is unchanged.

Motion stays bound to the instance chosen when enabled. Selection changes, workspace navigation and playback do not reset its range or anchor selection. A missing or out-of-context target suspends the overlay; returning or undoing deletion restores it. Only switching Motion off clears its editing state, never the instance's recorded keys. Switch off and on to follow another instance; switching off during a drag cancels that uncommitted gesture first.

### 播放设置

`Scene & Animation` 工作区可设置 FPS、循环开关和循环起止帧。FPS 支持三位小数，范围 `1.000-120.000`。工程保存 FPS 和循环起止帧。打开工程后，开启循环即可使用保存的区间。

### 随机破碎形状修改器

在 `Basic Drawing` 中选中当前帧的一个封闭填色形状或 Path，右键舞台并在 `Fracture / 破碎` 组中选择 `Random Fracture...`。该命令只处理未锁定绘制图层中的整体对象；场景实例、开放描边、未选中整个填色对象以及场景合成不可使用。

对话框会先生成一个舞台 overlay：源对象暂时隐藏，碎片在 overlay 中实时刷新。参数变化会短暂防抖并在后台生成预览，旧请求会自动取消，生成期间对话框仍可操作；点击 `Cancel` 或按 `Esc` 不会改变工程。预览通过后点击 `Apply` 才提交；一次提交可用 `Ctrl+Z` 撤销。点击预览播放按钮可以逐帧查看演算结果，暂停、重置和修改参数都不会移动正式时间轴。碎片输出为独立的 Path 舞台对象，不会创建或显示在 Vault/素材库中，并会保留原对象的填色、渐变和可选描边。

渐变材质会完整继承到每个碎片：任意数量色标、色标位置、颜色和 Alpha 都会保留，`Linear`、`Radial`、`ShapeRadial` 以及线性轨迹渐变均支持。渐变坐标会跟随碎片的平移和旋转；`ShapeRadial` 默认继续使用源对象的整体轮廓映射，因此碎片之间不会各自从中心重新开始着色。

可调参数：

- `Fragment count limit` 限制碎片数量；实际数量会因有效几何和最小面积而小于等于该值。
- `Fragment edge count` 控制切割边界的细分程度；Path 的 Bezier 源轮廓会按精确节点采样，不会退回包围矩形；`Fragment randomness` 与 `Random seed` 控制扰动强度和可重复结果。
- `Mode` 提供 `Linear`（共享扰动切割边）和 `Pointillize`（种子点 Voronoi 点化）两种破碎方式。
- `Preserve stroke` 为每个碎片保留源描边；关闭后碎片只保留填色。`Fracture strength` 控制爆裂速度，`Rotation strength` 控制碎片旋转速度。
- `Force algorithm` 提供 `Radial`、`Directional` 和 `Random`。`Directional` 另可设置 `Direction angle`；力度按碎片相对源中心的方向、指定方向或稳定随机方向计算，并使用随机种子生成速度变化。

勾选 `Generate animation` 可按 `Animation frames` 生成破碎演算关键帧。应用后会创建一个破碎专用 Folder，并为每个碎片创建一个独立 Drawing layer；该碎片的所有关键帧和曝光都只写入自己的图层，所有碎片图层都位于同一个 Folder 下。`Ground position` 以源对象顶部加源高度百分比指定隐式地面位置，`Gravity` 设置重力，`Air resistance` 设置空气阻力，`Bounce` 设置接触面的反弹比例。默认启用碎片碰撞，碎片会按真实填充轮廓相互分离并交换法向速度；`Allow fragment overlap` 仅在需要穿透效果时开启。模拟使用自适应子步和连续扫掠检测，薄地形和高速碎片不会只因跨过一个演算帧而穿透；接触复杂斜面、凹形边界或孔洞边界后，会按实际接触边调整碎片姿态并停止继续旋转。连续接触会保持法线和切线方向，低速切向运动会由静摩擦吸收并进入休眠，减少复杂边界上的往返抖动。存在自定义地形时只使用自定义地形，不再提前使用隐式地面。动画会为当前碎片写入独立关键帧，目标关键帧按覆盖规则替换，目标 Cel 中原有的无关状态会被清除，但其他同层对象和跨层对象会保留。

在舞台右键菜单的 `Fracture / 破碎` 组中选择 `Add Collision Terrain`，每次都会在当前绘制对象中新增一个未链接的半透明地形 Mask，并放入 `Terrain` 分组；该分组下的图层新增按钮也可继续添加地形。多个地形层可以分别命名、设置关键帧和补间，改名不会丢失地形身份。激活 `Polygon` 工具后直接在地形 Mask 上绘制低多边形封闭填充区域；可在同一地形层绘制多个区域，凹形地形、孔洞和相互重叠的区域都会按真实填充轮廓参与碰撞。该区域作为随机破碎的碰撞地形，不会改变普通内容 Mask 的裁剪关系。地形 Mask 的关键帧、形状补间、透明度、轮廓和图层关系随工程保存。生成破碎动画时，会从破碎起始帧逐帧读取所有可见地形层并合并碰撞区域；各层独立移动、变形或在空白关键帧消失都会影响后续碎片运动，隐藏的地形层不参与碰撞，失去地形支撑的静止碎片会恢复下落。已设置地形层的空白帧不会临时补出隐式地面。预览播放会同步显示对应帧的各层地形，正式时间轴播放头保持不动。地形层不参加普通舞台内容渲染，也不会进入普通填色归并；编辑地形或随机破碎预览时只通过半透明 Overlay 显示。破碎轨迹在应用时写入关键帧，之后修改地形需要重新生成破碎动画。

破碎应用在当前 Cel 上，源对象被碎片替换；动画终点会继续写入后续关键帧，不会加入素材库或改变源元件的 Vault 资产。

## 10. Scene、实例与 Vault

场景中的光源全部删除、禁用或强度为零时，2D 与 3D 视图均保留对象原色，不会仅因切换维度而变黑；已初始化光学材质的透射透明度仍按原有规则生效。

`Scene & Animation` 用于装配和动画制作。可先在 `Basic Drawing` 选择源元件，再点击 `+ Instance`；也可从 Vault 直接拖入场景。舞台顶部右侧的 `2D` / `3D` 按钮切换同一场景的观察视图，不会切换场景内容或创建另一份场景；其左侧始终显示当前 `正交` / `透视` 镜头模式的快捷切换按钮。新场景把透视保存为首选 3D 投影，所有 2D 参考视图仍实际使用正交投影；手动选择正交后，该选择会随工程保存并在下次打开时保留。这两组按钮都使用平滑镜头过渡，2D 下设置的投影模式会在切换到 3D 后直接生效。因此在 2D 视图放置的实例切到 3D 后仍然可见。新场景实例位于 `Z = 0` 的基准 2D 平面上，初始 `Scale Z = 0`，因此默认没有厚度。

场景第一次切换到 3D 时会建立一盏白色 `直线光` 和一盏强度为 `50%` 的白色 `环境光`；默认直线光会投射阴影。右侧 `光照` 面板可以新增直线光、点光源、区域光源或环境光，并调整名称、启用状态、颜色、强度、位置、方向、有效范围和区域尺寸。也可在 3D 舞台空白处右键，从 `添加光源` 子菜单直接选择四种类型；除环境光外，新光源会放在右键位置对应的场景基准平面上。直线光、点光源与区域光源支持阴影开关、阴影强度和柔和度；环境光不投射阴影。光源可复制、重置或删除，显式删除全部光源后场景会保持无光状态，不会在重新打开工程时自动补回。

3D 舞台始终以不同的矢量类型图标显示全部灯光：直线光、点光源和区域光源按世界位置投影，环境光图标排列在视口左上角。点击图标或在 `光照` 面板点击光源会选择该光源并取消元件选择；随后选择元件也会取消光源选择。选中光源后会显示对应的彩色操作手柄：直线光、点光源和区域光源可拖动中心自由修改位置，也可使用红色 X、绿色 Y、蓝色 Z 轴手柄沿单一世界轴移动；方向箭头用于直线光和区域光源，圆形范围环用于点光源和区域光源，区域光源另有宽度与高度轴。紧凑滑轨可调整强度，以及已启用阴影时的阴影强度和柔和度。灯光手柄的命中优先于元件 Transform gizmo，检查器数值会在拖动中同步；一次拖动只生成一条撤销记录，按 `Escape`、切换帧或切换场景会取消本次拖动并恢复原值。

每盏灯光在 Scene 时间轴中拥有一个独立的灯光轨道，轨道使用对应的类型图标和灯光颜色。选中灯光会同步选中其轨道；可使用 `F5` 插入帧、`F6` 插入并复制当前灯光状态的关键帧、`F7` 插入空白关键帧、`Shift+F6` 清除关键帧，也可复制和粘贴同类型灯光的 Cel。两个有内容的灯光关键帧之间可以创建 `Create Classic Tween`，位置、方向、颜色、强度、范围、区域尺寸和阴影参数会随自定义 easing 曲线插值；拖动灯光手柄或连续调整补间端点参数时，中间帧保持实时预览，但只在抬手或完成输入后统一重算一次，曲线也只在用户松开锚点后重新计算中间帧。开启 `Auto Key` 时修改当前帧会物化灯光关键帧，关闭时则修改当前保持曝光的来源；空白曝光不会被直接修改。复制光源会同时复制整条关键帧、补间和 easing 动画，删除光源会删除对应轨道。

选择一个或多个 3D 场景实例后，右侧 `3D 表面` 面板可以启用独立材质覆盖，并调整透光率、反射率、金属性、粗糙度、折射率（IOR），以及是否投射或接收阴影。`默认`、`玻璃`、`金属` 和 `哑光` 预设可作为起点；未启用覆盖的实例继承上层实例材质，最终回退到默认表面材质。光源、材质覆盖和阴影选项会随工程保存、编辑器重启快照和 Vault 场景数据一同保留，连续拖动参数只产生一条撤销记录。

材质的透光率、反射率、金属性、粗糙度，以及混色笔的四项主要参数，均可在滑条之外直接输入精确数字。材质不匹配内置预设时显示 `Custom / 自定义`，多选差异显示 `Mixed / 混合`。灯光类型只读显示，需要更换类型时通过“添加灯光”新建；位置和旋转明确逐行标注 X/Y/Z，按灯光类型显示适用的范围、方向、区域与阴影项。环境光不显示无效的位置、方向或阴影参数。笔尖硬度禁用时，悬停可查看仅柔边圆笔尖支持的原因。

Optical material and Mixing Brush sliders have numeric editors. Unmatched materials show Custom and differing selections show Mixed. Light types are read-only, with Add light creating a different type. Axis rows identify X/Y/Z and only relevant properties are shown for each light type. Ambient lights omit irrelevant spatial and shadow controls. Disabled brush hardness explains the supported soft-round tip.

Scene & Animation 光学在 2D 与 3D 视图中使用同一套与场景组合缓存绑定的世界空间平面光照方案，并在当前时间轴帧统一求值灯光补间、实例材质和阴影。理解它只需把握四组规则：光源几何、逐像素着色、硬件路径与缓存、相交面与裁切。

**光源几何与分布**

- 环境光作为完整接收面的基础照明；直线光、点光源和区域光源共享相同的线性颜色、强度、元件自有色、漫反射、高光和表面参数响应。
- 三者只保留光源几何差异：直线光使用无限远平行方向且不按距离衰减，点光源使用单个世界位置，区域光使用发射面上 3×3 均匀分层中点的确定性分布，各样本权重之和为 1；极小区域会退化为单一点光源。
- 区域尺寸决定实际发射面分布。调整阴影柔和度不会改变无遮挡时的光源位置、区域采样、直接光照或距离衰减，只会让被遮挡区域保留更多该盏灯的直接光能量；阴影强度与遮挡材质的透光率继续共同决定遮挡深度。
- 点光源与区域光源只影响有效范围与接收平面的实际交区，其能量按每个光源样本到接收点的世界距离使用边缘一阶连续的平滑衰减曲线计算；渐变停止点连续插值，不再绘制可见的矢量分层。
- 推近、拉远或平移摄像机只会重新投影并近裁剪光照覆盖区，不会移动光源、重置有效范围或改变固定世界距离下的漫反射强度；高光仍会按实际观察方向产生合理变化。
- 零厚度 2D 元件可以从平面任一侧观看并接收当前可见面一侧的直接光，反侧光不会穿过表面；有厚度元件继续按正面、背面与侧面的实际朝向分别接收光照。

**逐像素着色**

- 每个渐变像素和纯色像素都会先转换到线性空间，再与环境光和直接光逐像素混合；原渐变的色标外观保持不变，不同色相不会被归并成统一灯色。
- 材质 Alpha 在光照前后保持不变，完全透明的色标不会被高光重新填色。
- 介质高光的基础反射由折射率与反射率共同确定，金属高光按当前像素的元件自有色着色；两者在掠射角下都通过 Fresnel 项逐渐趋向光源颜色。
- 三类直接光都只扣除各自被遮挡的贡献，直线光阴影不会再额外压暗环境光或其他点光源、区域光源；同一挤出元件的不同表面也可互相遮挡，关闭投影的材质不参与遮挡，透光材质按透光率保留对应能量。

**硬件路径与缓存**

- 硬件支持时，舞台会优先创建 Direct3D11 与 Direct2D 共用的显式高性能显卡设备，并将主画布直接提交到交换链；GPU 光学通道不可用时会自动回退到经过验证的 Direct2D 光学路径，GDI 回退保留相同的线性光照公式与预乘透明度语义。
- 稳定画面会复用同一渲染计划和有界光学表面缓存，并设有内存预算。
- 超大或高倍率表面会按整帧统一级别同比降低光学栅格分辨率，继续保持渐变、本色与 Alpha 的逐像素光照；最低分辨率仍无法建立时显示包含原透明度的未受光矢量材质，不再退回会污染色相的彩色叠层。

**相交面与裁切**

- 面相交后的每个碎片只栅格化真实材质边界与自身片段边界的交区，逐像素光照使用固定大小分带缓冲，避免大视口产生与表面积成正比的临时光照数组。
- 相交碎片也会作为独立遮挡域参与直线光、点光源和区域光源的阴影投影，避免直接光穿过交叉表面。
- 直接光与阴影先裁到元件真实表面，再以接收面和现有 Scene Mask/片段边界做最终裁切。
- 元件的实际填色、描边以及元件表面相交后自动生成的连接边都会参与材质响应并接收光照；选择高亮和 gizmo 只是编辑叠层，不参与光照。
- 当前元件表面仍属于 2.5D 平面或挤出表面，因此透光率和折射率用于透明度、漫反射与高光响应，不执行光线追踪折射或焦散。

直接光高光采用 GGX 微表面分布、Smith 遮蔽项与 Schlick Fresnel。降低粗糙度会收紧高光，提高粗糙度会扩大高光尾部；金属度和透光率会减少漫反射。现有光强继续使用编辑器的相对单位，点光源和区域光源保留有效范围内的平滑衰减，旧工程无需迁移。局部光照仍使用径向分布近似，阴影柔和度保留原有语义；当前实现不包含 Blender Cycles 的路径追踪、间接光、多次反射、真实折射或焦散，也不提供与 Blender 相同参数下的像素级一致性。

Scene & Animation 的 2D Front 始终使用正交空间投影，并按实例在当前帧求值后的 Z 深度从远到近绘制和命中。Z 轴经典补间经过 `Z = 0` 时不会切回普通二维画布或丢失深度排序；同一位置的共面元件才回退到图层和对象顺序。

编辑普通场景内容时，绘图工具栏按视图提供工具。2D Front 视图保留全部基础绘制工具与快捷键，同时支持 `Select`、`Free Transform`、`Distort` 和 Vault；可以不离开场景直接绘画。2D 侧向或顶/底参考视图仍只保留 `Select` 和 Vault，3D 视图提供 `Select`、`3D Transform` 和 Vault，不在这些空间参考视图直接落笔，以免误写二维坐标。平移仍可使用鼠标中键或临时 `Space` 手形操作。

2D 视图中的 `Select` 可以直接拖动场景实例。Front 视图移动 X/Y 并保持 Z，Left/Right 视图移动 Y/Z 并保持 X，Top/Bottom 视图移动 X/Z 并保持 Y；一次拖动只产生一条撤销记录。在 Front 视图使用 `Free Transform` 或 `Distort` 时，控制框、锚点、方向柄、命中和预览都投影到当前镜头画面，提交后写回所选场景实例；右键或 `Escape` 会恢复操作前状态。侧向和顶/底参考视图不显示这两种变形工具，避免把屏幕包围框误写到不同空间平面。

在 2D 视图移动元件时按住 `Shift`，或在 3D Transform 中移动元件时按住 `Ctrl`，所选实例的吸附点会与其他当前可见实例的吸附点相互吸附。判定使用约 `10 px` 的屏幕距离，因此缩放和透视镜头下仍保持稳定精度；多选时会检查所有选中实例，并排除自身和同组选中对象。2D Front 移动只修正 X/Y，侧向和顶/底参考视图只修正当前观察平面；3D gizmo 的轴移动和面移动仍严格保留当前轴或平面约束。命中时舞台显示源点到目标点的指示器，松开、取消或离开移动会清除。包含大量吸附点或曲线对象时，候选点会在当前拖动会话内建立近邻索引并复用；平移、缩放或切换镜头后只更新屏幕投影索引，不再为每次指针移动执行全部点对匹配。

3D 视图中滚轮向上放大，向下缩小。透视模式下，摄像机保持固定焦距，平滑靠近或远离观察目标。同一镜头内，靠近摄像机的对象大于远处对象。正交模式或按住 `Ctrl` 滚动时，只平滑调整投影倍率。两种操作都保持观察目标不动。未触及倍率或距离限制时，等量反向滚动可恢复原画面。

在 3D 视图使用 `Select` 点击场景实例后，会自动切换到 `3D Transform`，实例边缘使用橙色实线高亮。使用 `3D Transform` 可以调整三维位置、旋转和缩放：舞台 gizmo 的 X/Y/Z 轴可直接拖动；移动模式中的 XY、XZ、YZ 方形面手柄可在对应平面内同时调整两个坐标；舞台右上角的 Transform 浮动面板可输入精确数值，并可为移动、旋转选择 `Global`（全局）或 `Local`（局部）坐标系。浮动面板固定在舞台顶部工具条下方，窗口缩放时保持右侧间距，不再占用右侧层级检查器的高度；选中一个或多个实例时会弹性滑入，取消全部选择后弹性滑出，切换到 2D、Mask 或其他工作区时立即隐藏。舞台上的 Transform gizmo 会同步弹性展开和收起；收起开始后立即停止命中，拖动手柄时则稳定为最终尺寸，避免改变操作灵敏度。多选时 gizmo 原点位于所有选中实例的平均位置，局部轴方向取主选实例；缩放固定使用局部轴，以保持当前工程中 Scale X/Y/Z 数据的可表示性。鼠标悬浮到轴、旋转环、平面或缩放标记时，对应手柄会高亮；拖动期间高亮锁定到活动手柄，重叠旋转环按屏幕最近距离命中。

Transform 面板中的 `R Pivot` 和 `S Pivot` 分别编辑旋转锚点与缩放锚点。该功能只在单选一个实例时启用：点击目标按钮后，舞台自动切换为局部坐标的移动 gizmo，可拖动轴或平面手柄；锚点移动期间元件的当前外观和空间位置保持不变。也可在对应 XYZ 数值行输入精确坐标，或点击行尾的重置图标恢复为零；再次点击当前锚点按钮，或选择 Move / Rotate / Scale，可退出锚点编辑。右键、`Escape`、切换帧或切换场景会取消当前拖动，一次完成的拖动或重置只产生一条撤销记录。`Scale Z = 0` 时缩放空间在局部 Z 方向已压平，缩放锚点的 Z 手柄不会产生位移；可使用数值输入，或先增加厚度后再拖动。

3D Transform 拖动期间按住 `Shift` 可把移动、旋转、缩放和厚度调整速度降到正常的 10%；中途按下或松开不会重算此前的位移。移动时 `Ctrl` 启用吸附点对齐，可与精细调整配合使用。左键释放提交，右键或 `Escape` 取消并恢复拖动前状态；其他鼠标按键不会提交当前手柄拖动。

旋转操作以每个实例的 `R Pivot` 为中心，缩放操作以 `S Pivot` 为中心；多选时群组 gizmo 位于所有对应锚点的平均位置，并保持各实例锚点相对群组中心的运动关系。两个锚点会随复制、撤销、关键帧、经典补间、编辑器重启和工程保存一同保留；旧工程未包含锚点数据时默认使用零锚点，显示结果与原行为一致。

轴或面拖动从按下时的固定原点、固定坐标基和固定约束面持续求解，不会把正在移动的 gizmo 位置反馈为下一次计算基准；普通拖动回到按下点会精确恢复原状态且不产生空撤销记录。中途切换精细调整后，按各阶段的调整速度累计位移，右键或 `Escape` 可完整恢复起始状态。旋转使用轴角矩阵连续合成，并在写回现有 X/Y/Z 旋转字段时选择最接近起始姿态的等价分支，因此旋转后的局部轴保持正交，接近 X 轴 ±90° 或连续跨过 ±180° 时也不会发生操作轴锁死或跳向。也可先按 `G`、`R` 或 `S` 进入移动、旋转或缩放，再按 `X`、`Y` 或 `Z` 约束当前坐标系的轴并移动鼠标。左键或 `Enter` 确认，右键或 `Escape` 取消。一次确认、一次 gizmo 拖动或一次连续数值编辑只产生一条撤销记录。

键盘空间变换期间转入文本编辑框并输入时，会取消当前变换、恢复起始状态且不增加撤销记录；输入继续交给编辑框。

Typing in a text editor during a keyboard spatial transform cancels the transform, restores its starting state without adding an undo entry, and leaves input with the editor.

二维正面投影视图中的场景实例也显示 Distort 编辑包络，可沿现有实例畸变流程拖动和撤销。

Scene instances in the 2D Front projected view also show the Distort envelope for the existing instance warp and undo workflow.

场景遮罩裁掉的对象不会挡住下层实例的点击选择；仍可见的不透明填色继续遮挡其后的线条。

Objects clipped out by Scene masks do not block picking instances beneath them. Visible opaque fills still occlude strokes behind them.

在 3D 视图按 `F` 会聚焦全部选中实例，并保持当前镜头朝向和正交/透视模式。元件能以 100% 倍率完整显示时保持 100%；元件过大时才自动降低倍率以完整装入画面。聚焦只改变镜头，不修改实例坐标，也不产生撤销记录。

在 3D 视图中选择同一普通场景图层、当前帧有内容且层级连续的两个或更多实例后按 `F8`，可把它们组合为可复用的 3D 元件。新元件以所选实例当前帧位置包围盒的中心为枢轴，保留成员稳定 ID、XYZ 位置、旋转、缩放、外观和全部状态关键帧，并在原层级位置留下一个缩放为 100% 的根实例。一次 `Ctrl+Z` 会恢复原实例并移除刚创建的 3D 元件；跨图层、层级不连续或空白曝光上的选择不会被组合。

`Hierarchy`（层级）默认隐藏，不再占用右侧检查器。点击顶部 `View → Hierarchy / 视图 → 层级`，可打开或隐藏独立浮动窗口；拖动标题栏移动窗口，拖动边框调整大小。关闭按钮或 `Esc` 只隐藏窗口，同一会话中再次打开会保留窗口位置、大小与树节点状态。切换工作区或工程时，层级内容继续同步当前编辑上下文。窗口跟随主工作台，不单独显示任务栏按钮。

在浮动 `Hierarchy` 中，树列表获得焦点后按 `Enter` 与双击选中项的效果相同。双击对象会聚焦该对象；双击普通图层会聚焦该层当前帧的可见对象，双击文件夹图层会连同可见后代图层一起聚焦。2D Front 会居中并在 2% 到 100% 的倍率范围内按边界适配，超大目标使用 2% 的最远视图；2D 参考方向和 3D 视图使用当前参考镜头平滑过渡。空图层、隐藏内容、根节点和占位项不会移动镜头。该操作保留当前投影与观察方向，只改变视图，不修改工程内容或创建撤销记录。

元件源几何仍是二维平面。`Scale X` 和 `Scale Y` 改变元件尺寸和线条中心线范围，但不会放大或缩小可见 Stroke 的粗细；渐变 Line 的透视网格、Freeform 挤出轮廓、背面、侧面和选择边也使用同一份补偿线宽。`Scale Z` 在场景实例上表示沿元件局部 Z 轴挤出的厚度，单位为 `vu`，可以从 `0` 开始增加。非零厚度的背面使用元件填色，侧壁优先使用可见描边颜色；没有可见填色或描边时，分别回退到可用的轮廓或填色。旋转实例后可以从侧面看到该厚度。

`Line` 的起点和终点样式在 2D 与 3D 视图中保持一致：`Round` 使用圆形端点，`Sharp` 使用平端；相连且全部为 `Sharp` 的线段会在共享端点形成尖角连接，并把共同挤出体视为同一个物理壳体，前描边不会与自己的侧面或背面互相切分而出现穿透。线段被 3D 镜头近裁剪面截断时，临时断口始终保持平端，不会生成额外的圆形凸起。

3D 视图中，普通混合图层的实例会跨图层按实际摄像机空间深度从远到近绘制，图层位置不会覆盖物体真实的前后关系。两个非共面二维元件相互穿过时，系统沿真实三维交线拆分可见区域，分别判断交线两侧的前后关系，并使用元件描边或轮廓颜色自动绘制连接边；连接边同时受两个元件的场景遮罩约束。只有描边的 `Line`、`Pencil` 和闭合形状的边界 Stroke 都会按投影后的实际笔画面积参与相交面分片与局部排序，因此位于遮挡面前后的线段或外边界会分别显示或隐藏。三个或更多有限平面发生交叉或分离重叠时，系统还会按其他平面的实际投影轮廓继续拆分局部片段，并用当前相机射线比较每个重叠区域的真实深度；即使出现 A 遮住 B、B 遮住 C、C 又遮住 A 的循环关系，也不会退回整块物体的平均深度排序。密集交叉场景的分片预算只限制局部深度切分复杂度，不会删除已经确认的平面对交线；漫游镜头时，同一平面对和未发生真实遮挡拓扑变化的局部分片保持稳定身份，第三个面产生的内部切点也不会叠加圆形端帽而形成跳动亮点。元件内部的渐变和未拆散 SVG 图案使用与外轮廓相同的透视投影，靠近镜头的图案间距与细节会同步放大，远端会同步缩小，不会只改变外框；元件穿过镜头近裁剪面时只裁掉镜头后的部分，剩余材质继续按对应源坐标显示。旋转镜头、切换正交/透视或在 2D/3D 间切换后会按当前投影重新计算，不会沿用旧视角的遮挡结果。只有两个表面处于同一空间平面、法向朝向相同并发生重叠时，才使用图层顺序作为遮挡关系的兜底；同一图层内继续使用对象顺序。非 `Normal` 混合模式或非 100% 组透明度会形成软件合成边界，以保留对背景的混合语义；边界内部及边界前后的连续 Normal 图层仍分别执行空间切分。空混合层、隐藏内容或与交叉面无关的其他混合组不会全局关闭连接边生成。

无描边渐变填色在透视视图中使用固定复杂度的材质域和精确屏幕轮廓共同渲染；曲线路径、孔洞和分离区域仍由原矢量边界裁切，透视细分精度不会为了性能而降低。最终外轮廓只执行一次抗锯齿覆盖，不会把轨迹渐变的末端颜色补画成整圈深色边线；Direct2D 不可用时的 GDI 回退保持相同边界行为。

未拆散 SVG 在 3D 透视视图中使用随视口大小调整的纹理分辨率，并只计算屏幕内的像素，避免镜头靠近大幅背景或穿过元件平面时生成超大纹理。GPU 支持时可使用单次透视纹理绘制，减少逐三角形提交的开销；近裁剪、透明度、光照和遮罩继续生效。高倍放大的纹理细节会受素材栅格采样分辨率限制。多个动画元件可以在前台显示与后台预生成中共用 SVG 素材；缓存更新不会中断正在进行的绘制。

SVG 实例的平移、旋转以及可保持矩形两轴正交的缩放会复用源素材，避免动画每帧重新生成 SVG 文本；剪切、镜像和退化变换继续使用完整变换路径。严格共面且没有启用场景光学的 3D 内容会跳过无需参与深度判断的笔画遮挡轮廓构建；相交表面、挤出和光学计算仍保留所需轮廓。

SVG 位图会复用同一内容、宽高比相容且分辨率足够的已有缓存。动画的小尺寸素材变体最多保留 1024 项，CPU 位图和 Direct2D 纹理各自仍受 512 MiB 上限约束，以减少反复播放时的重新栅格化；这不代表所有场景都已达到 60 FPS。

3D 动画会优先使用高性能硬件显卡；光学结果始终保留原有线性颜色、局部灯光、阴影覆盖与材质 Alpha。播放期间 GPU 光学层、边界和渐变停止点缓冲会按内容复用，只在光照几何改变时更新，减少逐帧驱动分配。硬件光学通道不可用时自动回退到原有 Direct2D/GDI 路径，软件光照回退在播放与镜头交互时使用预览分辨率，暂停后恢复完整分辨率。预渲染缓存淘汰当前帧时会使显示缓存失效，下一次重绘会重新生成该帧。

选择场景中的普通内容层，并在时间轴右键菜单中使用 `New Mask Layer`，即可为该内容层建立 2D Scene Mask。选择 Mask 图层后，舞台切换到独立的二维遮罩编辑面，维度按钮固定显示为禁用的 `2D`，完整场景作为不可编辑参考；此时启用基础形状、线条、路径、笔刷、文字、填充和擦除工具，并禁用 3D Transform。右侧检查器随当前工具提供材质、形状、铅笔、笔刷、混合笔和文字参数，Pressure Brush 继续读取数位笔压力。Mask 同时裁切该内容层中的 2D 与 3D 实例；空白关键帧、隐藏 Mask 或当前帧没有有效遮罩几何时，被遮罩内容不显示。完成后选择普通内容层即可返回场景装配。

场景点选会忽略在当前点击位置被遮罩裁掉的上层实例，使其下方实际可见的内容仍可选中；被裁掉的实例也不会占用选择遮挡检查的候选名额。

Scene picking ignores upper instances clipped out at the pointer, so visible content beneath remains selectable. Clipped instances also do not consume the selection occlusion candidate budget.

实例可以独立设置：

- 二维位置、旋转、缩放和倾斜，以及三维位置、旋转和缩放。
- 可见性、Alpha 和色调。
- 独立 FPS、循环、仅播放一次或停留帧。

在 `Scene & Animation` 的二维正面视图中双击实例，会留在当前工作区就地编辑其源元件。绘图工具栏中的绘画工具和对应的快捷键重新启用，时间轴切到元件自身的图层与帧。编辑直接更新共享源元件，返回后所有引用它的实例都会更新。参照保留进入时父级的绘制内容，并按当前缩放和视口重绘。平移可以看到进入时视口外的内容。启用快速导航预览时，滚轮缩放会暂时复用父级参照。普通二维参照在停止缩放后按最终比例在后台重绘，等待期间新露出的边缘可能暂时显示工作区底色。参照按设置中的遮罩不透明度淡入工作区底色，不能选中或编辑，也不会保存到工程里。从场景首次进入时参照主场景。继续进入嵌套元件时，背景只显示直接父元件的其余内容和工作区底色。

就地编辑时，双击元件中的嵌套实例可以继续逐层进入编辑。左上角显示完整路径，例如 `场景 → 角色 → 手臂 → 手掌`；长路径可横向滚动查看，不会省略中间层级。点击路径中的场景或任一祖先元件可直接返回该层；在没有未完成绘画操作时按 `Esc` 返回上一层。返回会恢复该层进入前的帧、视图和实例选择。淡化参考只显示直接父级中其余可见内容。切换到基础绘制会退出全部就地编辑层级。空间旋转或非线性变形实例沿用独立元件编辑入口，三维和非正面参考视图不提供该就地绘画入口。返回普通场景后，可继续编辑场景自己的图形和实例；元件内部的图形仍需进入元件编辑，避免意外修改所有引用。右侧场景和实例列表采用增量刷新，切换工作区或帧时不会重复清空列表。

在支持的 GPU 二维视图中，元件与父级参考随滚轮缩放或拖动画布一起重绘，新露出的父级图稿随当前视图出现。密集矢量参考在开启快速导航预览时复用显存中的几何。支持的遮罩和 Flash 调色也随当前视图实时合成。需要软件合成时，滚轮缩放按当前倍率重绘父级参考。平移时可复用同倍率的参考图，超出缓存范围的新区域可能短暂显示工作区底色。

Double-click a placement in the 2D Front view of Scene & Animation to edit its shared source symbol in place. Drawing tools and shortcuts are enabled, and the timeline shows the symbol's own layers and frames. Double-click nested placements to edit successive symbol levels. The top-left breadcrumb shows the complete scene-to-symbol path, with horizontal scrolling for long paths. Click the scene or an ancestor symbol to return directly to that level. After finishing a drawing gesture, press Esc to return one level. Each return restores that parent's frame, view and placement selection. On supported GPU 2D views, the reference and editable symbol redraw together during wheel zoom and pan, including newly visible parent artwork. Fast navigation preview retains dense reference geometry on the GPU. Supported masks and Flash color adjustments are composited at the current view. Software compositing redraws the parent reference at the current scale during wheel zoom. Panning can reuse a reference at the same scale. Newly exposed edges may briefly show the workspace color while the pan redraw finishes. The reference fades into the workspace color according to the veil opacity setting and is excluded from selection and project files. The first symbol level shows the surrounding scene. Nested symbol levels show only the immediate parent's remaining artwork over the workspace color. Switching to Basic Drawing exits all levels. All placements of the shared symbol reflect source edits. Spatially rotated or warped placements retain the independent symbol editor. In-place drawing is available in the 2D Front view.

机制：实例只保存“引用 + 变换 + 播放/外观状态”。多个实例可以引用同一个源对象；源对象也可嵌套其他对象，但软件会拒绝自身引用和循环引用。

实例的播放 FPS、播放方式、保持帧及透明度分别显示多选混合值；只调整 FPS 不会覆盖播放方式或保持帧。保持帧使用与界面时间轴一致的 1 起始帧号，透明度支持百分比小数输入。源元件锚点 X/Y 修改共享源定义，并补偿全部场景及嵌套放置，不是当前实例的局部枢轴；连续锚点编辑合并一次撤销，取消恢复原状态。

Instance playback FPS, mode, hold frame and opacity identify mixed selections separately. Editing FPS leaves other playback fields unchanged. Hold frames use one-based UI numbering. Source anchor X/Y edits the shared symbol and compensates all placements; it is distinct from an instance pivot and supports one undo per continuous edit.

### 元件色彩效果 / Symbol Color Effect

在基础绘制或「场景与动画」中选中可编辑的元件实例，打开右侧「外观」页，或在「属性 → 对象 → 元件实例」展开「外观」。在「色彩效果」中选择无、明度、色调、透明度或高级。色调可设定目标颜色和强度，0% 保留原色，100% 将可见部分染成目标色。高级模式可分别设置 RGB 倍率、RGB 偏移与透明度倍率。原有逐通道乘色在「乘色」里，实例整体透明度仍在上方的透明度字段。色彩效果作用于实例合成结果，并在模糊等滤镜之前计算。传统补间会插值两个关键帧之间的色彩效果。

Select an editable symbol instance in Basic Drawing or Scene & Animation. Open **Appearance**, or expand **Appearance** under the symbol instance's Object properties. **Color Effect** offers None, Brightness, Tint, Alpha and Advanced. Tint blends from the original colors at 0% to the target color at 100%. Advanced edits RGB multipliers and offsets and the alpha multiplier. **Multiply Tint** retains the original channel multiplication, and the main Alpha field controls overall instance opacity. Color Effect runs on the composed instance before filters and interpolates across classic tweens.

### 元件混合模式 / Symbol Blend Mode

在 Basic Drawing 中选择嵌套元件，或在 Scene & Animation 中选择元件实例，在右侧元件属性的 **Blend Mode / 混合模式** 下拉框选择模式。先合成元件内部的内容和滤镜，再以元件整体与同一父组中位于其下方的内容混合；内部重叠图形不会分别对外层背景重复应用实例的混合模式或透明度。Isolated Group 创建透明隔离组，Invert 对覆盖区域的背景颜色反相。普通父元件包含非 Normal 子元件时会自动保留隔离边界。

「排除 / Exclusion」混合相近的颜色时，重叠区域可能变灰。若要让前方元件用自身色调按透明度叠放，请将混合模式设为「正常 / Normal」。

Exclusion can turn overlapping areas gray when their colors are similar. Use Normal to layer the foreground symbol with its own tint and transparency.

多选值不同时下拉框显示空白，选择模式统一修改选中实例，并合并为一次撤销。编辑沿用 Auto Key 与保持曝光规则；传统补间在中间帧保持起点模式，终点使用终点模式。设置随工程保存/打开、复制、重启及 `.V2DSymbol` 文件保留；旧工程默认 Normal。带整体混合效果的元件不能通过 Break Apart 丢弃合成边界；普通 SVG 导出遇到无法保留的隔离混合组或 Invert 会报错，应保存 V2D 工程。混合组沿既有软件合成路径显示，可能增加复杂场景的渲染开销。

### 元件滤镜 / Symbol Filters

在 Basic Drawing 中选择嵌套元件，或在 Scene & Animation 中选择元件实例后，点击右侧元件属性下方的 **元件滤镜 / Symbol Filters** 按钮可打开独立现代浮动窗口。窗口可移动、缩放；关闭后可再次打开。通过下拉框选择效果，按 **+** 添加、按 **−** 移除所选效果；移除保留参数，再次添加可恢复。每种内置效果最多一项，可叠加不同效果。顶部概览显示已启用效果、颜色变换和导入效果。普通矢量图形不显示这组属性；需先将图形组合为元件。

- **模糊 / Blur**：分别调整水平、垂直模糊范围，任一方向可设为 0。
- **发光 / Glow** 根据元件在该滤镜步骤的实际透明度生成光晕，描边、透明孔洞和分离的图形都会影响轮廓。
  Glow follows the symbol’s alpha at its position in the filter stack, including strokes, holes and separate shapes.
- **扩散 / Spread** 用一个数值同时控制两个方向的基础范围，可调 0–128 px。新建发光默认 8 px。强度为 1 倍时使用基础范围，调高强度会让光晕更亮、更宽，调低则更暗、更窄。只想减弱亮度并保持扩散半径时，调低不透明度。
  Spread sets the base radius on both axes from 0 to 128 px. New glows start at 8 px. At 1× intensity, the base radius applies. Raising intensity brightens and widens the halo. Lowering it dims and narrows the halo. Use opacity to dim the light while keeping the same radius.
  旧工程和 FLA 导入会保留原来的横纵范围。两者不同时，面板显示较大值，修改扩散后两个方向才会统一。旧版原生发光在修改强度或扩散后启用联动。可编辑的 Flash 发光在修改扩散后启用联动。
  Existing projects and FLA imports retain their two original radii. The panel shows the larger value until you edit Spread, which sets both axes equally. For older native glows, editing Intensity or Spread links them. For editable Flash glows, edit Spread to enable the link.
- **伽马值 / Gamma** 默认为 1，可调范围为 0.1–4。大于 1 时较弱的光晕变亮，小于 1 时光线更集中在轮廓附近。它只调整光晕衰减，保留元件本身的颜色。
  Gamma ranges from 0.1 to 4 and defaults to 1. Raise it to brighten faint outer light or lower it to concentrate light closer to the outline. It leaves the original artwork’s color unchanged.
- **混合光 / Additive light** 在新添加的外发光上默认开启。光晕在同一合成组内按线性光相加，元件本体仍按图层顺序遮挡。要看三色混光，可在黑底上分别设置红色 `#FF0000`、绿色 `#00FF00`、蓝色 `#0000FF` 外发光，让光晕在元件外部交叠。两两相加可得到黄、青、品红，三色等强且足够亮时得到白色。关闭开关可恢复普通发光。旧工程和 Flash 导入默认保留原效果，可编辑的外发光可以手动开启混合光。内发光和挖空不提供此开关。
  New outer glows use additive light by default. Overlapping halos add in linear light within their compositing group. Opaque artwork still covers layers behind it. Try red, green and blue glows on black, with the halos overlapping outside the shapes. Pairs produce yellow, cyan or magenta. Equal, sufficiently bright RGB light produces white. Existing projects and Flash imports keep their previous appearance. You can enable additive light for editable outer glows. Inner and knockout glows keep their original compositing modes.
- 从 Flash 导入的元件可以保留实时发光。选中实例，在「元件滤镜」中编辑可直接映射的效果。它们保留 Flash 的模糊算法和叠加顺序，关闭再启用可恢复参数。重复发光、含颜色调整、隐藏原对象或超出面板范围的组合会整体保留为「导入效果」。内发光、挖空和隐藏原对象暂时没有独立开关。旧 V2D 工程中的兼容滤镜在实际编辑时才转换。
  To edit a mapped Flash glow, select the instance and open **Symbol Filters**. Mapped effects keep the Flash blur algorithm, order and settings when toggled. Repeated glows, Adjust Color, hide-object effects and values outside the panel range stay grouped under **Imported effects**. Inner glow, knockout and hide-object have no separate controls. Compatible filters in older V2D projects convert on edit.
- **投影 / Drop Shadow**：调整水平/垂直范围、强度、不透明度、颜色、角度和距离；0° 向右，90° 向下。
- **质量 / Quality**：模糊、发光、投影、斜角、渐变斜角和渐变发光均可独立设置 1–15 次模糊处理。常用 1（低）、2（中）、3（高），默认 3；更高次数增加平滑和扩散，也增加计算量。旧工程没有此字段时继续使用原有三次处理，不改变打开后的画面。Quality 随保存、重启、复制、元件包和关键帧保留，支持多选、撤销和 Auto Key。CPU/GPU 使用相同次数，滤镜边界与缓存也计入 Quality。原生效果使用 V2D 现有模糊核；导入的 Flash 效果链使用独立兼容路径。两者均不代表已通过 Adobe 逐像素画面对比，直接导入仍检查具体滤镜和属性。
- 效果独立启用，关闭会保留参数。顺序列表可选择六种内置效果，用“上移／下移”调整合成顺序；关闭的效果仍保留位置。旧工程未设置顺序时沿用模糊 → 发光 → 投影 → 斜角 → 渐变斜角 → 渐变发光。导入的附加模糊跟随模糊槽位并保留其内部顺序，Flash 滤镜链在六种内置效果后按原始顺序执行，不通过该列表重排。每种效果作用于元件整体，嵌套元件先计算自身效果，再进入外层元件的效果组。
- 尺寸以 100% 画布缩放下的舞台像素计，参数范围为模糊 0–128 px、投影距离 0–256 px、强度 0–10、不透明度 0–100%。多选时显示主选实例的参数及混合值提示，调整一项只修改所选实例的这一项。
- 数值连续调整、一次调色分别合并为一次撤销；取消数值操作恢复原值。颜色对话框确认后提交，取消或按 `Esc` 恢复打开前的预览颜色。编辑沿用 Auto Key 与保持曝光规则，参数随工程保存/打开、重启恢复、元件复制和 .V2DSymbol 文件保留。传统补间会逐帧插值模糊的 X/Y 范围，关闭模糊的一端按 0 计算。其他滤镜和启用状态等离散参数沿用起点设定，到终点应用终点设定。
- Bevel / 斜角、Gradient Bevel / 渐变斜角、Gradient Glow / 渐变发光支持模糊半径、强度和不透明度；斜角还支持光照角度和距离。渐变斜角／渐变发光提供 2–16 个色标，可点击渐变条或“添加色标”增加，拖动色标调整位置，或输入位置、不透明度并打开颜色对话框。首尾色标固定在 0%／100%；中间色标可用“移除色标”或 Delete 删除，至少保留两个色标。斜角在元件轮廓内着色，渐变发光位于轮廓后方。新增效果与原有滤镜一起使用 GPU 加速；设备不可用时使用完整精度 CPU 合成。

  The filter window lists the six built-in effects in compositing order. Move Up/Down reorders them, including disabled entries. Additional blurs follow the Blur slot while preserving their internal order; imported Flash chains run after the six built-in effects in source order. Gradient Bevel and Gradient Glow support 2–16 stops with editable position, color and opacity. Endpoints stay at 0% and 100%, and interior stops can be added, moved or removed. Existing projects retain their legacy order and two-color appearance until edited.
- 2D 和参考投影视图均显示滤镜。支持 Direct3D 11 的设备可加速模糊、发光、投影、斜角、渐变斜角和渐变发光。发光只需模糊透明度通道。原生发光保留浮点精度，Flash 发光沿用每次单轴模糊后的字节取整。两者都按当前分辨率合成。滤镜区域很小、超出显存工作区上限或设备不可用时，会自动使用 CPU。大范围模糊、嵌套效果和大量滤镜元件仍会增加开销。选择和命中仍按原元件几何判断。
  On Direct3D 11 hardware, glow blurs only the alpha channel. Native glow retains floating-point precision. Flash glow keeps its byte rounding after each blur axis. Both use full-resolution composition and can fall back to the CPU. Layer composition, masks and any GPU readback still take time. For diagnostics, `VECTOR_DISABLE_GPU_FILTERS=1` disables filter acceleration only.
- 普通、不透明度为 100% 的图层使用原生预乘透明度快速合成。舞台把模糊、发光的显示结果栅格化，原始矢量、元件和滤镜参数仍可编辑。可独立合成的二维滤镜组会缓存包含光晕的局部位图。重绘或切回之前的帧时，内容、遮罩、滤镜和视图匹配即可复用。首次绘制、内容变化或缓存被淘汰后需要重新生成。依赖背景混合的组继续完整合成。
  The stage rasterizes blur and glow for display and keeps the source vectors, symbols and filter settings editable. Independent 2D groups can reuse a local bitmap, including the halo, across repaints and frame changes when the artwork, masks, effects and view match. Initial draws, edits and evictions can require a new raster. Backdrop-dependent groups still use full composition.
- 每个舞台渲染器的滤镜位图缓存最多保留 128 项，预算为 32 MiB。每个合成器另有最多 128 项、输入输出合计 32 MiB 的结果缓存。CPU 和 GPU 分别匹配输入像素、区域尺寸、缩放和滤镜参数，边缘采样变化时重新计算。滤镜像素和 CPU 工作缓冲区复用数组池。
  Each stage renderer has a 32 MiB budget for up to 128 filter bitmaps. Each compositor separately caches up to 128 input and output pairs within 32 MiB. CPU and GPU results are matched separately against the exact source pixels, dimensions, scale and filter settings.

基础绘制顶部的模式菜单提供“自由画布 / Free Canvas”和“元件画布 / Symbol Canvas”，勾选项反映实际编辑目标，不再使用“开放／当前”滑块。自由画布用于独立绘制；元件画布返回上次编辑的可复用元件，元件名与模式名在同一入口内轮流显示，过长时来回滚动。切换会结束当前操作并停止播放，不搬移或转换画布内容；重复选择当前模式不会重置编辑状态。

“新建元件… / New Symbol…”菜单始终明确列出两个操作：“新建空白元件 / New Blank Symbol”在命名后创建并进入空白元件；“从选区创建元件 / Create Symbol from Selection”复用 `F8` 命令，在自由画布复制图案并保留原内容，在元件画布沿用嵌套元件转换，保留既有撤销流程。无可用选区时置灰。命名取消不会创建元件。

In Basic Drawing, choose Free Canvas for independent artwork or Symbol Canvas to return to the last edited reusable symbol. Switching never moves artwork. New Symbol… offers New Blank Symbol and Create Symbol from Selection (F8). The latter copies artwork on Free Canvas and uses nested-symbol conversion on Symbol Canvas, preserving the existing undo behavior. Canceling the name dialog creates nothing. Drag reusable symbols from the library, not the mode selector.

2D 舞台批量移动图片时，会在当前绘制帧内复用素材查找结果和遮挡计算缓冲区；多个不相交的可见矩形使用独立裁剪，保持图片透明度、层级和移动原位反馈。每帧结束后释放素材查找索引，后续替换、删除、撤销和切换工程按最新素材绘制。实际帧率仍取决于视口、缩放、可见图片面积和显卡；缩小到全图与放大局部的性能可能不同。

During bulk image movement on the 2D stage, asset lookup results and occlusion buffers are reused within each paint. Disjoint visible rectangles use individual clips while preserving alpha, stacking and origin feedback. The asset index is cleared after each paint so replacements, deletions, Undo and project switches use current assets. Frame rate depends on viewport size, zoom, visible image area and GPU; a full-artwork view can be slower than a zoomed detail view.

普通 2D 图片场景缩放或平移时，未变化的世界坐标高亮遮挡结果会复用；图片位置、可见性、透明度、来源或图层状态变化后重新计算。屏幕线宽和视口裁剪仍按当前缩放更新。较大图片场景在每个绘制帧内统一查询托管目录的文件元数据，下一帧重新校验，不跨帧保留文件有效性判断。

For ordinary 2D bitmap scenes, zooming and panning reuse unchanged world-space highlight occlusion. Position, visibility, opacity, source or layer changes invalidate that result; screen stroke widths and viewport clipping still follow the current zoom. Larger image scenes batch managed-file metadata checks within each paint and validate again on the next frame.

### Vault

点击画布顶部「属性」左侧的 Vault 打开素材库。顶部分类图标与数量、新建／导入、打开／放置按钮共用一行，悬停图标可查看分类名称。下方可搜索、按标签筛选或管理标签。每行高 26 个逻辑像素，左侧显示缩略图和名称，右侧显示帧数、尺寸、SVG 类型或文件夹项目数。元件缩略图显示当前帧内容，图片和 SVG 显示素材原貌；空内容或不可用内容保留状态图标。失效素材显示警告状态，已分配的标签保留颜色标记。卡片具有独立的悬停、选中和键盘焦点反馈；选中行使用轻量强调色底，不绘制整块实色卡片和强调色描边，悬停、选中与键盘焦点仍可清楚区分。底部显示筛选后的素材数量与拖放提示。右上角保留新建／导入和打开／放置操作。文件夹展开、Ctrl／Shift 多选、拖放、悬停预览与右键操作沿用原有行为。颜色与边角随主题及直角／圆角偏好变化。
Hover over a category icon for its name. The top row also shows the count and asset actions. Search and tag controls share the next row. Each 26-pixel asset row shows the thumbnail and name on the left and details on the right. Symbols show their current-frame content, while images and SVGs show their source appearance. Empty or unavailable content retains a status icon. Selected rows use a soft accent tint instead of a solid filled card with an accent outline, while hover, selection and keyboard focus stay distinguishable. The tag icon manages tags for the selected asset; controls follow the theme and corner preference.

图片列表缩略图在后台按当前可见行逐张生成；尚未就绪时先显示图片图标，完成后自动补齐。快速滚动会丢弃已离开视口的待处理请求。小尺寸缩略图使用独立缓存，返回已浏览区域或重新筛选时复用，不占用舞台的原图纹理缓存；更换工程或修改素材后更新。缩略图保留裁剪、翻转、透明度和采样设置。

Image row thumbnails load one at a time in the background for the visible viewport. Pending rows show an image icon and update when ready; fast scrolling discards queued requests that leave the viewport. A separate small-image cache supports return scrolling and filtering without evicting stage textures. Switching projects or editing assets refreshes thumbnails, preserving crop, flip, alpha and sampling settings.

元件、图片与 SVG 素材均可重命名、分配目录及标签，并参与名称／标签筛选。素材列表用 `Ctrl` 追加选择、`Shift` 选择范围，右键已选行保留多选；普通刷新保留多选、展开目录及浏览位置。列表获得焦点时 `F2` 重命名，`Delete` 删除所选。复制、删除、移动目录与设置标签支持整批操作；批量标签窗口明确用勾选结果替换所有选中素材的标签。目录删除只将其素材和子目录提升到父目录，不删除素材；删除素材会先列明实例、放置关键帧及图片背景的影响，确认后作为一次可撤销操作，移除背景仍保留画布尺寸。至少保留一个普通元件。

批量导出时只需选择一次输出目录，使用独立文件名保留已有文件，失败汇总到一个结果窗口。SVG 导出支持元件和 SVG 素材；`.V2DSymbol` 仅支持元件，图片素材不支持这两种导出。包含不兼容类型时，相关批量菜单会禁用并解释原因。

Symbols, images and SVG assets support names, folders and tags. Ctrl adds to the selection, Shift selects a range, and right-clicking a selected row preserves the selection. Refreshes preserve selection and browsing position. With list focus, F2 renames and Delete removes. Duplicate, delete, folder moves and tag assignment operate on the selection; assigning tags replaces the selected assets' assignments. Deleting a folder moves its contents to its parent. Asset deletion explains affected references, supports one Undo and retains canvas dimensions when removing an image background. Batch SVG export accepts symbols and SVG assets; symbol-file export accepts symbols only. Export chooses a folder once, preserves existing files and reports failures together.

点击画布顶部「属性」左侧的 Vault 按钮可开关素材库。素材库从舞台左侧展开，最大化时竖排工具栏随之右移。空间较矮时，可拖动素材库右缘的滚动条查看下方的素材列表。

Click Vault just left of Properties above the canvas to toggle the library. It opens from the left edge of the Stage and shifts the vertical toolbar to the right in maximized windows. In short windows, drag the scrollbar at the right edge of the drawer to reach the asset list.

素材库重新打开时复用未变化的素材列表，仍检查项目变化与当前列表中的文件失效状态。开合动画按实际经过时间推进，重复位置不触发裁剪更新；动画中再次点击可从当前位置反向开合。

Reopening Vault reuses unchanged asset rows while checking project changes and file availability in the current list. The drawer animation follows elapsed time, skips unchanged clipping positions, and reverses from its current position when toggled again.

项目素材列表的操作：

- 单击选择当前行；`Ctrl+单击` 追加或取消单行，`Alt+单击` 仅取消该行；`Shift+单击` 选择可见行范围，`Ctrl+Shift` 追加范围，`Alt+Shift` 取消范围。列表聚焦时 `Ctrl+A` 全选当前可见行（不包含折叠文件夹中的隐藏行），`Shift+方向键` 扩展范围，`Enter` 打开当前素材或展开／折叠文件夹。MC 场景和深度分层目录也可按 `Enter` 展开或收起。右键已选项会保留多选，支持批量操作的命令作用于选中素材。列表聚焦时 `Delete` 针对素材，不会当成舞台删除快捷键。
  Click selects one row; Ctrl-click toggles it, Alt-click removes it, and Shift-click selects a visible range. Ctrl+Shift adds a range and Alt+Shift removes it. With the list focused, Ctrl+A selects visible rows, Shift+arrow extends the range, and Enter opens the current asset or toggles its folder. Enter also toggles MC scene and depth folders. Right-clicking a selected row preserves the selection for supported batch commands. Delete acts on the asset list while it has focus.

- 分类栏包含 `基础元件`、`3D 元件`、`SVG 素材` 和 `图片`。基础元件显示普通可复用绘制元件；3D 元件显示在 3D 场景中通过 `F8` 组合得到的空间元件；两类元件均可打开或拖入场景复用。
- `SVG 素材` 保存工程托管副本，双击、点击放置按钮或拖到舞台会创建共享素材引用。通过 `Import SVG...` 或拖文件直接导入舞台时，也会登记共享素材；同一来源再次放置会使用已有工程内容，不会自动从外部文件更新。原文件移动或删除不影响已导入的工程。
  SVG assets are stored in the project. Library placements share the asset; direct SVG import also registers a shared resource. Reimporting the same source uses the stored project content until an explicit update.
- `图片` 保存位图素材：导入时图片字节会被复制进工程的 `.Vault/Images` 托管目录，源文件随后移动或删除都不影响工程（见 [11. SVG、图片与文本](#11-svg图片与文本)）。点击图片上传图标（导入图片）选择并验证图片，双击、点击使用按钮或拖到舞台会把它作为**一个整体对象**放置，可整体选择、移动、缩放和旋转，并可用 `Break Apart` 转为可局部选择的纹理填色。也可以从资源管理器把图片文件直接拖入素材库的资产列表区域导入素材。
- 图片和 SVG 的右键菜单提供 `从源文件更新`、`替换源文件...` 和 `创建独立副本`。更新会传播到所有引用位置，并保留各放置对象的位置、尺寸、旋转、畸变和动画；验证或读取失败时保留上一次有效内容。独立副本拥有新素材 ID，已有放置不会自动改用副本。可按名称、路径和标签搜索图片与 SVG，两类素材都支持文件夹和标签。
  Images and SVG assets support Update from Source, Replace Source, and Create Independent Copy. Updates preserve placement and animation; failed updates retain the last valid content. An independent copy receives a new asset ID without rebinding existing placements.
- 删除未使用的素材会直接移除库项目；正在使用的素材会列出直接使用位置、受影响的嵌套元件和场景。可选择同类素材替换引用后删除，或删除素材及全部使用位置，默认取消；更新、独立副本和删除均可一次撤销。引用数量按存储的放置对象及各关键帧统计，不等于某一帧可见的实例数量。
  Deleting an asset in use shows its usage locations and affected symbols/scenes. Replace references with an asset of the same type, or delete all uses; Cancel is the default. Updates, independent copies and deletions support a single undo.
- 顶部搜索框与面板背景融合，保留左侧搜索图标，悬停或聚焦时显示输入底色。搜索元件可输入名称、类型、说明或标签名。文字和标签筛选会展开命中路径。搜索框有焦点时按 `Esc` 清空文字，保留标签条件。清除全部筛选后恢复先前展开的目录，原顶部项目仍存在时恢复浏览位置。
  Search by symbol name, type, description or tag. Filters reveal matching folders. Press `Esc` in the search field to clear text while keeping the tag filter. Clearing all filters restores the folder view and the previous top row when available.
- 标签筛选以紧凑下拉框靠左显示，右侧保留小尺寸标签管理按钮；可与文字搜索叠加，进一步缩小结果。默认“全部标签”使用次级文字色，选中具体标签后显示正常文字色。
  Search and tag filters blend into the asset panel at rest and show field surfaces on hover or focus. The compact tag selector keeps the management button on the right; search and tag filtering can be combined.
- 右键素材时会先收起悬停预览；展开 `Set Tags` 后可直接从已有项目标签中勾选或取消勾选，每次选择后子菜单会保持打开，便于连续设置多个标签。
- 选中素材后点击标签管理图标，或右键选择 `Manage Tags...`：新增、重命名、改色或删除项目标签，并为当前素材分配或取消分配标签。删除项目标签会同时从所有素材移除该标签。
- 标签管理器中的 `Add` 会立即创建并分配一个随机颜色的 `New tag`；重名时自动追加序号。选中标签后可直接使用管理器内的 R、G、B 滑杆或数值框调整颜色。
- 标签可使用自定义颜色。已分配标签会以彩色小圆点显示在素材名称右侧；悬停可查看该素材的全部标签。
- 素材行即时显示悬停和选中状态。窄面板中，较长的英文分类名会缩写为 `Basic`、`3D` 或 `SVG`，悬停可查看全名。元件数只统计对应分类可复用的元件，不计自由画布和组。
- 双击对象：进入对应元件。
- 拖到 Scene & Animation：创建场景实例。
- 拖到 Basic Drawing：创建嵌套实例。
- 悬停：稳定预览实际几何和嵌套内容；元件存在多帧时按当前工程 FPS 循环播放，单帧元件保持静态。

标签定义、颜色和每个元件的分配关系会随工程保存与打开，并在编辑器重启恢复时保留。

图片或 SVG 转换为元件时保留内部素材引用；复制元件也继续共享内部素材。拆散元件只解除元件容器，内部图片/SVG 仍引用库素材；SVG 继续 `Break Apart` 成原生路径后才脱离该素材。`.V2DSymbol` 版本 2 携带共享 SVG 依赖，导入其他工程时为这些依赖生成新 ID，旧版元件包仍可读取。
Converting content to a symbol preserves asset references, as does duplicating a symbol. Breaking apart the symbol retains its internal image/SVG references; converting the SVG itself into editable paths detaches those paths. Version 2 symbol packages include shared SVG dependencies with fresh IDs on import.

右键 `Break Apart / 拆散` 可把选中的实例冻结为当前帧普通几何。拆散不会删除源元件；带非 `Normal` 图层混合或启用滤镜的实例不能无损转换为普通矢量时会被拒绝，需先关闭效果再拆散。

## 11. SVG、图片与文本

在主菜单选择 `Import SVG...`，或把单个 `.svg` 文件拖到 Basic Drawing 舞台。导入结果先作为一个整体对象，可选择、移动、变形、复制和保存。导入对象会保留不含扩展名的 SVG 文件名；如果当前元件完全没有绘制内容或嵌套实例，它也会自动改用该文件名。

需要编辑内部内容时，右键选择 `Break Apart`：

- 基础路径、形状和文字优先转换为普通矢量。
- 拆散后的 SVG 矢量与同类型原生矢量使用相同的选择 UI：黑箭头选中普通路径、填色、线条和边界段时显示雪花膜，白箭头保留路径、端点与曲线控制柄。框选多个对象沿用原生多选规则，SVG 的线宽、端帽和转角不会改变选择 UI；高亮只用于编辑提示，不修改实际描边宽度。
- Adobe Animate 等软件使用 `<defs>` 与 `<use>` 引用的基础图形也可拆散为可编辑路径与纯色填充，保留重复放置、嵌套引用、位置变换和绘制顺序；未引用的定义不会生成对象。基础曲线保留 Bézier 控制点，纯色填色与描边分别转换；不支持的渐变与复杂效果会明确报错并保留原 SVG，不进行位图描摹回退。
- 普通实色 SVG 描边保留中心路径、曲线控制点、原始宽度、`butt/round/square` 端帽、`miter/round/bevel` 转角和 miter limit；小于 `1` 的细描边不会被放大。这些属性随保存、撤销、复制和场景组合保留。为保持逐元素的 `fill -> stroke` 顺序，必要时拆分绘制层；非等比缩放或特殊描边仍转换为等价填色轮廓。SVG 本身写成填色的黑色轮廓仍属于填色，不能从文件中恢复不存在的中心线参数。
- 工程保存重开保留 SVG 描边样式、开放 Bézier 路径、隐藏边界段和边界脱离状态；导出的 SVG 画布计入方形端帽与尖角。GDI 软件渲染和扭曲后的矢量描边也保留这些端帽与转角属性，细线按实际宽度交给渲染器栅格化。
- 普通命中和悬停轮廓按遮挡处理，完全被衣服覆盖的下层素体不会参与选择。明确选中仍有可见区域的填色后，边界编辑显示该填色的完整闭合轮廓，覆盖在边缘的描边不会截断控制点。填色工具优先命中可见填色区域；与填色边界重合的 Bézier 描边仍可双向同步控制点——拖动描边的曲率方向柄会带动填色对应边，移动整条描边则不会移动填色。不能确认重合关系的导入轮廓保持独立，不按近似端点强行联动。原始几何保留，移开遮挡后可再次编辑。填色孔洞和半透明覆盖下的路径仍可使用。遮罩、滤镜、非 Normal 混合等复杂合成暂不作为完全遮挡依据。
- `nonzero` 填充和 `<text><tspan>` 字形会转换为等价轮廓，复合孔洞与嵌套文字不会因引擎的偶奇填充规则或空父文本节点而丢失。
- 图片、滤镜、复杂裁切或无法表达的混合效果不进行位图描摹；无法转为原生可编辑几何时，整个拆离操作回滚并保留原对象。
- 每个 SVG 的拆分图层会放入一个独立 Folder，文件夹使用导入时保存的 SVG 文件名；旧工程中没有文件名元数据的 SVG 使用 `SVG`。
- 拆分器会按实际填色区域和描边宽度判断源层是否重叠。互不重叠的显式图层、普通分组或连续绘制区段会合并到同一个 Drawing Layer；存在重叠时只保留维持原绘制前后关系所需的最少层数。
- 新图层统一继承源图层的图层颜色和显示属性；对象原有填色、描边和透明度不会被图层颜色重写。
- 单个零面积或量化后退化的 SVG 部件会被忽略，不会阻止其余有效内容完成拆散。
- 拆散作为一次撤销事务。

机制：未拆散 SVG 保留整体外观，但不开放内部材质和节点。复杂效果轮廓化后在高倍缩放下可能出现轻微像素边缘或颜色分级。

未打散的文本是整体对象。用黑箭头、白箭头、自由变换或扭曲工具单击即可整体选中，框选也以整块文本为单位。`Break Apart`（`Ctrl+B`）将文本转换为矢量轮廓。此后可用框选切分并选中局部轮廓，文字内容和字体属性将无法编辑。

Editable text is a single object. Click it with the Black Arrow, White Arrow, Free Transform, or Distort tool to select the whole object. Marquee selection also treats it as a whole. `Break Apart` (`Ctrl+B`) converts text to vector outlines. You can then use a marquee to cut and select part of the outlines. Text content and font properties are no longer editable.

### 从 Adobe Animate 粘贴 / Paste from Adobe Animate

在 Windows 版 Animate 舞台上选中图形或元件，按 `Ctrl+C`。回到 V2D 的基础绘图或场景二维正视图，选中可见、未锁定的内容层。按 `Ctrl+V` 将选区放在当前视图中心，或按 `Ctrl+Shift+V` 以两边的舞台中心为基准原位粘贴。无需先保存 FLA。`Ctrl+Z` 撤销本次放置，已导入的元件仍可在素材库中复用。

V2D 优先读取 Animate 2024 提供的 `Flash 11 Picture` 数据。支持的矢量图形可继续编辑，嵌套元件保留引用和变换。需要分层才能保留叠放顺序或图层效果时，V2D 会创建「Animate 选区」元件。遇到转换差异时请查看提示。原生数据解析失败时不会自动改贴位图。若来源只提供图片，则按普通图片粘贴。要迁移整段时间轴，请导入 FLA。

Copy a stage selection in Animate for Windows with `Ctrl+C`. Select a visible, unlocked content layer in Basic Drawing or the scene’s 2D front view. Use `Ctrl+V` to center the selection in the current view or `Ctrl+Shift+V` to align the two stage centers. Undo removes the placement and keeps imported symbols in the library.

V2D prefers the `Flash 11 Picture` data supplied by Animate 2024. Supported vectors remain editable, and nested symbols retain their references and transforms. V2D groups split layers in an **Animate Selection** symbol to preserve stacking and effects. Review any conversion warnings. Invalid native data triggers an error without substituting a bitmap. Image-only clipboard data follows the regular image workflow. Import the FLA for a full timeline.

#### 从 Animate 复制帧和图层 / Copy frames and layers from Animate

Windows 上先运行过一次 Animate 2024，再启动 V2D。V2D 会为当前用户安装两个 An 命令。使用 An 默认键盘方案且没有自定义方案时，V2D 会备份 An 设置并选用 V2D 快捷键方案。若 An 已打开，请保持 V2D 运行，保存工作并退出 An，再打开 An。也可以在 An 关闭时重新启动 V2D。

1. 在 An 时间轴上选中一段帧，可跨多层，按 `Ctrl+Shift+F7`（**命令 → V2D - Copy Frames**）。要复制整层，请选中图层名，按 `Ctrl+Shift+F8`（**命令 → V2D - Copy Layers**）。
2. 在 V2D 基本绘图或场景的二维正视图中，把播放头移到起始帧，按 `Ctrl+V` 或在时间轴右键选「粘贴帧」。V2D 在顶部新建图层，按舞台中心对齐，保留帧数并采用目标工程的帧率。播放头前的新增图层为空白。
3. 双击包含遮罩或文件夹的「Animate 时间轴」元件可编辑内部图层。传统补间可能转为可编辑的逐帧状态，原补间曲线不保留。整层复制会带上开头的空白帧，若舞台暂时为空，请查看首个非空关键帧。按 `Ctrl+Z` 一次撤销本次粘贴，已导入的库资源会保留。

An 原有的 `Ctrl+C` 不变。An 自带的「复制帧」「复制图层」在本机测试中只更新 An 内部剪贴板。V2D 命令使用临时文档和系统剪贴板，不保存原工程。已有自定义键盘方案时，直接使用「命令」菜单，或在 An 的「编辑 → 键盘快捷键」中搜索 V2D 自行绑定。切回默认方案后，V2D 不会再次切换。

如需停用自动配置，关闭 V2D 后在其 `settings.json` 中设置 `"AutoConfigureAnimateClipboard": false`。如需卸载，在 An 中切回原键盘方案并退出，移除 `%LOCALAPPDATA%\Adobe\Animate 2024\zh_CN\Configuration` 下的 `V2DTimeline.jsfl` 和 `Commands` 子目录中的两个 `V2D - Copy *.jsfl`，以及自动创建的 `%APPDATA%\Adobe\Animate\2024\Shortcuts\V2D.xml`。按实际语言替换 `zh_CN`。初次切换前的备份为 `Shortcuts` 上级目录中的 `Settings.xml.v2d.bak`。

On Windows, run Animate 2024 at least once, then start V2D. V2D installs two commands for the current user. If Animate uses its default keyboard layout and has no custom presets, V2D backs up Animate settings and selects the V2D preset. If Animate is open, leave V2D running, save your work, quit Animate and reopen it. Alternatively, restart V2D while Animate is closed.

Select a range across one or more layers in Animate and press `Ctrl+Shift+F7` (**Commands → V2D - Copy Frames**). For entire layers, select their names and press `Ctrl+Shift+F8` (**Commands → V2D - Copy Layers**). Existing custom presets are preserved. Use the menu or search for V2D in **Edit → Keyboard Shortcuts** to assign your own keys. V2D respects a later switch back to the default preset.

In Basic Drawing or the scene’s 2D front view, move the playhead to the first destination frame. Press `Ctrl+V` or choose **Paste Frames** on the timeline. New rows appear at the top, aligned to the stage center, with blank frames before the playhead. The frame count is preserved at the destination project’s frame rate. A full layer includes its leading blank frames. Check the first nonblank keyframe if the stage looks empty. Open the **Animate Timeline** symbol to edit folders or masks. Classic tweens may become editable frame states without the original curves. Undo removes the placement and keeps imported library assets.

Animate's original `Ctrl+C` stays unchanged. Its native Copy Frames and Copy Layers kept their data inside Animate in our tests. V2D commands use a temporary document and the system clipboard without saving the original.

To disable automatic setup, close V2D and set `"AutoConfigureAnimateClipboard": false` in its `settings.json`. To uninstall, switch back to your original preset and quit Animate. Remove `V2DTimeline.jsfl` from `%LOCALAPPDATA%\Adobe\Animate 2024\en_US\Configuration`, both `V2D - Copy *.jsfl` files from its `Commands` subfolder and the generated `%APPDATA%\Adobe\Animate\2024\Shortcuts\V2D.xml`. Substitute your locale for `en_US`. The initial settings backup is `Settings.xml.v2d.bak` in the parent folder of `Shortcuts`.

### 导入图片

对象选中或图层内容高亮时，轮廓随对象堆叠关系裁切：上方不透明填色和已确认不透明的位图会遮挡下方轮廓。此规则也适用于矢量形状、路径、线条、文字和 SVG 的高亮框；透明内容和复合填色的孔洞保留可见反馈。遮挡只影响编辑提示，不删除或修改对象几何。

Selection and layer-content highlights follow object stacking: opaque fills and proven opaque bitmaps hide outlines beneath them, including vector, path, line, text and SVG highlights. Transparent content and compound-fill holes preserve visible feedback; clipping affects editor feedback only.

剪贴板图片按像素内容去重（含尺寸、颜色与透明度）：相同图片再次粘贴只新增放置对象，复用 Vault 中已有素材及其导入设置，不重复导入或创建缓存源文件。保存重开后也会检查现有素材；内容发生变化的图片会作为新素材导入。

从截图工具或其他软件复制图片后，在 Basic Drawing（或场景遮罩的绘图层）按 Ctrl+V，可直接粘贴到当前选中的可编辑绘图层。图片中心对齐当前舞台视图的正中心，平移或缩放视图后仍按当前视角定位；时间轴聚焦时也支持。粘贴无需导入设置确认，保留 PNG 剪贴板内容的透明度，图片自动选中，并加入 Vault 的图片分类。Ctrl+Z 撤销此次放置，素材仍可在 Vault 中复用。保存后图片进入工程托管目录；保存前由本地图片缓存保留，支持编辑器重启。文本输入框继续使用文本粘贴；在软件内复制对象或 Cel 后，粘贴优先使用刚复制的内容，直到系统剪贴板被更新。

`Ctrl+C`／`Ctrl+V` 是应用窗口内的统一快捷键，不需要先把焦点移回舞台；文本、数值和下拉编辑仍保留自身的复制粘贴。除 Bitmap 外，可读取 PNG、JPEG/JFIF、GIF、TIFF、BMP 的常见剪贴板字节流／MIME 格式，优先 PNG 以保留透明度；某一格式损坏时会尝试其他可用格式，全部失败时明确提示。GIF／TIFF 按静态图片导入。也支持从资源管理器复制图片文件或 SVG 后粘贴，每次最多 32 个文件、总源文件不超过 256 MiB，并沿用各格式本身的大小／解码预算；不下载网页链接，也不导入其他任意文件。多文件逐个放置、逐个撤销，非整批原子操作。播放、绘制交互或材质编辑忙碌时不执行资源粘贴。系统剪贴板更新后不会误粘贴先前的内部对象／Cel；图片格式、像素预算、文件路径和存储错误均通过原有导入错误提示处理。

`Ctrl+C` / `Ctrl+V` work across the application window while retaining native editor copy/paste. External PNG, JPEG/JFIF, GIF, TIFF and BMP clipboard data and common MIME names are accepted, with PNG alpha preferred and alternate-format fallback. GIF/TIFF import a static image. Explorer file copies can paste images or SVG (up to 32 files and 256 MiB total, subject to per-format limits). Links and arbitrary files are not downloaded/imported. Each file has its own placement undo step. Busy playback/drawing/material edits block resource paste; clipboard changes invalidate stale internal copies. Assets use the existing local cache and managed project save path.

在主菜单选择 `Import Image...`，或在 Vault 的 `图片` 分类中点击添加按钮，可一次多选图片导入素材库；也可把一张或多张图片直接拖到 Basic Drawing 舞台的一个位置放下，或把一批图片拖入素材库的资产列表区域。支持 `PNG`、`JPEG`、`BMP`、`GIF`、`TIFF` 和 `WebP`。

批量导入会先读取有效文件，再统一确认设置，最后写入素材库。默认单批不超过 **50 张**时，成功导入的图片还会一起放到当前舞台视图中心并全部选中，舞台放置支持一次撤销；超过 50 张时仅入库，结束提示中会说明。可在 `Settings → Editing → Operation preferences / 设置 → 编辑 → 操作偏好` 调整“图片导入自动放置上限”（0–1000，0 表示始终仅入库）。数量以确认设置后保留的有效新文件计算，取消大型批次时已完成的少量图片也不会意外自动上台。独立进度窗口分别显示读取／写入阶段的数量与百分比；`Cancel / 取消`、`Esc` 或关闭窗口会停止后续导入并保留已入库素材，取消设置对话框会停止整批导入。重复路径及预览中移除的图片计为跳过，单个文件失败不会阻止后续文件。工程图片素材上限仍为 4096 张。

Image imports add assets to the library. Batches of at most **50** valid new files also place and select all successful images at the current view center with one placement undo step. Larger batches remain in the library. Change the limit (0–1000; 0 means library only) in **Settings → Editing → Operation preferences**. The count is determined after import settings and preview removals; cancelling a large batch does not auto-place its partially completed imports.

在库中用 `Ctrl`／`Shift` 多选图片、SVG 或元件后，可把整组选中项拖到舞台落点，也可使用右键 `Place on Stage / 放置到舞台` 或顶部使用按钮。图片与 SVG 按库中的显示顺序叠放在落点，元件建立引用实例；整个放置操作只需撤销一次，库素材及源文件保留。失效引用、跨工程拖放、循环元件引用和不可编辑的目标会拒绝放置。单项拖放保留原有预览；多项悬停只反馈可放置状态，不提前写入工程。

Ctrl/Shift-select library images, SVG assets or symbols, then drag the selection onto the stage, use **Place on Stage**, or use the top action button. The complete selection is placed at the drop point (view center for commands) with one undo step; library assets and source files remain. Missing references, foreign projects, recursive symbols and unavailable editing targets are rejected. Batch hover reports drop availability without modifying the project.

如果导入图片远大于当前画布，选中舞台上的位图后打开右键菜单，在 `Transform / 变换` 中选择 `Fit Bitmap to Canvas / 位图适应画布`，即可保持比例缩小到画布范围内；操作支持一次撤销。

拖放约定：

- 从主菜单导入或拖入素材库时，只有不超过自动放置上限的批次才会直接放到舞台中心；单张文件拖入舞台仍先导入素材（首次需要确认导入设置），再在落点放置一个位图对象。
- 一次拖入多张图片到舞台时，统一确认新图片的导入设置，复用已入库的图片，并在鼠标落点叠放成功导入和复用的图片，全部选中且支持一次撤销。直接拖入舞台属于主动放置，不受自动放置上限限制；取消批量导入时，已入库的图片保留在素材库。
- 一次拖入多个文件时，共用批量导入窗口确认设置，可按图片单独调整。
- 同一路径的图片（或同一路径的 SVG 链接）不会重复添加；已经导入过的文件直接复用现有素材。
- 同一次拖入必须是同一种素材：图片、`.svg` 或 `.V2DSymbol` 各自一批。混入其它类型时整批拒绝，避免只导入选中内容的一部分。
- 单项拖入舞台时先显示落点预览，预览使用与实际放置相同的解码尺寸和宽高比；悬停期间不会修改工程，松开鼠标才写入。

导入窗口默认显示图片预览、文件名和像素尺寸，透明区域使用棋盘格。普通导入可直接点击 `Import / 导入`，之后在舞台上移动、缩放；编辑已有素材时按钮为 `Apply / 应用`。预览在后台加载，切换图片时显示加载提示；无法读取的预览显示明确提示，不会一直停留在加载状态。批量导入可用左右箭头切换大图，点击 `All images / 全部图片` 展开缩略图网格；首次打开时保留当前大图并显示加载数量，首屏缩略图就绪后再切换，不先展示空黑格。准备期间再次点击可取消切换。网格支持滚轮滚动，删除图片后仍可继续滚动。Ctrl 点击切换多选、Shift 点击范围选择；移除按钮仅在缩略图悬浮或获得键盘焦点时显示，使用细线叉号与主题一致的小按钮底板；点击可移除所选图片（至少保留一张），只移出此次导入，不删除源文件。删除后保留当前图片（若仍在批次中）及滚动位置，剩余缩略图补齐空位。

`Advanced settings / 高级设置` 默认折叠，支持鼠标及键盘展开。展开后使用紧凑两列：首行是显示方式和最大分辨率，第二行是放置比例和保留透明背景；字段标题在输入框上方，说明在悬停标题时显示。底部保留解码尺寸与基础放置尺寸。文件信息、尺寸和说明使用主题辅助文字色，主要操作保持清晰强调。

新导入默认使用 `Automatic / 自动识别`：首先检查原始解码尺寸，宽或高任一边超过 256 像素，一律选择平滑；恰好 256 像素及以内再依据有限采样中的调色板复用、透明度与连续渐变特征选择平滑或像素风。该尺寸上限对自动模式下的每张图片统一生效，包括大尺寸像素作品；可手动选择像素风覆盖整批，不受此上限限制。相邻颜色接近不直接视为平滑过渡，低对比的灰色／同色系像素贴图仍可识别为像素风。连续渐变需要相邻三点同向、近似等步长地变色；交替抖色不算连续渐变。混合批次分别识别，不把第一张的结果强加给其它图片。这是启发式识别，不保证识别所有像素作品，也不单凭尺寸小就判定为像素风。编辑已有素材时保留原显示设置，不自动覆盖。像素风在大图、缩略图和库中弹出预览窗均使用最近邻采样。

预览右下角的编辑图标没有按钮底色，悬停显示 `Edit image / 编辑图片` 提示，点击后直接在原导入窗口内切换到图片编辑页，不再叠加新窗口；窗口位置和尺寸保持不变。编辑页沿用当前显示方式：像素风（含自动识别为像素风）使用最近邻采样，放大、缩小和移动构图时保持像素边缘；平滑模式继续使用平滑插值。拖动四边或四角调整裁剪框，在框内拖动图片调整构图，滚轮或放大／缩小按钮改变图片缩放；图片始终覆盖裁剪框，不会露出空白。拖过对边时停在最小范围，不翻转选区。底部可选择自由、原始比例、1:1、4:3、3:4、16:9 或 9:16；比例锁定后拖边框继续保持比例，最终像素取整可能有 1 像素误差。

编辑工具栏提供 `Flip horizontally / 水平翻转` 和 `Flip vertically / 垂直翻转`，使用镜像图标并高亮当前状态；再次点击恢复，两个方向可以组合。翻转不改变选中的源像素范围与裁剪尺寸，按先裁剪、后镜像的顺序应用于预览和最终导入；原文件不改写。编辑页点击 `Back / 返回` 可回到进入前的导入设置和滚动位置，未确认的编辑不会提交。裁剪和翻转仅作用于当前图片，切换图片后各自保留已确认的编辑，未编辑的图片保持原样；大图、网格缩略图和最终导入均使用各自的裁剪与翻转。显示方式、最大分辨率、透明背景和放置比例仍为整批共用。各图片的编辑设置随项目保存，旧项目缺少翻转字段时默认不翻转。

左右按钮或缩略图切换当前图片时，预览立即请求加载，不等待设置调整的防抖计时；已有缓存直接复用，过期请求取消且不能覆盖当前图片。首次打开仍需要解码时间，设置连续调整仍保留防抖。批量预览到最后一张后，再点击右箭头显示“已经是最后一张”，不会循环跳回第一张。编辑页的“返回”只回到原来的图片预览与设置页，不执行导入；只有在预览设置页主动点击“导入／应用”才提交。

`Precise crop / 精确裁剪` 默认收起，展开可输入当前显示方向下的左侧、顶部、宽度和高度；输入保留比例锁定及当前图片缩放。位置靠近图片边缘时，裁剪尺寸缩小到剩余范围，锁定比例时同时调整另一边。选区聚焦时方向键移动 1 像素，Shift+方向键移动 10 像素；Esc、失去鼠标捕获或窗口失去焦点会取消正在进行的拖动并恢复原选区。`Restore full image / 恢复整图` 清除裁剪与比例锁定，保留翻转方向。点击 `Confirm edits / 确认编辑` 返回导入预览，最后点击导入或应用才提交；编辑页取消仅丢弃本次裁剪和翻转并返回原预览，关闭或取消整个导入窗口不提交编辑。

拖动裁剪框时，图片与裁剪辅助线一起刷新，图片位置与缩放保持稳定；精确数值与选区尺寸仍实时更新。

展开或收起导入高级设置保留滚动位置。裁切 X/Y/宽/高显示 px；选择固定比例后，数值修改宽高继续联动，移动 X/Y 不改变选区尺寸。数值编辑保留已缩放、平移的图片视图，恢复整图才重新适应窗口。

Import advanced settings retain the scroll position. Crop fields show pixels. A selected aspect ratio remains active during numeric edits; moving X/Y preserves crop size. Numeric edits retain the image view, while restoring the full image fits it again.

裁剪保存在素材设置中，原文件与工程托管副本保持完整，可重新编辑并恢复整图。解码分辨率和放置宽高按选区计算；编辑已有素材会更新所有引用，按裁剪宽高变化比例调整对象尺寸，保留中心位置。批量导入将同一相对区域应用于所有图片，裁剪窗口会提示。现有对象的擦除范围继续相对于裁剪后的图片，裁剪不是逐对象的擦除操作。

| 设置 | 说明 |
| --- | --- |
| `Image display / 显示方式` | 自动识别逐张建议显示方式；可手动覆盖为平滑（照片和插画）或像素风（最近邻采样，保留硬像素边缘）。 |
| `Maximum resolution / 最大分辨率` | 解码最长边上限，默认 `8192`；只缩小、不放大，保留源文件，不改变已有对象大小。 |
| `Keep transparent background / 保留透明背景` | 默认保留透明通道；取消后丢弃透明度，不等于铺白底。 |
| `Placement scale / 放置比例` | `100%` 保持当前导入比例；修改后按比例调整所有使用此素材的对象，保留各自的自定义大小。比例映射到旧整数参数，以换算后的宽高为准。 |

底部显示解码尺寸与基础放置宽高。折叠不会修改参数。未显示的旧二次幂、三线性、压缩、读写、Mipmaps、精确锚点数据继续保留；旧二次幂设置会提示。源图仍受每边 `8192` 像素等读取预算限制。

导入后的行为：

- 图片字节会被复制进工程的 `.Vault/Images` 托管目录，源文件之后移动或删除都不影响工程渲染与打开；`SourcePath` 只作为诊断信息和 `重新定位...` 的目标保留。相同内容的图片共用同一份解码结果。
- 放置结果是**一个整体位图对象**：可整体选择、移动、缩放、旋转，可复制粘贴并随工程保存；可用 `Break Apart` 转为纹理填色，再用框选或套索切分局部。
- 点击图片后，右侧监视器显示该图片的来源、像素尺寸与导入设置，并可打开导入设置对话框；不同图片素材分别保存设置，同一素材的多个放置对象共用其导入设置。
- 图片在 `Free Transform` 中的任意变形缩放遵循操作偏好「使用 Shift 启用等比缩放」：默认开启，此时默认自由缩放、按住 `Shift` 等比缩放；关闭后默认等比、按住 `Shift` 自由缩放，与矢量对象、文本和导入 SVG 一致。复制粘贴保留当前尺寸和擦除结果，排列命令与图层顺序同样作用于图片。
- 选择工具直接拖动未扭曲图片的四角手柄时始终保持原始宽高比，并固定相对角位置；这条规则独立于自由变换工具的 `Shift` 操作偏好。扭曲后的图片继续使用实际边界和 `Free Transform` 流程。
- 橡皮擦启用擦除填色时，可擦除图片的局部区域。擦除位置变透明，保留区域维持原图颜色；每个放置对象独立保存擦除范围，不修改原始图片或同一素材的其它放置对象，支持撤销和工程保存。
- 位图属于**整体对象**，没有可编辑的顶点几何：未扭曲时，选择工具显示整体包围框和四角缩放手柄；扭曲后按实际边界显示选择轮廓，缩放和旋转使用 `Free Transform`。选择工具不显示填色边界的锚点和贝塞尔控制柄。使用 `Distort` 可拖动图片的扭曲包络及贝塞尔控制柄，预览实时显示，松手提交；支持撤销和工程保存。扭曲只影响该放置对象，保留图片透明度，不修改共享素材或其它放置对象。自由变换仍提供整体移动、缩放和旋转，不提供倾斜手柄。导入的 SVG、文本与未拆散的混色笔画同样按整体对象处理。
- 位图以小于源分辨率绘制时（默认 `100` PPI 导入在 100% 缩放下约为源分辨率的四分之一），会改用按高质量滤波预先生成的缩小副本采样，而不是直接用全分辨率源做双线性缩小，从而消除旋转后的边缘锯齿。这实现了导入设置中 `Generate mipmaps` 所承诺的缩小行为；`Point`（点采样）过滤模式保持最近邻，不走这条路径。
- 右键素材可打开 `Import Settings...` 调整显示方式、解码分辨率、透明背景和放置比例；只有比例改变时才更新已有对象尺寸。
- 原始源文件移动或改名不影响工程托管的图片；只有托管副本不可用时素材行才标记缺失。右键选择 `替换源文件...` 可指定新的有效图片，素材 ID、放置变换和动画保持不变。
- 删除图片素材前会显示使用范围，可替换引用或明确删除所有使用位置，作为一次撤销事务。

### 导出单个元件为 SVG

在 Vault 元件上右键选择 `Export SVG...`，或在舞台右键的 `Symbol / 元件` 组中选择 `Export Symbol as SVG...`，可把当前元件导出为独立的 `.svg` 文件。舞台右键导出的是当前元件。

- 导出范围只包含当前帧实际可见的内容：隐藏图层、父级文件夹被隐藏的图层、文件夹图层和遮罩图层本身都不会写入；被遮罩的绘制图层会生成对应的 SVG `mask` 后裁切输出。
- 导出会包含二维嵌套元件在所选帧的内容，并保留元件自身的坐标。当前编辑元件使用播放头所在帧；其他元件会查找第一个有本地图形或可见引用实例曝光的帧。嵌套几何遮罩保留曲线、孔洞和内外遮罩交集；普通文件夹与图层透明度分别应用一次。应用内重新导入这些 SVG 时也会应用几何遮罩。
- 含空间姿态的引用元件、启用滤镜的引用组合、隔离文件夹混合或 Invert 混合无法由当前导出器保真表示，会拒绝导出。位图对象的 SVG 输出仍为占位图形；需要保留图片与可编辑数据时使用工程或 `.V2DSymbol`。

- SVG 画布按实际导出的图元范围收紧，计入描边、旋转和遮罩覆盖范围；显式像素尺寸按 `25 vu = 1 px` 换算。重新导入时不会再将整个工作区的透明空白算进对象边界。旧版已导出的 SVG 文件需从原元件重新导出；重启软件不会改写旧文件。
- 图层顺序按舞台绘制顺序写入：更高索引的图层在下方，因此先出现在文档中，索引 `0` 的图层最后绘制并位于最上方；同一图层内按对象叠放顺序排列。
- 图层混合模式会映射为等效的 CSS `mix-blend-mode`；没有标准等价模式的混合模式退回普通绘制。
- 导出的是普通 SVG，不包含 `.Vault` 内部的可逆场景元数据，因此不能替代工程存储，也不能再次导入还原为可编辑元件。需要可再次导入的元件文件请使用下一节的 `.V2DSymbol`。

Nested 2D symbols are exported at the selected frame in their authored coordinates. Inactive symbols select the first frame containing local geometry or a visible instance exposure. Geometric SVG masks retain curves, holes and nested intersections; layer and normal-folder opacity apply once each. Spatial instances, filtered compositions, isolated folder blends and Invert are rejected. Bitmap objects still export as placeholders; use the project or `.V2DSymbol` to preserve image assets.

### 导出与导入元件文件（.V2DSymbol）

在 Vault 元件上右键选择 `Export Symbol File...`，或在舞台右键的 `Symbol / 元件` 组中选择 `Export Symbol File...`，可把元件导出为单个 `.V2DSymbol` 文件；舞台右键导出的是当前元件。通过同一组的 `Import Symbol File...` 可把该文件导入当前工程。

也可以从资源管理器将一个或多个 `.V2DSymbol` 文件拖入素材库的资产列表区域，直接导入当前工程；扩展名不区分大小写，请勿混入其它类型的文件或文件夹。多文件按顺序独立导入，失败文件会显示提示，不影响其它文件继续导入；最后成功导入的根元件会被选中。导入仍按包内记录恢复目录和标签，不会根据鼠标落点改变元件目录。图片与 `.svg` 文件也可用同样的方式拖入，会分别按图片素材和共享 SVG 素材导入；但同一次拖入不能混合不同种类。

第 3 版元件包携带嵌套元件引用的全部图片原始字节与导入设置；同一图片素材只保存一次。导入时复用目标工程中内容和导入设置相同的图片，缺少的图片分配新 ID。擦除轮廓仍随各自图形保留，保存重开不依赖发送方路径。无图片的旧包继续兼容；旧包若缺少图片数据会报错，需从源工程重新导出。新包需要支持第 3 版的软件。 Version 3 includes image bytes, import settings and erased contours across nested symbols. Import reuses matching images and assigns fresh IDs to new images. Older vector-only packages remain readable; old packages missing image payloads must be exported again. Version 3 requires a compatible editor.

从 Vault 或 Codex / MCP 删除元件支持撤销与重做：恢复原元件及其场景／嵌套实例和时间轴，并保留删除前的编辑历史；至少保留一个普通元件。 Symbol deletion from Vault or Codex/MCP supports Undo/Redo, restores placements and timelines and retains earlier edit history. One regular symbol must remain.

`.V2DSymbol` 是自包含的可逆元件包：文件使用 Brotli 无损压缩 UTF-8 JSON，几何、图层、Cel 曝光、关键帧和实例状态均无损保存，导入后可继续作为可编辑元件使用。

- 导出会写入完整的依赖闭包：除所选元件外，它嵌套引用的所有元件及其时间轴都会一并打包，因此导入方无需预先拥有这些元件。导出时仍显示实例但引用的元件已不存在时，该悬空引用会被跳过。
- 元件的标签会随文件保存：标签名称与颜色都会写入；导入时按名称合并，已存在的同名标签保留工程中的原 ID 与颜色，只有新的标签才使用文件中的颜色，不会覆盖工程已有标签。
- 元件在库中的路径会随文件保存：导入时按路径重建目录链，复用到已存在同路径的目录，因此重复导入不会不断产生同名目录。
- 导入的元件一律分配新的 ID，不与现有元件或实例发生绑定；同一文件重复导入会得到相互独立的副本。重名元件会自动追加序号区分。
- 导入前会完整校验并预先解析包内容：不支持的版本、重复或悬空的元件引用、递归嵌套、非法目录路径、以及越界的图层/时间轴元数据都会被拒绝，此时工程不会被修改。
- 若在写入元件过程中失败，本次导入已创建的元件会被移除，不会留下部分导入的元件；目录与标签为新增型元数据，可能保留但不会错误关联到其它元件。

### 后期 / Post

左上角按 **场景、镜头、媒体、文本、音频** 分类。点击场景或镜头即可切换。媒体包含工程图片和本次打开工程期间添加的视频引用，点击图片可预览，视频使用系统播放器打开，仅供参考。文本列出当前场景直接绘制的文字，可跳转到成片中对应的起始帧。导入按钮右侧可切换列表和网格、按分类筛选、按名称排序。

**音频** 支持多选导入或拖入 WAV、MP3、FLAC、OGG、M4A、AAC 文件。压缩音频需 FFmpeg。素材卡片显示波形、时长和文件名。点击卡片将完整音频添加到播放头，遇到重叠会新建音轨。通过素材区导入的音频随工程保存，即使删掉最后一个片段也能再次使用。右键可移除闲置素材。直接拖入音轨或用时间轴的导入按钮可立即放置片段。切到 **镜头** 可选相机。

中间显示场景名和时间码，点击预览区右下角的播放图标可播放或暂停，点击全屏图标可进入全屏，按 `Esc` 返回。右侧检查器可以折叠场景参数和音轨参数，选择音轨后可输入 0–200% 的音量，切换静音或独奏。下方时间轴横跨窗口，拖动上边缘调整高度。切回场景时恢复原面板布局。

在顶部选择 **后期**，拖动秒标尺浏览成片。编辑嵌套元件或区块时先返回场景。V1 引用原场景的画面，含有补间的区间显示“补间动画”。选中片段后，检查器显示原始帧范围和成片帧范围。后期剪辑随工程保存。切回 **场景与动画** 时恢复原播放头，原关键帧和补间仍可编辑。音频由两个工作区共用，调整音频会在两边生效。

后期播放时，同一曝光内的静态地形可复用已组合的画面内容，镜头按自己的时间轨更新。支持 GPU 直接显示的二维镜头会在预览区直接输出画面。 / During Post playback, static terrain can reuse its composition across a held exposure while the camera follows its own track. Supported 2D shots render directly to the preview on the GPU.

点击选中场景、镜头或音频片段，拖中间移动，拖两端裁切。把播放头移到片段内部，用分割按钮或 `Ctrl+B` 分割。`Q` 删除播放头左侧，`W` 删除右侧，其他片段保留原位置。用 `Ctrl+C` 复制或 `Ctrl+X` 剪切，定位到空白处后按 `Ctrl+V` 粘贴，`Delete` 删除。单轨片段需避开重叠，移动或删除可以留下空隙。可撤销或重做。**还原画面与镜头** 恢复整段原场景和跟随画面的镜头。

镜头默认跟随 V1，首次单独剪辑镜头后独立计时。左侧可切换当前相机，整条镜头轨共用所选相机。展开的微动、2D 视差行随镜头一起剪辑，视差显示播放头处或片段起点的状态。画面空隙预览为黑色，镜头空隙使用场景画布。从后期导出使用成片时间，时长取画面与音频结束位置的较大值。从场景导出使用原始动画时间。

V1 是场景轨，A1、A2 等是音轨。片段上方显示源文件名，下方显示波形。点击轨头的扬声器切换静音，点击耳机切换独奏。工具栏可以切换帧网格、添加音轨、导入、打开配音编辑器、切分和删除片段。帧网格仅控制显示，放大可看清逐帧分隔。音频可拖入下方音轨区，拖动片段中间移动或换轨，拖动两端裁切。选中音轨后可静音、独奏，或用音量 **− / +** 每次调整 5 个百分点。

后期时间轴工具栏左侧集中撤销与剪辑操作，右侧是音轨操作和缩放控件。拖动最右侧的滑杆、点击两端的放大镜，或使用 `Ctrl + 滚轮`，可调整每秒在轨道上占用的宽度。缩放时优先以播放头为中心，播放头在屏幕外时以可见区域中心为准。滚轮上下浏览轨道，`Shift + 滚轮` 横向滚动。

Select **Post** and scrub the seconds ruler. Return from nested symbol or chunk editing first. V1 references the source scene. Clips covering a tween show a Tween label. Select a clip to compare source and output frame ranges in the inspector. The project stores the edits. Returning to **Scene & Animation** restores the original playhead and keeps the original keys and tweens editable. Both workspaces share audio edits.

Select a scene, camera or audio clip. Drag the middle to move it or either edge to trim. Position the playhead inside the clip and use the split button or `Ctrl+B` to split. Press `Q` to trim away the left side or `W` to trim away the right side. Other clips stay in place. Use `Ctrl+C` to copy, `Ctrl+X` to cut, `Ctrl+V` to paste into a free range, and `Delete` to remove. Clips on a track can have gaps. Undo and redo are available. **Restore picture and camera** restores the full source and links camera timing to V1.

Camera timing follows V1 until you edit the camera track separately. The entire track uses the camera selected on the left. Expand the camera for micro motion and 2D parallax. These rows move with the camera and show parallax at the playhead or clip start. Picture gaps preview as black. Camera gaps use the scene canvas. Export from Post to use the edited sequence through the end of the picture or audio, whichever is later. Export from Scene & Animation for the original animation timing.

Use **Scene**, **Camera**, **Media**, **Text** and **Audio** to browse the bin. Switch between list and grid, filter by category-specific criteria or sort by name. Media previews project images and opens session-only video references in the system player. Text jumps to the first matching start frame in the edit for text drawn directly in the scene.

In **Audio**, import or drop one or more WAV, MP3, FLAC, OGG, M4A or AAC files. Compressed formats require FFmpeg. Cards show waveform, duration and filename. Click a card to add the full source at the playhead. Overlap creates a new track. Media imports stay in the project after the last clip is removed. Right-click to remove unused media. Drop files directly onto a track for immediate placement. Switch to **Camera** to select a camera.

The center shows the scene name, timecode and playback controls. Use the full-screen button beside Play and press `Esc` to return. The inspector on the right has collapsible scene and track sections. Set the selected track's volume from 0–200% or toggle mute and solo. Drag the top edge of the full-width timeline to resize it. Returning to the scene restores the previous panel layout.

V1 shows the scene. Audio tracks A1, A2 and so on show filenames above waveforms. Click the speaker in a track header to mute or the headphones to solo. Drop audio into the audio area, move clips between tracks, trim their edges or split at the playhead. Use the toolbar to open the dubbing editor, mute, solo or adjust the selected track volume in five-point steps.

The Post timeline groups history and editing tools on the left, with audio and zoom controls on the right. Drag the slider at the far right, click either magnifier or use `Ctrl + wheel` to adjust the width of each second. Zoom centers on the playhead when visible and on the middle of the view otherwise. Scroll vertically with the wheel or horizontally with `Shift + wheel`.

### 多轨配音 / Multitrack dubbing

在 **场景与动画 → 全部** 或普通图层分组中，音轨显示在动画图层下方，与帧格共用播放头、帧宽和横向滚动条。已有配音的场景打开时会显示波形。点击右上角的 **波形** 图标可展开或收起音轨，收起后声音仍会播放。元件绘制和单独的镜头分组不显示这排按钮。

| 时间轴图标 | 操作 |
| --- | --- |
| 音符加号、音符向下箭头 | 新建音轨、在当前帧直接导入音频。多选文件会对齐同一帧。 |
| 麦克风 | 打开配音编辑器，保留所选轨道、片段和播放头位置。点击编辑器中的 **录音** 才会开始采集。 |
| 剪刀、垃圾桶 | 在播放头处切分选中片段、删除选中片段。窄窗口可双击音轨打开编辑器使用这些命令。 |
| 轨道左侧的扬声器、耳机 | 切换该轨静音、独奏。静音优先。 |

单击波形定位画面，拖动空白处浏览帧。拖动片段中部可移动或换轨，拖动两端可裁切，按 `Esc` 取消拖动。同轨片段不能重叠。音轨区域获得焦点后，上下键换轨，左右键逐帧定位，空格播放或停止，`M` 静音，`S` 独奏，`Delete` 删除选中片段。滚轮切换可见音轨，`Shift` 加滚轮横向滚动。时间轴上的修改立即生效，可用 `Ctrl+Z` 和 `Ctrl+Y` 撤销与重做。暗化的尾部超出场景时长，如需播放完整配音，请将动画延长到片段结束处。

**从资源管理器拖入音频**。把文件拖到场景时间轴的帧格或标尺上，按黄色竖线和帧号确定起点，松手即可新建并展开音轨。已有音轨时，拖到波形区可指定轨道和起始帧，拖到左侧轨道名称上则从播放头开始。配音编辑器也支持拖入，拖到空白行会新建音轨。拖入多个文件时，每个文件从同一帧开始，重叠的片段自动分轨。一次撤销可移除整批导入。混入不支持的文件会拒绝整批拖放，解码失败或取消导入时不会留下部分片段。源文件保持原样。

选择 **控制 → 配音与音轨编辑器…**。每个场景有独立的音轨。普通绘制工作区会切到场景，正在编辑嵌套元件时请先回到场景时间轴。

1. 在时间尺或波形上单击定位，舞台会跟随显示对应帧。按 `Home` 回到开头，左右方向键逐帧移动，空格播放或停止。用 `+`、`−` 或 `Ctrl + 滚轮` 缩放时间尺。
2. 选择音轨并点击 **录音**，使用 Windows 默认麦克风从当前位置录制。点击 **结束录音** 保留片段。需要听着已有配音录制时，先打开 **录音时播放已有音轨**，建议戴耳机。默认关闭此选项。
3. 也可以用 **导入音频…** 一次选择多个文件。各文件从同一位置开始，录音或导入与当前轨道上的片段重叠时会新建音轨。可直接读取单声道或双声道 WAV，支持 8、16、24、32 位整数 PCM 和 32 位浮点。MP3、FLAC、OGG、M4A、AAC 使用与视频导出相同的 FFmpeg。未找到时，请在弹窗中选择 `ffmpeg.exe`。
4. 拖动片段主体可移动或换轨，拖动两端可裁切。选中片段后在内部定位，再点击 **切分**。同一轨道的片段不能重叠。切分和裁切保留原始音源。选择轨道可重命名、调整音量（0–200%）、静音或独奏。可以独奏多条轨道，静音优先。
5. 编辑时可用 `Ctrl+Z` 和 `Ctrl+Y` 撤销与重做。点击 **应用** 将本次编辑作为一项可撤销操作写入场景，再保存工程。选择 **取消** 并确认放弃会丢弃本次录音与编辑。音频随工程保存，文件夹工程的音源位于 `.Vault/Audio`。旧工程默认没有音轨，保存了音轨的工程需使用支持配音的版本打开。

场景播放和循环使用当前混音。**导出 WAV…** 从时间零点导出到最后一个片段结束。音频不会延长动画。导出场景视频时仅混入所选帧范围内的可听片段，MP4 使用 AAC，WebM 使用 libopus。动态 WebP、PNG 序列和单元件导出不带配音。

配音使用 44.1 kHz、16 位单声道 PCM。每个场景最多 64 条音轨、4,096 个片段、30 分钟和 256 MiB 音源。单个音源解码后最多 32 MiB，约 6 分 20 秒。录音到达容量或时间上限时自动停止。片段位置按时间保存，修改项目帧率后请重新检查对白与画面的同步。

In **Scene & Animation**, the **All** and layer group tabs show audio below the animation layers. The waveform shares the animation playhead, frame width and horizontal scroll bar. Click the **waveform** icon to show or hide tracks without muting playback. Use the **note with a plus** to add a track and the **note with a down arrow** to import audio at the current frame. The **microphone** opens the dubbing editor at the current selection. Recording starts only when you click **Record**. The **scissors** split the selected clip at the playhead and the **trash can** deletes it. Double-click a track to reach the full editor on a narrow screen. The speaker and headphones toggle mute and solo per track. These controls are hidden while editing symbols or viewing the camera-only tab.

Click a waveform to seek, drag empty space to scrub, drag a clip to move it or change tracks, and drag its ends to trim. Press `Esc` to cancel a drag. With the audio area focused, use Up and Down to select tracks, Left and Right to step through frames, Space to play or stop, `M` to mute, `S` to solo, and `Delete` to remove the selected clip. Scroll vertically through tracks or hold Shift to scroll horizontally. Timeline edits apply immediately and support `Ctrl+Z` and `Ctrl+Y`. A dimmed tail extends beyond the scene. Extend the animation to include it in playback.

**Drag audio files from File Explorer** onto the scene grid or ruler to create and reveal a new track at the highlighted frame. Drop onto a waveform row to choose the track and start frame, or onto its name to start at the playhead. In the dubbing editor, drop onto an empty row to create a track. Multiple files start together and overlapping clips go on separate tracks. One undo removes the batch. Unsupported files reject the entire drop. A canceled or failed import leaves the audio unchanged. Original files stay in place.

Choose **Control → Dubbing and Audio Tracks…** on the scene timeline. Click the ruler or a waveform to preview the corresponding frame. Use `Home`, the arrow keys and Space to navigate and play. Click **Record** to capture the default Windows microphone and **End take** to keep the clip. Enable **Play existing tracks while recording** to hear the mix through headphones. This option starts off.

**Import audio…** places all selected files at the playhead. Overlapping takes or imports create additional tracks. Mono and stereo PCM or 32-bit float WAV files open directly. MP3, FLAC, OGG, M4A and AAC use the same FFmpeg as video export. Choose `ffmpeg.exe` if prompted. Drag clips between tracks or along the ruler, trim either edge, or **Split** at the playhead. Clips on one track cannot overlap. Each track has a name, volume, mute and solo. Mute takes priority over solo. Use `Ctrl+Z` and `Ctrl+Y` while editing. **Apply** commits one undoable edit. Save the project to keep the source audio. Projects containing tracks require an audio-aware version of V2D.

Scene playback follows the mix. **Export WAV…** includes the full timeline through the last clip. MP4 (AAC) and WebM (libopus) include audible scene audio in the selected frame range. Clips do not extend the animation. Symbol exports, PNG sequences and animated WebP are silent. Audio uses 44.1 kHz, 16-bit mono PCM. Each scene allows 64 tracks, 4,096 clips, 30 minutes and 256 MiB of source audio. Each decoded source can occupy up to 32 MiB (about 6 minutes 20 seconds). Recording stops at the applicable limit. Check synchronization after a frame-rate change.

### V2D Player 快速预览与逐帧预渲染 / Quick preview and pre-rendering

按 **Ctrl+Enter** 直接在内置 V2D Player 中快速预览全片，默认分辨率为 720p。编辑文字时该快捷键仍用于提交文字。点击右上角设置旁的三角形，在弹窗顶部切换预览方式，再选择取景、帧范围、分辨率和画布背景。底部汇总输出帧数、时长和目标帧率。**Ctrl+Shift+Enter** 打开设置并填入当前播放范围。

- **快速预览** 从工程快照按需绘制画面，首帧准备好后开始播放，无需先生成整片图片。大工程仍需时间准备快照、素材和配音。
- **逐帧预渲染** 先将全部画面写入临时无损缓存，再播放。适合实时绘制卡顿的场景。关闭播放器后清理临时帧。磁盘空间有限时可选择较短的区间或 480p。两种方式均无需 FFmpeg。

场景优先使用当前镜头。只有一个可用镜头时自动选用它，多个镜头均未选中时使用画布。后期工作区沿用后期镜头。画布按项目帧率播放，镜头按自己的帧率采样。起止帧仍按项目时间轴填写。例如 30 FPS 项目的第 0 至 59 帧在 60 FPS 镜头下生成 120 个画面，时长仍为 2 秒。

Windows 启用任务栏按钮合并时，**V2D Player** 与编辑器共用一个任务栏图标。把鼠标悬停在引擎图标上，选择带胶片图标的播放器缩略图即可切换窗口。最小化后，逐帧预渲染会继续，你可以回到编辑器工作。若完成时窗口仍在最小化，恢复播放器后会从第一帧开始播放。渲染中关闭窗口会取消本次预览。再次按 **Ctrl+Enter** 或点击预览按钮可回到已有窗口。要查看后续编辑的效果，请关闭旧预览后重新打开。

播放器标题栏显示预览方式和分辨率。底栏显示当前画面序号和总数，并将实测帧率与目标帧率并排显示。播放约一秒后开始显示实测值，按窗口每秒绘制的新帧数计算，同一帧重复重绘只计一次。绘制或解码跟不上时可能跳帧。底栏右侧的循环图标可切换循环播放。

空格暂停或继续，左右方向键逐帧查看，拖动进度条会暂停。按 **F11** 或双击画面切换全屏。**Esc** 先退出全屏，再关闭播放器。预览使用选定区间的场景配音，不移动编辑器播放头。

Press **Ctrl+Enter** to start a 720p quick preview of the entire animation in V2D Player. While editing text, the shortcut still commits text. Click the triangle beside Settings, select the preview mode at the top, then choose framing, range, resolution and background. The footer shows the output frame count, duration and target FPS. **Ctrl+Shift+Enter** opens these settings with the current playback range.

- **Quick preview** draws frames on demand from a project snapshot. Playback starts when the first frame is ready. Large projects may need time to prepare assets and audio.
- **Pre-render frames** writes all frames to a temporary lossless cache before playback. Try this if live drawing stutters. Closing the player clears these files. Choose a shorter range or 480p to reduce disk usage. Neither mode requires FFmpeg.

Scene preview uses the active camera or the only available camera. With multiple cameras and no selection it uses the canvas. Post uses its own camera selection. The canvas follows project FPS and cameras follow their own rates. Enter ranges in project frames. Frames 0–59 at 30 FPS produce 120 samples with a 60 FPS camera and still last two seconds.

When Windows combines taskbar buttons, **V2D Player** and the editor share one taskbar button. Hover over the engine icon and choose the player thumbnail with the filmstrip icon. You can minimize it and keep editing while frames render. If rendering finishes while minimized, restore the player to start playback at the first frame. Closing the window during rendering cancels the preview. Press **Ctrl+Enter** or click Preview again to return to the existing window. Close it and start a new preview to see later edits.

The title bar shows the preview mode and resolution. The bottom bar shows the current sample number, total and measured FPS alongside target FPS. Measurement starts displaying after about one second of playback and counts new frames painted per second, ignoring repeated paints of the same frame. Slow drawing or decoding may skip samples. Use the loop icon on the right to toggle repeating playback.

Space pauses or resumes. Left and Right step through samples. Seeking pauses playback. Press **F11** or double-click the picture to toggle full screen. **Esc** exits full screen first, then closes the player. Preview uses the scene mix for the selected range and leaves the editor playhead in place.

### 导出动画 / Export Animation

从 **文件 → 导出动画…** 导出当前场景或基础绘制工作区中的当前元件。**输出设置** 包含格式、分辨率、帧率和编码质量。分辨率默认选 1080p，也可以选取景尺寸、720p、2K（1440p）、4K（2160p）或自定义宽高。预设按取景比例装入对应尺寸，选项和底部状态栏都会显示实际像素。例如，16:9 镜头的 2K 输出为 2560 × 1440。

先在 **取景与帧范围** 中选择画布或场景镜头，再设置起始帧、结束帧及画布背景开关。选择镜头时，视频和动态 WebP 的导出帧率默认使用该镜头的补间帧率。选择画布时默认使用项目播放帧率。可手动修改导出帧率，程序会按选定范围的项目播放时长换算输出帧数，并在每个输出时刻计算镜头取景。比如 30 FPS 项目的 30 帧范围以 60 FPS 导出时，会生成 60 帧，其中包含时间轴帧之间的镜头补间。自定义宽高与取景比例不同时，画面会居中并等比例缩放。

画布取景按工程画布边界裁切。导出沿用位图素材和背景图片各自的采样设置。MP4 和 WebM 编码会对色度降采样。需要保留渲染帧颜色时，选择 PNG 序列或无损动态 WebP。

二维镜头导出会在 Direct2D 支持的场景中按区块绘制 Minecraft 地形，让相邻方块在缩放时保持贴合。场景中的元件可以保留颜色变换。

- **MP4（H.264 High，8 位 4:2:0）** 是默认格式，便于在手机上播放。宽度和高度需为偶数。较小文件、标准和高画质分别使用 CRF 22、18 和 14，默认高画质。
- **WebM（VP9）** 可用于网页播放，三个编码质量分别使用 CRF 35、26 和 17，默认高画质。MP4 和 WebM 以黑色填充透明区域及留边。
- **动态 WebP** 循环播放并保留透明区域，三个有损档的编码质量分别为 65、80 和 95，默认高画质。Minecraft 方块等像素素材可选 **无损（像素画）**，以保留渲染帧的颜色和透明度。
- **PNG 序列** 默认去掉画布背景，保留 Alpha 透明度，隐藏帧率和编码质量设置。在所选的上级文件夹下新建独立文件夹，按时间轴帧号生成 `frame_000000.png` 等文件。PNG 序列可直接导出。

同名视频被播放器占用或无法覆盖时，导出会把已经编码好的视频保存为同一目录下带编号的副本，例如「樱花 (2).mp4」，并在完成弹窗显示实际路径。

MP4、WebM 和动态 WebP 需要包含 `libx264`、`libvpx-vp9` 和 `libwebp_anim` 的 FFmpeg。引擎会在程序目录、`%LOCALAPPDATA%\Vector2DAnimationEngine\Tools` 和 `PATH` 中查找 `ffmpeg.exe`。弹窗底部会显示导出按钮置灰的原因。缺少 FFmpeg 时，可以点击 **选择 FFmpeg…** 指定程序。导出在后台逐帧处理，弹窗会持续显示进度和取消按钮。导出后会显示保存路径。取消导出会清理未完成的输出。

## 12. 保存、打开与工程结构

主菜单和右键菜单采用统一的圆角外框、柔和悬停底色和淡色快捷键提示。参数下拉列表采用相同配色的圆角选中底色，长列表最多展开八行，其余选项可滚动选择。`File / 文件` 包含新建、打开、保存、另存为、重命名、动画导出与画布设置。`Insert / 插入` 包含视觉转换桥、SVG 与图片入口。`Control / 控制` 包含播放、停止和配音。设置位于 `Edit / 编辑`，更新公告与鸣谢位于 `Help / 帮助`。子菜单显示当前方案的快捷键。

参数下拉列表使用居中的内缩选中底色；焦点提示遵循系统键盘提示状态，使用短下划线，不在鼠标悬浮的选项外叠加矩形边框。

Parameter dropdowns use centered inset selection fills. Focus cues follow the system keyboard-cue state and use a short underline instead of an extra rectangular outline around hovered options.

| 菜单项 | 快捷键 / 说明 |
| --- | --- |
| `New` | `Ctrl+N` |
| `File → Open` | `Ctrl+O`，支持 V2D 工程、.fla、.xfl、DOMDocument.xml 和视觉桥 manifest.json |
| `Control → Dubbing and Audio Tracks…` | 为当前场景录制、编辑与混合多条音轨 |
| `Create Flash Visual Bridge...` | 生成 Adobe Animate 逐帧 SVG 转换脚本，用于直接导入不能表示的画面内容 |
| `Import SVG...` | 仅在可绘制上下文（Basic Drawing，或 Scene Mask 编辑面）中可用 |
| `Import Image...` | 同上；可多选导入图片素材库，通过 Vault 使用或拖到舞台后作为整体位图对象放置 |
| `Save` | `Ctrl+S` |
| `Save As` | `Ctrl+Shift+S` |
| `Settings...` | 语言、主题、操作偏好、快捷键与 Codex / MCP 接口，见[设置与快捷键](#13-设置与快捷键) |
| `Help → Release Notes...` | 更新日志跟随编辑器主题和强调色。各版本从新到旧排列，版本号下方显示发布日期，正文按功能分组。滚动或按 Page Up、Page Down 翻页，按 Esc 关闭。 |

### FLA 性能分析 / FLA performance

打开工程，暂停播放并退出元件编辑。在二维画布右侧的「属性」栏点文档下方的 **FLA** 图标，再点 **开始诊断**。面板会自动平移、放大和缩小，各绘制 24 帧，无需滚动鼠标。接近缩放上限时先缩小再放大。完成或点「取消诊断」、按 Esc 后恢复原视图。

从下拉框选择一组操作的全部帧、最慢帧或指定帧。摘要中的平均、P95 和最大耗时针对整组。「复制调用树」复制当前范围。点击方法名展开下一层，百分比以所选范围的总耗时为基准。「含下级」包含子调用，「未细分」是扣除已计时子调用后的剩余时间。这里测量从更新视图到同步绘制返回的时间，包含计时开销。调用树只显示已计时的 UI 线程方法，无法分解驱动内部或 GPU 异步耗时。

Pause playback, leave symbol editing and open the **FLA** subtab below Document on the right Properties rail in a 2D view. Select **Start diagnostics** to run 24 frames each of pan, zoom in and zoom out. Near maximum zoom, zoom out runs first. The original view returns on completion, Cancel or Esc.

Choose an action and inspect all frames, its slowest frame or a specific frame. Mean, P95 and maximum refer to the whole action. Click a method to expand its timed callees. Percentages and **Copy call tree** use the selected range. Inclusive time includes children. The remainder excludes timed children only. Timings cover the UI thread from the view update through synchronous painting, including instrumentation overhead. Driver internals and asynchronous GPU execution are outside the tree.

### Flash / Animate → V2D 单向转换

选择 **文件 → 打开**（Ctrl+O）并选中 `.fla`。软件调用随程序提供的 q0editor Rust 解析器 `q0fla`。V2D 将解析结果写入原生场景、元件和时间轴，使用自己的舞台渲染和播放。结果在新的未保存标签页打开，按 **Ctrl+S** 选择保存位置。源文件和原工程保持不变。

`q0fla` 将小数帧率取整，文字可能转为轮廓，补间和相机运动可能转成逐帧状态。请在 **Flash 导入报告** 核对缺失字体和上游转换警告。脚本不会执行，原声和视频不会迁移。解析失败时可以手动使用视觉转换桥。

对于 ZIP 格式的 `.fla`，导入器会按时间轴、图层、源关键帧和同一元件的实例顺序，核对 `q0fla` 识别到的发光。报告中出现 `flash-glow-source` 表示匹配成功的实例已采用源文件的滤镜顺序和参数，包括重复发光、启用状态、强度、透明度、内发光和挖空。上游简化警告仍会显示。`flash-glow-fallback` 表示部分实例无法匹配或参数超出支持范围，沿用 `q0fla` 的简化结果。旧式 OLE 文件也沿用 `q0fla` 的结果。

**File → Open** (Ctrl+O) reads `.fla` files locally with q0editor’s Rust importer, `q0fla`. V2D creates native scenes, symbols and timelines and handles stage rendering and playback. Save the new tab with **Ctrl+S**. Fractional frame rates are rounded, text may become outlines, and tweens or camera motion may become frame states. Check **Flash import report** for missing fonts and conversion warnings. Scripts do not run. Audio and video are omitted.

For ZIP-based `.fla` files, V2D checks detected glows against the source timeline, layer, keyframe and occurrence of the same symbol. `flash-glow-source` means matched instances use the original filter order, repeated glows, enabled state, strength, alpha, inner glow and knockout settings. Upstream warnings remain visible. `flash-glow-fallback` means some instances could not be matched or had unsupported parameters and kept the simplified `q0fla` result. Legacy OLE files also use the `q0fla` result.

#### 未压缩 XFL 与原有映射规则 / Uncompressed XFL and existing mapping rules

选择 `.xfl` 或 `DOMDocument.xml` 时，**文件 → 打开** 先尝试严格映射，遇到不兼容的映射会自动切到动画导入。下文的 XFL 映射细节和兼容读取器的 ZIP 规则不代表 q0fla 的支持范围。

导入后，舞台直接显示图稿，默认选中的图层不会自动叠加彩色高亮。手动切换到其他可见图层时，仍可看到图层高亮。源文件中明确设置的轮廓模式会保留。

有转换提示时，点击当前工程底部的 **Flash 导入报告** 查看各类提示的数量和首个位置。日志按类别记录前 20 项。未知混合方式改用正常混合，无法映射的滤镜单独跳过，三维变换只保留已有的二维矩阵。未知元件类型沿用素材库时间轴，未知播放方式按正向循环处理。无法采样的运动补间保留关键帧和曝光时长。视频等不支持的元素会跳过，同帧其他图稿继续导入。若跳过后没有可用图稿或位图，软件会提示失败。需要对照原画检查降级效果时，可使用下方的视觉转换桥。

- 打开后按原舞台尺寸居中场景。文件中明确指定的背景色会成为可编辑的场景背景，可在“设置画布与背景”中修改。元件保留局部坐标，共享同一份库定义。任一边超过 32,768 像素时不套用原画布，请按报告提示在导出前检查取景。
- 保留库元件、实例、曝光及可表示的二维动画。可转换的组件保留设计时画面，矩形、圆角矩形和椭圆转为矢量路径，曲线部分采用二次贝塞尔近似。按钮保留库内状态帧，按钮实例显示弹起状态。动态或输入文字使用设计时内容，多样式文字与部分 TLF 段落保留文字和颜色，字体和排版可能变化。
- 支持的经典补间旋转、分属性缓动、运动对象曲线和结构匹配的形状补间会采样为逐帧状态。转成可编辑路径时，导入器会保留形状中心的小数坐标，直到生成路径节点时才取整，避免中间帧因重复取整变宽或变窄。部分端点不匹配的补间只保留关键帧及其间的延续曝光。请在报告中检查 `tween-keys-retained`，并复核中间帧。
- 单个形状、元件实例、位图或文本所在帧的 `frameFilters` 和 `frameColor` 可保留支持的模糊、发光、投影和颜色变换。形状仍可编辑，效果随该帧的曝光显示。遮罩、组、多元素或与实例效果冲突的帧会保留图稿，并在报告中以 `flash-effect-omitted` 标明未映射的效果。
- 图形元件支持反向循环、反向播放一次，以及包含首尾帧的 `firstFrame` 到 `lastFrame` 播放区间。超出元件时长的起始帧按循环取余或停在末帧，越界终点取末帧。请按 `graphic-start-adjusted` 和 `graphic-end-adjusted` 核对表情、口型等逐帧选择。
- 引导线两端与变换中心匹配时，动画模式可插值变化的中心和末帧朝向。若静态单路径的端点无法匹配，报告会注明 `guide-binding-unresolved`，此时保留关键位置、变换和缓动，中间位置按普通补间计算。场景遮罩的图稿单独保存，不会重复绘制到内容层。
- 小于 4 磅的文字以最小可编辑字号排版，再等比缩回原尺寸。遇到不可逆的线性渐变矩阵，保留色标并用剩余方向轴或路径边界重建渐变。请按 `text-size-scaled` 和 `gradient-axis-approximated` 检查换行和颜色方向。
- 库清单漏列元件时，导入器只按实际引用查找 `LIBRARY/完整元件名.xml`。定义名称必须一致，恢复结果见 `library-unlisted-symbol`。文件缺失、路径越界、引用循环仍会中止导入。
- 旧版二进制转换后，若缺失填充的边界与现有描边或两侧共用边的端点精确匹配，可沿原始曲线恢复，并报告 `legacy-shared-edge-restored`。单一填充的缺口若交替落在一条透明闭合描边上，会选用估算总长度较短的一组原始弧段，报告 `legacy-outline-approximated`。请检查轮廓和孔洞。普通缺口的四像素修复上限保持不变。
- 无法拆成原生节点的图形尽量保留为完整 SVG。填充边界缺口超过四像素且无法恢复时，只跳过对应的填充样式，保留其他填色和描边。部分特殊描边转为实线。所需素材缺失、文件损坏、骨骼动画、动态相机、复杂路径和超出容量限制仍可能导致导入失败。

兼容导入保留小于一像素的文字框。字号为零时优先使用 `bitmapSize`，两者都不可用时按文字框高度估算，最高 12 像素。斜接描边的限制为零时使用默认值 3。请在导入报告中查看 `text-zero-size` 和 `stroke-zero-miter-limit`，复核文字换行和尖角。

For `.xfl` and `DOMDocument.xml`, **File → Open** tries strict mapping first and retries incompatible mappings in animation mode. The XFL mapping and compatibility reader’s ZIP rules below do not describe q0fla support.

Compatibility import preserves subpixel text boxes. For zero font sizes it uses `bitmapSize`, falling back to the text box height capped at 12 pixels. A zero limit on a miter join defaults to 3. Check `text-zero-size` and `stroke-zero-miter-limit` in the import report and review line wrapping and corners.

After import, the stage shows the artwork without highlighting the automatically selected layer. Selecting another visible layer restores normal highlighting. Explicit outline settings from the source are preserved.

When there are conversion notes, click **Flash import report** in the status bar for counts and a sample location per category. The log includes the first 20 entries in each category. Unknown blend modes use Normal. Unsupported filters are skipped individually. For 3D placements, only the existing 2D matrix is used. Unknown symbol types use the authored timeline. Unknown playback modes loop forward. Unreadable motion curves fall back to held keys. Unsupported elements such as video are skipped while other artwork on the same frame remains. Unclosed fills beyond the repair tolerance are omitted by style, preserving independent strokes and fills. Import fails if these omissions leave no usable artwork or bitmap.

The importer centers the scene on the original Flash stage. An explicit stage color becomes an editable scene background in Canvas and Background settings. Instances share their library definition and keep local symbol coordinates. If either dimension exceeds 32,768 pixels, check framing before export. Supported components retain their design-time artwork. Rectangles, rounded rectangles and ovals become vector paths with quadratic approximations for curves.

For a frame containing one shape, symbol instance, bitmap or text object, animation import preserves supported blur, glow, drop shadow and color transforms from `frameFilters` and `frameColor`. Shapes remain editable through the exposure. For masks, groups, multiple elements or conflicting instance effects, check the report for `flash-effect-omitted` and review the artwork.

Graphic symbols support reverse looping, reverse play once and inclusive ranges from `firstFrame` to `lastFrame`. Out-of-range starts wrap for loops or stop at the final frame. Oversized end indices use the final frame. Review `graphic-start-adjusted` and `graphic-end-adjusted` for poses and lip sync. A bound guide can interpolate the pivot and adjust orientation to match the final key. If the pivots miss the endpoints of a single static path, `guide-binding-unresolved` indicates ordinary eased motion between keys. Scene masks store their artwork separately from content layers.

Text smaller than 4 pt uses a compensating scale. Singular linear gradients keep their stops along the remaining axis or the path bounds. Review wrapping and gradient direction when the report lists `text-size-scaled` or `gradient-axis-approximated`.

For a missing library index entry, animation import checks only the exact referenced path under `LIBRARY` and requires a matching XML symbol name. The report lists recoveries under `library-unlisted-symbol`. Missing files, unsafe paths and reference cycles still stop import.

In converted legacy files, `legacy-shared-edge-restored` identifies fill boundaries recovered from existing strokes or shared edges with exact matching endpoints. If a single fill has alternating gaps on one transparent closed stroke, the importer uses the set of original arcs with the shorter estimated total length. Review silhouettes and holes marked `legacy-outline-approximated`. The four-pixel gap limit still applies to ordinary repairs.

Animation import samples supported classic and object motion curves and matching shape contours. When creating editable paths, the importer preserves fractional centers until it rounds the final nodes. This avoids small changes in width from rounding twice on intermediate frames. Some incompatible endpoints retain held exposures between keys. Button instances show the Up state. Dynamic text uses authored values. Rich text, some TLF paragraphs, special strokes and effects can differ. Bitmap paint and some fine shapes remain whole SVG objects. Check the report for approximations, omitted effects and camera framing. Missing artwork, rigs, moving cameras, complex paths or size limits may still prevent import.


导入或转换桥失败时，错误窗口上方显示可选中的失败原因，下方显示可滚动的诊断报告。可按 Ctrl+A / Ctrl+C 或右键全选、复制，也可点击“复制报告 / Copy report”复制完整内容；复制不会关闭窗口。报告包含失败阶段、源文件、目标目录（已选择时）、程序版本、程序集路径、构建标识、日志路径（可用时）、完整异常链及已捕获的 stack trace。后台解析异常保留原始堆栈。定位问题时可提供完整报告，同时确认报告中的程序路径和构建标识对应正在使用的版本。

部分 Animate FLA 的 ZIP 目录长度包含未列入目录的固定 `mimetype` 条目记录。导入器仅在目录、本地条目和该固定条目结构完全匹配时，通过只读流修正长度字段；不改写源文件，也不尝试通用修复损坏档案。静态延续曝光只保存必要实例状态，减少长时间轴的重复数据。

密集形状按流式边数据解析，完整保留线段与二次曲线。生成内容超过单个 SVG 对象的 8 MiB 预算时，仅在独立填色/描边路径之间分块，沿现有嵌套元件保存并保持覆盖顺序；同一填色的孔洞与闭合轮廓不拆散。单条路径或总形状预算仍超限时停止转换，不简化或跳过几何。

FLA ZIP 中的库条目按完整逻辑名称读取，允许目录名末尾的空格或点；未压缩 XFL 的磁盘引用仍拒绝这些可能被 Windows 归一化的路径。空库元件可保留为无可见内容的原生元件；静态文本允许携带编辑变换中心，显示位置仍由其矩阵决定。

Library entries inside FLA ZIP containers use exact logical names, including folder names ending in a space or dot. Uncompressed XFL disk references reject these Windows-normalized paths. Empty library symbols retain their identity without visible artwork; static text may carry an authoring transformation point, while its matrix determines placement.

已验证的 `03 05` 内嵌无损位图支持透明、半透明和不透明像素。没有匹配原始 PNG 时，按预乘 ARGB 解码，保留内嵌 Alpha，并用整数舍入生成可保存的直通 RGB；重新预乘可还原内嵌的 8 位颜色。报告标记 `bitmap-premultiplied-decoded`，不宣称恢复量化前的原始直通颜色。Alpha 标志本身不会导致拒绝，预乘颜色通道大于 Alpha 的非法数据仍拒绝。

Verified `03 05` lossless bitmaps support transparent, partial-alpha and opaque pixels. When no matching original PNG is available, embedded premultiplied ARGB is decoded with alpha unchanged and canonical integer rounding for straight RGB; rounded re-premultiplication recovers the embedded 8-bit colours. The report marks this as `bitmap-premultiplied-decoded`, without claiming recovery of the original pre-quantization straight colours. Premultiplied channels exceeding alpha are rejected. A library PNG is kept only when its alpha and rounded premultiplied colours match the embedded bitmap. Otherwise the embedded pixels are used and `bitmap-original-mismatch` is reported.

ZIP 库文件名区分大小写，例如 `Hat.xml` 和 `hat.xml` 可分别引用；完全相同的重复条目仍拒绝。静态文本遇到未映射布局数据时，错误报告列出参数名和值，便于区分行距等不同阻断。

ZIP library filenames are case-sensitive: `Hat.xml` and `hat.xml` remain distinct, while duplicate exact paths are rejected. Unsupported static-text layout errors list parameter names and values.

完整项目和仅动画导入都支持 `lineSpacing="0"`。自动扩展的单样式横排静态文本设置了非零附加行距时，导入器按原文本框高度和行距排列显式换行的内容，每行可单独编辑，并报告 `text-leading-mapped`。请核对字体度量和换行位置。固定宽度文本框含非零附加行距时，完整项目导入仍会停止，仅动画导入会使用原生行距并报告差异。参见 [Adobe TextAttrs 参数目录](https://github.com/AdobeDocs/developers-animatesdk-docs/blob/master/JSAPI.md)。

Both import modes accept `lineSpacing="0"`. For auto-expanding, single-style horizontal static text with nonzero leading, explicit lines become separate editable objects positioned using the original box height and leading. Import reports `text-leading-mapped`. Check font metrics and wrapping. For fixed-width boxes with nonzero leading, full project import stops and animation-only import reports the difference and uses native spacing.

支持的静态文本使用独立元件承载外观，可保留与元件实例相同的已支持混合模式、颜色变换和模糊、发光、投影、调整颜色滤镜链。富文本或动态文本仍受排版和内容限制。

Supported static text uses an isolated symbol to preserve supported blend modes, color transforms and chains of Blur, Glow, Drop Shadow and Adjust Color filters. Layout and content restrictions still apply to rich and dynamic text.

直接导入的参数上限以当前解析器为准：舞台宽高各 1–100,000 像素，帧率 1–120 FPS；最多 128 个场景、16,384 个库元件、每条时间轴 4,096 层和 10,000 帧，元件嵌套不超过 64 层；最多导入 100,000 个视觉元素和烘焙 500,000 个实例状态。FLA 压缩文件与累计展开内容各不超过 512 MiB，ZIP 最多 20,000 个条目、单条目不超过 128 MiB。达到限制会停止转换并报告原因，不通过删除内容绕过限制。动画模式下，部分低于原生节点精度的图形保留完整 SVG，并产生 `shape-vector-retained` 诊断。

Direct import accepts stage dimensions of 1–100,000 pixels and 1–120 FPS, with up to 128 scenes, 16,384 library symbols, 4,096 layers and 10,000 frames per timeline, and 64 levels of symbol nesting. Limits also include 100,000 visual elements and 500,000 baked instance states. Both archive size and total expanded size are bounded at 512 MiB; ZIP containers allow at most 20,000 entries, each no larger than 128 MiB. Exceeding a limit stops conversion with a report. In animation mode, some shapes below native precision retain their complete SVG with a `shape-vector-retained` diagnostic.

XML 读取另有独立预算：单个 XML 文件不超过 128 MiB，单次导入累计读取不超过 384 MiB，XML 嵌套深度不超过 128，单文件 XmlReader 读取节点数不超过 4,000,000；禁止 DTD 与外部资源解析。以上预算同样约束未压缩 XFL，不代表达到 ZIP 展开上限前一定能够导入。视觉桥读取 `DOMDocument.xml` 的独立上限为 32 MiB。

XML reading has separate limits: 128 MiB per XML file, 384 MiB total XML reads per import a maximum XML depth of 128 and at most 4,000,000 XmlReader nodes per file. DTDs and external resource resolution are prohibited. These limits also apply to uncompressed XFL; an archive below the ZIP expansion limit can still exceed the XML budget. The visual bridge reads `DOMDocument.xml` with a separate 32 MiB limit.

库 Include 优先使用精确路径；路径不存在时，仅尝试移除一层 Adobe `&#038` ampersand 转义，且 Include 与元件的非空 `itemID` 必须一致，成功时报告 `library-path-escape-resolved`。不会反复解码、猜测相近文件名或补造缺失元件，路径与大小安全检查仍然适用。

Library Includes prefer exact paths. A missing path may resolve one Adobe `&#038` ampersand-escape layer only when the nonempty Include and symbol `itemID` values match, with a `library-path-escape-resolved` diagnostic. No recursive decoding, approximate filename matching or fabricated symbols is performed; path and size validation still applies.

源容器也可能列出已不存在的库文件。只有所有场景及所有已读库元件（包括未放置的元件）的实际引用均能解析时，才以 `library-stale-include` 报告这些不可用清单记录；报告保留源 href 和 itemID，不补造空元件。实际使用的元件若缺失，仍拒绝导入。同 ID 的多个文件不会作为猜测路径的依据。

Some source manifests list library files that no longer exist. They produce `library-stale-include` diagnostics with the source href and itemID only after all references in every scene and available library symbol, including unplaced symbols, resolve. Missing referenced artwork still rejects the import. No empty replacement is created, and duplicate itemIDs are not used to guess a path.

重复 Include 若解析到同一精确路径，且完整元件 XML 一致，只创建一个原生库元件并报告 `library-repeated-include`，报告保留 Include 与实际元件的 itemID。不同路径的同名元件仍视为冲突，不按内容近似程度或清单顺序择一。重复记录仍计入16,384条 Include 上限。

Repeated Includes resolving to the same exact path and identical complete symbol XML retain one native library definition and produce `library-repeated-include`, with both Include and symbol itemIDs. Duplicate names at different paths remain conflicts; content similarity and manifest order do not select a winner. Repeated records still count toward the 16,384-Include limit.

| 来源 | 转换路径与实际边界 |
| --- | --- |
| Flash CS5、CS5.5、CS6、Flash Professional CC、Animate 的 ZIP/XFL 型 `.fla` | 直接读取容器，无需安装 Adobe。也可选择未压缩工程的 `.xfl` 或 `DOMDocument.xml`。支持范围取决于实际内容。 |
| Flash CS4 及更早的 OLE 二进制 `.fla` | 同样交给 q0fla 解析。可读取的对象随版本和文件内容而异。请检查导入报告和画面。 |
| 直接映射不能表达的视觉内容 | 在「插入」菜单或 FLA 转换失败窗口选择「创建 Flash 视觉转换桥」。在空目录生成脚本，在 Animate 2020+ 中运行，再选择生成的 `manifest.json` 导入。视觉桥按场景顺序把逐帧 SVG 合成一条动画，不保留原始库结构、可编辑补间、声音或脚本。 |

动画模式可读取 `03 05` 无损位图中的未压缩 ARGB 像素，像素长度必须与行宽和高度一致。普通 XFL 位图没有声明 `bitmapDataHRef` 时，可从工程 `LIBRARY` 内读取 `href` 指定的 PNG 或 JPEG。已声明的内嵌数据如果缺失或损坏，导入会报错。不会访问原作者电脑上的外部图片路径。

Animation import reads uncompressed ARGB rows in `03 05` lossless bitmaps and checks the exact payload length against row stride and height. An XFL bitmap without a `bitmapDataHRef` can use a PNG or JPEG referenced by `href` inside the project's `LIBRARY`. Missing or invalid declared bitmap data still fails validation. External source paths are ignored.

直接插入 ZIP 或 OLE 格式的 `.fla` 不需要安装 Java、JPEXS 或 q0editor。若导入失败，也可在兼容的 Adobe 软件中另存为未压缩的 XFL，再选择 `.xfl` 或 `DOMDocument.xml`。

The bundled q0fla importer handles both ZIP and legacy OLE files without a separate Java, JPEXS or q0editor installation. For unsupported files, you can also save an uncompressed XFL copy in a compatible Adobe application.

For ZIP/XFL documents from Flash CS5 onward, select the FLA, XFL or DOMDocument.xml directly. If FLA conversion fails, **Create Flash Visual Bridge** in the error dialog reuses the selected file. Run the generated script in Animate 2020 or newer and import `manifest.json` for a sequence of SVG frames. This loses the original library structure and editable tweens.

以下说明以未压缩 XFL 的 **文件 → 打开** 严格模式为准。

The following mapping details describe strict project import for uncompressed XFL.

直接导入保留多场景、库元件和嵌套引用、普通图层及文件夹、显示/锁定状态、图层颜色/轮廓显示、填色/实线描边、二维仿射变换、空白帧与曝光时长。每个源库元件对应一个可复用的 V2D 元件，同一元件的多个实例共享定义；库目录映射到 Vault 目录，也保留空目录。目录名遵循现有 V2D 命名规则；首尾空白被规范化时会在报告中说明，源元件引用仍按原始完整路径区分。图形元件的首帧和循环通过实例状态重采样，普通曝光保留原始关键帧与延续帧；支持的经典实例补间会烘焙为逐帧关键帧，并在转换报告中说明。支持作用于全部属性的 CustomEase 分段三次 Bézier 曲线，以及 quadIn、quadOut、quadInOut、cubicIn、cubicOut、cubicInOut；实际采样帧存在歧义或超调时仍拒绝。末尾关键帧上的 motion 标记按普通曝光处理；支持范围内的运动引导路径会烘焙为普通逐帧关键帧，不增加 V2D 引导层功能；自定义旋转仍不支持。导入成功后，可精确表示的矢量叶节点自动拆离为 V2D 原生路径、贝塞尔控制点和原生描边。渐变会生成原生材质；径向映射和微小轮廓允许有诊断的近似。默认原生导入遇到尚不支持的位图填充或超过拆离点预算的形状会停止，并报告具体位置，不保留需要用户二次拆离的 SVG。导入不会因此静默栅格化、简化或跳过部件。

在场景中单击导入的元件实例，选择框覆盖整个实例。双击进入元件，或从素材库打开元件后，用黑箭头点选打散后的填色或描边，雪花点纹只覆盖选中的部分，矩形选框仍会显示。白箭头可单独编辑路径。嵌套元件仍按实例选择，双击可继续进入。已保存为原生矢量的工程无需重新导入。编辑共享元件会更新引用它的所有实例。

Click an imported symbol instance in the scene to select the whole instance. Double-click to enter the symbol or open it from the library, then use the Black Arrow to select a broken-apart fill or stroke. Stippling covers only the selected part, and the rectangular selection box stays visible. Use the White Arrow to edit paths. Nested instances stay intact until you enter them. Projects already saved with native vectors need no reimport. Edits to a shared symbol appear in all its instances.

Flash guide 层的参考图不参与导出，会从 V2D 图层中省略，并报告 guide-layer-omitted。绑定该层的经典实例补间可沿单条开放、无分叉的直线／二次 Bézier 描边路径烘焙，按弧长和已有缓动计算每帧位置，支持反向路径、形状／组的二维变换和元件 transformationPoint；Orient to Path 会生成每帧朝向。结果是可编辑、可保存重开的普通关键帧，报告 guide-motion-baked。路径在整个补间区间必须保持静态，实例绑定点须与路径两端在 0.25 舞台像素内匹配；数值弧长采样容差为 0.01 舞台像素。闭合、分叉、分离的多路径、路径中段绑定、变化的变换中心或与端点旋转不一致的朝向暂不支持，直接导入仍会指出位置并停止；可使用 Adobe 视觉桥获得逐帧导出。尚未完成 Adobe 画面逐帧对比，导入通过不代表视觉完全一致。

主场景直接映射到 V2D 场景图层，实例保留二维位置、变换、外观、播放状态与真实库元件引用。场景文件夹内容展开为普通场景图层，继承有效隐藏、锁定与轮廓状态，不额外建立场景分组素材。共享遮罩按场景独占绑定规则复制原生遮罩表面。库元件内部仍保留源文件夹结构。

在时间轴展开遮罩层，可以看到缩进显示的被遮罩图层。主场景里原本共用一个 Flash 遮罩的图层，导入后各有一份独立的遮罩，保留相同的关键帧、空白帧和锁定状态。编辑其中一份只影响对应的内容层。元件内部的遮罩仍由该元件管理，进入元件的时间轴即可查看。动态遮罩即使从空白帧开始，也会在图形出现时生效。

Expand a mask in the timeline to see the indented layers it clips. Scene layers that shared a Flash mask each receive an independent copy with matching keys, blank frames and lock state. Editing a copy affects only its linked layer. Open a symbol’s timeline to inspect its internal masks. An animated mask can start on a blank frame and take effect when its artwork appears.

**实时发光与位图转换 / Live glow and bitmap conversion**

通过 **文件 → 打开** 导入 `.xfl` 或 `DOMDocument.xml` 时，含发光的实例会保留整条已支持的实时滤镜链。若子元件带有发光，父级实例的滤镜也保持实时，避免把子级效果固定到图片里。兼容的经典补间按帧采样发光的范围、颜色、强度和透明度。质量在终点切换。滤镜顺序或模式无法对应时，请查看导入报告中的 `filter-keyframes-retained`。

没有发光的 XFL 实例仍可能因启用了模糊或投影而转为透明 PNG，调色也会写入图片。重复姿态复用图片，位置、整体透明度和混合模式由实例控制。仅调色、独立文字或图形的图层效果、矢量遮罩轮廓不触发这项转换。保存后图片随 `.v2d` 打包。旧工程已写入 PNG 的效果无法单独编辑，需要从源文件重新导入才能恢复支持的实时发光。

When you open an `.xfl` or `DOMDocument.xml` file with **File → Open**, V2D keeps supported filters live on instances that contain glow directly or in nested artwork. Compatible classic tweens sample glow width, color, strength and opacity per frame. Quality switches at the endpoint. If filter order or modes cannot be matched, check the report for `filter-keyframes-retained`.

XFL instances without glow can still become transparent PNGs when blur or drop shadow is active. The image includes color adjustments. Repeated poses reuse images. Position, overall opacity and blending stay on the instance. Color-only effects, layer effects on standalone artwork and vector mask outlines are excluded. The `.v2d` package includes the images. To recover supported live glows from effects already baked into PNGs in older projects, reimport the original source.

同一图层同一帧中的多个元件实例共用原图层的关键帧，分别处理各自的颜色和滤镜。位于元件下方的普通图形也可以留在同一层。图形需要盖住元件，或需要单独应用图层效果时，导入器会按叠放顺序增加子层，后续关键帧会复用顺序和效果相同的子层。已导入的工程保留现有编辑，重新导入源文件即可获得新的时间轴布局。

Symbol instances on the same Flash layer and frame share a keyframe. The importer processes each instance’s colors and filters separately. Artwork behind the symbols can stay on that layer. Artwork above a symbol or with a separate layer effect may need a sublayer. Later keys reuse sublayers with the same stacking position and effects. Reimport the source to get this layout in a new project. Existing projects keep their edits.

只有一帧的 Graphic 元件设置为 `loop` 时，允许源文件保留超出时长的 `firstFrame`：导入采样其唯一的第 0 帧，报告 `single-frame-loop-normalized`，保留外层变换。该规则已与 Adobe 对真实嵌套元件的逐帧 SVG 输出核对；其他越界播放设置仍拒绝。

For a one-frame Graphic in `loop` mode, a stale `firstFrame` beyond its duration samples its sole frame 0 and reports `single-frame-loop-normalized`. Outer transforms are retained. This case was checked against Adobe's per-frame SVG output for a real nested symbol; other out-of-range playback settings remain rejected.

在内部兼容视觉路径中，完全透明或低于原生节点精度的形状可保留完整 SVG，报告 `shape-vector-retained`；保留路径和原始透明度，可随工程保存重开。该保留方式不表示形状已转为可编辑的原生节点。

In the internal compatibility visual path, fully transparent shapes or shapes below native node precision retain their complete SVG when exact Break Apart is unavailable. `shape-vector-retained` identifies this representation; paths and original opacity survive Save/Open. This does not imply native node editability.

动画模式和内部兼容视觉路径中的 `BitmapFill` 平铺及边缘延展模式可保留为带内嵌 PNG 的完整 SVG 矢量形状，报告 `bitmap-fill-svg-retained`。保留路径、位图映射矩阵、透明度及库位图的 `allowSmoothing`：关闭时逐点采样，开启时在预乘颜色中双线性采样。矩阵四个线性分量从 twips 换算为像素，平移保持舞台像素单位；镜像和倾斜映射保留。源图像和生成 SVG 仍受既有大小/像素预算限制。该表示可保存重开，但不提供原生位图填充节点编辑；`bitmapIsClipped=true` 使用边缘像素延展（clamp），边界外不重复纹理；已用 Adobe 生成的合成样本核对。尚未完成整份工程与 Adobe 的画面一致性验收。

In animation mode and the internal compatibility visual path, tiled and edge-clamped `BitmapFill` is retained as a whole SVG vector shape with embedded PNG pixels and a `bitmap-fill-svg-retained` diagnostic. Paths, affine mapping, opacity and the library bitmap's `allowSmoothing` are retained. Sampling is point or bilinear in premultiplied colour. The four linear matrix components convert twips to pixels; translation stays in stage pixels. Reflection and skew are retained. Existing image and SVG budgets still apply. This representation survives Save/Open but does not provide native bitmap-paint node editing. `bitmapIsClipped=true` extends edge texels without repeating the texture, as checked against an Adobe-generated synthetic fixture. Whole-document Adobe visual parity has not been established.

位图实例 `DOMBitmapInstance` 会映射为直接引用图片资产的原生位图对象，像素资源保存到工程的 `.Vault/Images`，保留图层、曝光、位置及可表示的缩放/旋转。支持内嵌 JPEG，以及已验证的 `03 05` ARGB 和 `03 03` 索引色分块 zlib 无损位图。索引色使用1–256项 ARGB 调色板、每像素一个索引，行长按4字节对齐；只读取可见像素，行尾填充不作为索引校验。调色板、索引和透明度已用 Adobe 导出位图核对。无损数据解码为 PNG；透明数据的预乘解码规则和诊断见上文。原始 PNG 仅在 Alpha 和重新预乘后的颜色与内嵌像素一致时原样保留；像素不一致时使用内嵌数据并报告 `bitmap-original-mismatch`。未知编码/压缩方式、越界索引、非法预乘数据、截断或超量像素会停止转换，仍使用现有图片尺寸与像素预算。成功保存后重载托管资源，后续保存不依赖临时图片。

Lossless bitmap import supports verified chunked-zlib `03 05` ARGB and `03 03` indexed images. Indexed images use an ARGB palette of 1–256 entries and one index per pixel, with rows padded to four bytes. Padding bytes are not visible pixel indices. Stored alpha and premultiplied colours are retained; unknown formats/compression, invalid palettes/indices, truncation and oversized decoded data reject import under the existing image budgets. Adobe bitmap export comparisons cover opaque and partial-alpha samples; whole-document visual parity remains a separate check.

严格模式直接映射元件实例的 normal、layer、multiply、screen、lighten、darken、difference、add、subtract、invert、overlay、hardlight；其中 add 对应 Linear Dodge，layer 对应 Isolated Group。alpha、erase、shader 和未确认的数字模式仍严格拒绝。导入在生成几何和解码位图前预检效果，报错显示元件、图层、帧及具体模式/滤镜名称。支持按源顺序保留最多 32 项 `BlurFilter`、`GlowFilter`、`DropShadowFilter` 和 `AdjustColorFilter`。模糊参数按项保留，适用时保留 Quality（1–15）、Inner、Knockout 和 Hide Object。含发光的实例保留实时效果。保留为实时参数的附加链仍随工程保存，滤镜面板尚不能逐项编辑。支持滤镜之前的 brightness、tint、RGB multiplier/offset 和 AlphaMultiplier，非零 alphaOffset 仍拒绝。经典补间可逐帧采样兼容的模糊宽度、发光参数和颜色变换。离散 Quality 在区间内保持起点值，到端点使用终点值。严格映射不接受 BevelFilter、GradientGlowFilter 等效果，动画导入会跳过它们。元件内容保持透明，严格映射和动画导入都保留显式指定的舞台背景色。滤镜及补间尚未通过 Adobe 逐像素画面对比，不能从导入成功推断整份 FLA 外观完全一致。混合语义参考 [Adobe BlendMode](https://help.adobe.com/en_US/FlashPlatform/reference/actionscript/3/flash/display/BlendMode.html)，滤镜参数参考 [Adobe BlurFilter](https://help.adobe.com/en_US/FlashPlatform/reference/actionscript/3/flash/filters/BlurFilter.html)。

单独调色时，完整项目和仅动画导入都会保留 `AdjustColorFilter` 的亮度、对比度、饱和度、色相和启用状态。调整颜色保留透明度，按它在滤镜链中的位置生效。经典补间两端的滤镜顺序及其他参数兼容时，四项调色参数逐帧插值。若一端只有调色滤镜，另一端没有滤镜，则从中性值过渡或回到中性值。

For color-only effects, both full project and animation-only import preserve brightness, contrast, saturation, hue and the enabled state of `AdjustColorFilter`. Adjust Color preserves alpha and runs in source order within a chain of up to 32 filters. Compatible classic tweens interpolate the four settings per frame. A missing adjustment-only chain at one end uses neutral values. The filter panel cannot yet edit individual entries in the imported chain.

单样式 DOMStaticText 映射为可编辑 V2D 文本，保留字符、请求的字体、字号、颜色、二维变换和左/中/右对齐。字号优先取 `size`（像素）；缺省时取 `bitmapSize / 20`，两者都缺省时为12像素，保存为 pt 时乘0.75，仍受4–512 pt限制。字体缺失时报告 text-font-missing，并使用 V2D 现有替代字体显示；原字体名称仍随工程保存。Flash 字形度量、行距和换行排版未做视觉匹配，报告 text-layout-mapped 会提示核对。严格模式不接收多样式文本、动态或输入文本。复杂形状补间、尚未支持的运动路径/其他高级缓动、遮罩/骨骼、按钮、视频、未映射的滤镜及三维/相机等内容不能保证直接映射；不支持的内容指明位置并拒绝直接导入。位图的倾斜、镜像或嵌套后产生的非正交变换仍受现有位图组合能力限制。声音、脚本和帧标签不会转移，转换前显示报告；脚本不会执行。独立 Movie Clip 播放仅从放置帧采样，不能复现脚本控制的交互。视觉桥也不能承诺 Adobe SVG 导出未支持的效果或交互无损，请核对输出画面。源文件属于旧版本时，Adobe 自身还可能转换已弃用的功能。

Static text uses `size` in pixels, falling back to `bitmapSize / 20`, then 12 pixels when neither attribute exists. Conversion to points multiplies by 0.75; the existing 4–512 pt limit applies. Strict import rejects justified and multi-style text. Check glyph metrics and wrapping in animation mode.

Animate 静态文字的零字符片段可记录插入位置样式。导入器按有字符的片段判定样式，空格和换行也计入文字内容。

Animate static text may include zero-character runs that carry insertion styles. The importer checks styles on runs with content, including spaces and line breaks.

直接导入的纯色透明度分别写入 SVG 填色与描边属性，并在可精确拆离时转换为可编辑的原生填色和描边，避免把透明纯色误当作渐变进行外观轮廓化。斜向方形端帽计入源图边界，防止端帽角部被裁切。不能精确拆离的形状以完整 SVG 矢量叶节点保留，并在报告中标明。

视觉桥要求 Adobe 的 SVG 导出设置使用完整舞台范围、将文本转为轮廓、将位图嵌入；仅接纳有尺寸和解码预算校验的 PNG/JPEG 内嵌图片。外部资源、脚本或不兼容的 SVG 会报错，不能靠拉伸裁剪框掩盖尺寸差异。失败后查看桥目录的状态文件和 Adobe Output 面板；重新生成桥时使用新的空目录。

视觉桥创建阶段复用直接导入的 FLA 容器读取规则，包括已识别的 Animate ZIP 目录长度差异、唯一根文档的大小写或包内目录；原始文件按字节复制，不改写。根 XML 上限仍为32 MiB，禁止 DTD，重复根文档、重复条目和不安全路径仍拒绝。TLF 等外来文本命名空间可以交给 Adobe 导出，不代表直接导入支持 TLF 排版。

Visual bridge preparation shares direct import's FLA container reader, including the recognized Animate ZIP directory-length variant and a unique root document with case or directory variations. The source is copied byte for byte. Root XML remains bounded at 32 MiB; DTDs, ambiguous roots, duplicate entries and unsafe paths are rejected. Foreign authoring namespaces such as TLF may be passed to Adobe for export; this does not add native TLF layout support.

FLA/XFL 在后台读取、校验并转换，期间可以继续使用当前工程。状态栏显示当前阶段和「取消」。一次只能导入一个 Flash 工程。转换完成后，软件会等你结束当前编辑、停止播放或关闭对话框，再在新标签页打开未保存的工程。

读取或转换 FLA/XFL 时，点「取消」会在下一个检查点停止并清理本次导入的临时资源，当前工程和源文件保持不变。正在读取单个文件或解码图片时，可能需要等这一步完成。取消 FLA 导入也会停止本次启动的 q0fla 进程。导入完成后自行保存工程。

FLA/XFL import runs in the background so you can keep working. The status bar shows the current stage and **Cancel**. You can import one Flash project at a time. The new unsaved tab opens once you finish editing, stop playback or dismiss any open dialogs. Cancel stops the import at the next checkpoint and releases its temporary resources. A file read or image decode in progress may need to finish. Cancel also stops the q0fla process started for this import. Save the project after import.

源中的危险路径、重复条目、XML DTD、过大内容、悬空引用和递归嵌套会被拒绝。直接导入上限包括 512 MiB 容器及展开内容、单 XML 128 MiB、累计 XML 384 MiB、10,000 帧、16,384 个库元件；高复杂度文件还受节点、图元、SVG 和帧状态预算限制。

旧版 OLE 和新版 ZIP/XFL 都有转换入口。跨版本保真度取决于转换器和 V2D 是否能表达源文档中的功能。脚本、交互按钮和部分文本布局仍属于未覆盖范围。[Adobe 的格式及旧功能转换说明](https://helpx.adobe.com/animate/desktop/multimedia-and-video/opening-cs6-files-cc.html) · [SVG 导出 API](https://github.com/AdobeDocs/developers-animatesdk-docs/blob/master/Document_object/docu6074.md)

首次保存默认生成单个 `.v2d` 工程文件（类似 FLA 的单文件容器），复制、分享或移动工程时只需要处理这一个文件，素材不会在文件夹里散开。`.v2d` 内部打包了与传统文件夹工程完全相同的结构：

```text
Project Name.v2d          ← 一个文件就是完整工程（ZIP 容器）
  ├─ Project.v2dProject
  ├─ .Vault/
  │    ├─ Images/
  │    ├─ Audio/             ← 有配音音源时按场景保存
  │    └─ ExternalSvg/
  └─ .TimeLine/
```

需要直接查看或处理内部文件时，可以设置环境变量 `V2D_DEV_TOOLS=1` 后启动，再使用菜单中的“另存为开发模式”，一步保存为传统文件夹工程（`.v2dProject`，与旧版行为一致）；该入口默认隐藏。也可以在“另存为”的格式下拉中选择传统文件夹工程（`.v2dProject`）：

```text
Project Folder/
  Project Name.v2dProject
  .Vault/
    Images/
    Audio/                   ← 有配音音源时按场景保存
    ExternalSvg/
  .TimeLine/
```

机制：

- `.v2d` 是单文件容器，打开时自动解包到系统 LocalAppData 下的托管工作区编辑，保存时原子写回容器；旧版文件夹工程仍可正常打开，也可以另存为 `.v2d`，两种格式互相转换不丢失数据。
- `.v2dProject` 保存工程索引、播放设置和校验信息。
- 元件吸附点作为元件级静态数据保存在 `.v2dProject`，不写入图层或时间轴文件。
- `.Vault` 保存可逆 SVG 绘制资产：普通 SVG 预览保持可用，内部可编辑场景数据采用 Brotli 无损压缩，不降低几何精度或画质。
- `.TimeLine` 使用 `.json.br` 文件无损压缩保存图层、关键帧、Cel、场景和实例状态，打开时自动解压。
- 新保存的工程清单采用格式版本 8，保留共享 SVG 素材引用及图片/SVG 的原始更新来源。版本 1–7 的工程仍可打开；旧版未关联库素材的 SVG 保持原有独立内容，不根据名称或外观猜测关联。保存后的版本 8 工程需要支持该版本的编辑器打开。
- SVG 素材字节保存在 `.Vault/ExternalSvg/<素材ID>.svg`，由 SHA-256 校验；放置对象保留稳定素材 ID 及自包含的 SVG 内容。原始路径只用于主动更新，工程打开不依赖该文件。
- 图片素材把导入的字节复制到 `.Vault/Images`，并按内容的 SHA-256 校验托管副本；源文件丢失不会阻止打开工程。
- 保存时先写入临时内容并完整校验，再替换原工程；中断后会通过事务日志恢复。
- 打开工程会先校验路径和存储文件的 SHA-256，再按受限大小解压并校验 ID、引用和时间轴，成功后才打开工程标签页；损坏、截断或解压后超出限制的数据会被拒绝。`.v2d` 容器额外拒绝路径穿越、重解析点和任何不在工程结构内的条目。
- 首次启动会在当前用户注册表（HKCU，无需管理员权限）注册 `.v2d` 扩展名、工程图标与双击打开；之后在资源管理器双击 `.v2d` 即可启动软件并打开工程，软件已运行时会在原窗口中打开。

操作提示：

- 不要手工移动、改名或单独替换 `.Vault`、`.TimeLine` 中的文件。
- 不要把两个工程保存到同一个受管理目录；软件会拒绝覆盖不属于当前工程的数据。
- 新建、打开或关闭前出现保存提示时，`Cancel` 会保留当前编辑状态。

## 13. 设置与快捷键

设置窗口左侧提供「常规」「外观」「编辑」「快捷键」和「Codex / MCP」五个页面。「快捷键」使用按键图标，「Codex / MCP」使用机器人图标。当前分类高亮，右侧顶部固定显示栏目标题，下方内容可独立滚动。切换分类会保留当前草稿，底部始终可访问「保存」和「取消」。

语言选项始终显示为 English 和 简体中文。保存语言设置后，舞台标尺菜单、材质编辑器提示和 Minecraft 场景生成结果会按所选语言显示。点击开关图标切换设置，也可以按 Tab 聚焦开关，再按空格键切换。

The Settings sidebar has five pages (General, Appearance, Editing, Shortcuts and Codex / MCP). Shortcuts uses a key icon and Codex / MCP uses a robot icon. The sidebar highlights the active page. Its title stays at the top of the right pane while the content below scrolls independently. Switching pages keeps pending edits, with Save and Cancel always available at the bottom.

「常规」包含语言、快速导航预览和实验功能。「外观」包含 Dark/White/Charcoal 主题、主题色、高亮色、工作区颜色及圆角。主题与圆角会实时预览，点击主窗口 `Save / 保存` 才写入本机偏好；`Cancel / 取消` 或关闭窗口恢复已保存的外观。主题滑条的连续变化合并刷新，不逐次写盘。语言、普通开关及 Codex / MCP 配置也在主窗口保存后应用；保存失败时显示错误，设置窗口与草稿保留。

「编辑」页显示操作偏好与选择设置。「快捷键」页用于选择方案、搜索命令和修改绑定。鼠标悬停在相关控件上可查看说明。设置底部的“保存”会应用修改，关闭或取消会放弃草稿。设置及现代对话框可拖动边缘调整大小，首次打开会限制在当前屏幕工作区内。普通消息详情可选择、滚动，并用“复制详情”或 `Ctrl+A / Ctrl+C` 复制。复制后窗口保持打开。

Theme and corner changes preview immediately and are persisted only by the main **Save** action. Cancel restores the saved appearance. Saving failures retain the settings window and its draft. Editing contains operation and selection preferences. Shortcuts contains profiles, command search and key bindings. Click Save to apply the changes. Hover over a control to see its help. Modern dialogs can be resized, and message details support scrolling, selection and copying.

`Codex / MCP` 可在设置窗口中切换查看，内容超出可用高度时滚动。主题色、亮度和饱和度改变后，文字、边框、禁用态、焦点态以及颜色编辑器中的控件会按实际背景重新校正对比度；HSV/RGB/Lab 色域、渐变和工作区色样本不会被改色逻辑覆盖。

新增的 **Charcoal / 炭灰** 主题采用中性炭灰面板、深灰输入框、低对比边框和青色高亮，接近设计稿配色；原有深色和白色主题保留。可继续调整主题色与高亮色，切换主题不会改动画布背景或作品颜色。

着色面板默认展开，以大色域和常用操作为主：默认 HSV，使用横向色相条；在「颜色通道」中切换 RGB 或 Lab 时保留原有竖向主分量与色域含义。HEX 行整合当前色样、完整编码和复制按钮；点击色样打开已有色板。不透明度独立显示为 0–100%（一位小数），内部仍保留 0–255 Alpha。颜色通道默认折叠，展开后可切换 RGB／HSV／HSL／Lab 并以三列数值精调。最近使用色直接显示在面板中，没有历史时不占位；选取历史颜色保留当前透明度。和谐色仍可独立展开，两个折叠区均保留状态，不重置颜色或渐变色标。HEX 支持 #RRGGBB 与 #RRGGBBAA，完全不透明时简写为 6 位；输入 6 位仍表示不透明。连续调色及撤销边界沿用原实现。

The shading panel opens with a large HSV field and a horizontal hue strip. RGB and Lab retain their original fields and vertical primary-component strip when selected under Color channels. The HEX row combines the current swatch, complete code and Copy; clicking the swatch opens the existing palette. Opacity is displayed as 0–100% with one decimal place while internal Alpha remains 0–255. Expand Color channels for RGB/HSV/HSL/Lab model selection and three-column numeric editing. Recent colors appear inline only when history exists, and selecting one retains the current alpha. Harmony remains independently collapsible, and both disclosure states survive reopening the editor without resetting colors or gradient stops. HEX accepts #RRGGBB and #RRGGBBAA; opaque colors use the shorter display and six-digit input still means opaque. Existing continuous-edit and undo boundaries are retained.

颜色面板使用原生 C# / WinForms 控件：填色显示实色色样，纯色描边显示空心色样；材质类型和颜色模型通过选中底色与下划线区分。横向色相和透明度滑条采用圆形手柄，HEX 标签位于输入框内部，右侧图标可复制当前编码。通道标签位置不变，数值框和和谐色下拉框继续遵循原有尺寸及键盘操作约定。

The color panel uses native C# / WinForms controls: fill uses a solid swatch and solid-color stroke uses an outlined swatch; selected material and color-model buttons use a tinted surface and underline. Horizontal hue and opacity sliders have circular handles. The HEX label sits inside the field, with a copy icon beside it. Channel labels keep their positions, and numeric fields and the harmony selector retain their established sizing and keyboard behavior.

The **Charcoal** theme adds neutral charcoal panels, darker fields, subtle borders and cyan accents. Dark and White remain available. Existing theme and accent adjustments still apply; switching themes does not alter scene backgrounds or artwork colors.

二维矢量选区始终使用矩形框。「华丽高亮」不改变选框形状。曲线编辑控制点与变换手柄仍可用。

时间轴播放头和选中的帧格也遵循「华丽高亮」设置。关闭后使用静态高亮，播放头光晕消失。

在「编辑 → 设置 → 编辑 → 选择与编辑」下，可将「框选边框」设为实线或虚线。默认使用虚线，点击「保存」后同时应用于舞台矩形框选和时间轴帧选区。

The timeline playhead and selected frame cells also follow Ornate highlight. Turning it off makes their highlights static and removes the playhead halo.

Under Edit → Settings → Editing → Selection and editing, choose a solid or dashed marquee border. Dashed is the default. Save applies the style to the Stage rectangle and timeline frame selections.

### 个性化

滑动条会根据当前主题显示分层轨道、强调色进度和圆形滑块；暗黑模式下保持深色轨道与清晰刻度，悬停、拖动和禁用状态会调整对比度。

FPS、缩放、帧与预渲染状态统一在底部状态栏显示，重复统计已移除，辅助文字采用柔和灰色。绘制计数属于开发诊断，默认隐藏；设置环境变量 `V2D_STATUS_DEBUG=1` 启动后才会显示。

时间轴工具栏和页签栏下沿使用柔和分隔线；按钮、色块、场景列表和菜单外框统一使用分隔线风格的柔和描边，文本输入框使用无描边底色与居中的文字留白，并跟随直角／圆角设置；和谐色选择框使用紧凑宽度，容器高度跟随控件，完整显示底边；着色面板、颜色对话框及工作区颜色浮层的 HEX 输入使用独立主题输入组件，按字体和显示缩放预留完整高度，保留编辑、粘贴及提交行为，选中状态通过底色显示。菜单外框和下拉选项的选中底色跟随个性化中的直角／圆角设置；选中项、文字和边框按当前主题保持清晰对比。工作区页签的未选中底色也与背景轻微区分，便于识别可切换的按钮。

在 `Settings → Appearance → Personalization / 个性化` 中选择 **Square corners / 直角** 或 **Rounded corners / 圆角**。圆角用于按钮、按钮式页签、数值输入外框和菜单高亮等独立交互表面，约 4 个逻辑像素并随 DPI 缩放，使用抗锯齿轮廓与连续边框。工作台板块、停靠容器、分隔线、原生文本/下拉输入和舞台内容区保持矩形，避免板块接缝出现缺口；网格、时间轴格子等内容绘制保持原样。主窗口与现代对话框请求 Windows 系统圆角，实际外轮廓取决于系统支持和窗口状态。选择立即预览，点击 `Save` 保存并在下次启动恢复；`Cancel` 或关闭设置窗口恢复原来的角样式。默认直角；切换不裁剪控件区域，不改变控件尺寸、停靠布局、命中范围、抽屉动画裁剪或工程内容，高对比度模式保留系统可读性。

### 操作偏好

绘图工具栏随窗口状态自动切换，最大化时在舞台左侧，还原后回到底部。 The drawing toolbar moves to the left of the Stage when maximized and returns to the bottom when restored.

在「设置 → 编辑 → 操作偏好」中直接调整工具偏好。点击“保存”写入本机设置并生效。

- **Use Shift for proportional scaling / 使用 Shift 启用等比缩放**：默认**开启**。此偏好决定 `Shift` 临时切换缩放模式的方向。

| 状态 | 不按 Shift | 按住 Shift |
| --- | --- | --- |
| 开启（默认） | 自由缩放 | 等比缩放 |
| 关闭 | 等比缩放 | 自由缩放 |

等比缩放保留缩放开始时的宽高比例。拖动中按下或松开 `Shift` 可临时切换模式，松开后恢复偏好指定的默认模式；角手柄和边手柄均适用。

该偏好统一作用于场景实例、绘制对象（含图片、文本与导入 SVG）和运动轨多帧缩放三种任意变形路径。它属于普通设置，可通过 MCP 的 `settings_get` / `settings_update` 读写；通过 `settings_update` 修改它不会授予或改变 `Codex / MCP` 页面的连接权限。

### Codex / MCP 接口

在 `Settings → Codex / MCP` 中启用 `Enable MCP integration / 启用 MCP 接口`，点击 `Save` 后启动本地服务。默认关闭接口；`Allow editor changes / 允许修改编辑器` 默认关闭，启用后客户端才可切换工具、修改设置和操作工程。取消设置窗口不会改变连接配置。

服务地址默认为 `http://127.0.0.1:43521/mcp/`。可以调整本地端口，并设置可选的 Bearer 访问令牌。连接只接受本机原生客户端，拒绝带浏览器 Origin 的请求。令牌不通过工具结果、连接配置文本或日志输出。重新打开此页面可查看实际服务状态；若启动失败，页面显示监听错误，详细信息写入软件日志。

状态行明确显示打开页面时已生效的服务状态；修改启用、写权限、端口或令牌后另示“待保存”，不会将草稿地址当成已连接服务。点击“复制配置”可复制当前草稿对应的客户端配置；其中只包含令牌环境变量名，不包含令牌内容。保存后重新打开页面查看新的实际服务状态。

The status identifies the applied server state captured when the page opened. Connection edits are marked as pending Save. Copy configuration copies the draft client's endpoint and optional token environment-variable name, never the token value. Reopen after saving to inspect the updated server state.

保持编辑器运行，在 Codex 中添加 **Streamable HTTP** MCP 服务器，或将下列配置加入 Codex 的 `config.toml`：

```toml
[mcp_servers.vector2d]
url = "http://127.0.0.1:43521/mcp/"
# 在软件中设置令牌时，取消下一行注释，并在 Codex 进程环境中定义该变量：
# bearer_token_env_var = "VECTOR2D_MCP_TOKEN"
```

连接配置遵循 [Codex 官方 MCP 文档](https://developers.openai.com/codex/mcp)。更改端口或令牌后同步更新客户端配置。编辑器关闭时服务停止；编辑器重建或进程重启时连接短暂中断，窗口就绪后重新监听。服务不负责启动编辑器。

接口支持 JSON-RPC 2.0 和 MCP Streamable HTTP 的 JSON 响应模式，提供 `initialize`、`ping`、`tools/list`、`tools/call`、`resources/list`、`resources/read`。通知返回 HTTP 202；不提供 SSE 推送、资源订阅或任意脚本执行。工具参数、类型和范围均可通过 `tools/list` 发现。

| 工具 | 作用 |
| --- | --- |
| `editor_get_state` | 读取工作区、工具、帧、播放、选择、忙碌状态和修改权限；`render` 字段提供最近一帧耗时、Direct2D 命令/Present、缓存维护和 GPU 状态 |
| `project_get_info` | 读取工程 ID、保存路径、未保存标记、场景和元件 |
| `tools_get` | 获取绘图工具名称、当前上下文的可用性以及绘图设置 |
| `tool_set_active` | 用 `tool` 参数切换到可用的绘图工具 |
| `timeline_set_frame` | 用 `frame` 参数定位帧；索引从 0 开始，必须在当前播放范围内 |
| `timeline_set_playback` | 用 `playing` 布尔参数开始或停止播放 |
| `editor_undo` | 使用现有撤销历史撤销当前上下文的最近编辑 |
| `settings_get` | 读取软件设置与可修改字段的 Schema；不返回令牌 |
| `settings_update` | 部分更新并持久化语言、主题、主题/高亮 HSB、时间轴格尺寸、自动关键帧和工作区背景色 |
| `project_open` | 从绝对 `path` 打开工程，支持 `.v2d` 单文件容器与 `.v2dProject` 文件夹清单 |
| `project_save` | 保存到当前路径；首次保存需提供绝对 `path`，扩展名 `.v2d` 保存为单文件容器，`.v2dProject` 保存为文件夹工程 |
| `project_new` | 创建空工程 |
| `animation_import_bundle` | 从绝对 JSON 路径 `path` 导入 SVG 帧、嵌套元件和实例动画，建立新工程 |

图层、元件与场景与动画工具：

| 工具 | 作用 |
| --- | --- |
| `workspace_set_active` | 切换 `BasicDrawing`（基础绘制）或 `SceneEditor`（场景与动画）工作区 |
| `layers_get` | 列出当前编辑上下文的图层及稳定 ID、顺序、显隐和锁定状态 |
| `layer_create` / `layer_update` | 创建普通图层，或更新名称、显隐；绘制图层还支持锁定和不透明度 |
| `layer_set_active` / `layer_reorder` / `layer_remove` | 用 `layerId` 选择、排序或删除图层；排序参数 `index` 从 0 开始 |
| `symbols_get` | 列出元件及稳定 ID |
| `symbol_create` / `symbol_duplicate` | 创建空元件或复制已有元件 |
| `symbol_rename` / `symbol_remove` / `symbol_set_active` | 用 `symbolId` 重命名、删除或选择当前元件 |
| `scene_create` / `scene_rename` / `scene_remove` / `scene_set_active` | 创建、重命名、删除或选择场景；已有场景用 `sceneId` 定位 |
| `scene_instances_get` | 列出当前场景中的元件实例 |
| `scene_instance_create` / `scene_instance_remove` | 将 `symbolId` 对应的元件放入场景图层，或用 `instanceId` 删除实例 |

灯光和 3D 工具：

| 工具 | 作用 |
| --- | --- |
| `scene_set_dimension` | 设置当前场景为 `TwoD` 或 `ThreeD` |
| `scene_lights_get` | 列出当前场景的灯光与参数 |
| `scene_light_create` | 添加 `Directional`、`Point`、`Area` 或 `Ambient` 灯光 |
| `scene_light_update` / `scene_light_remove` | 用 `lightId` 修改或删除灯光 |
| `scene_instance_set_transform` | 用 `instanceId` 更新实例的 XYZ 位置、XYZ 旋转、XY 缩放及 Z 厚度 |
| `scene_camera_get` / `scene_camera_update` | 读取或修改工程中的场景相机 |
| `scene_view_get` / `scene_view_update` | 读取或调整编辑器的参考视角 |

先通过 `project_get_info`、`layers_get`、`symbols_get` 等读取 ID，再调用写入工具。名称用于显示，ID 用于定位；重命名后继续使用同一 ID。图层操作作用于当前工作区的编辑上下文，场景操作应先切换到场景与动画并选择目标场景。具体可选字段、枚举、数值范围与必填项以 `tools/list` 返回的 Schema 为准。

场景相机与编辑器视角是两个独立接口：`scene_camera_update` 修改并保存相机数据，`scene_view_update` 只调整编辑器参考视角，不标记工程为未保存；场景维度通过 `scene_set_dimension` 保存。参考视角的位置与朝向应通过 `scene_view_update` 调整。坐标使用软件的世界单位，灯光和实例的旋转使用角度，参考视角的 `yaw` / `pitch` 使用弧度。实例 `scaleX` / `scaleY` 为缩放比例，`scaleZ` 是挤出厚度（世界单位，可为 0）。参数支持小数；不支持的字段、错误类型、非有限数值和超出范围的参数会返回工具错误。

图层编辑、实例编辑、灯光编辑与元件删除接入现有撤销流程；实例变换和灯光参数更新遵循当前帧、Auto Key 与曝光规则。MCP 中的元件创建与重命名、场景创建／重命名／删除，以及相机参数和场景维度修改沿用原接口，暂不支持撤销；场景面板的创建／重命名／删除使用另行说明的可撤销命令。新灯光从第 0 帧开始曝光。自由 `yaw` / `pitch` 要求 3D 视图，不能与 `viewDirection` 在同一次调用中混用。

例如，以下是按顺序发送的 `tools/call` 的 `params`。`symbolId`、`sceneId`、`instanceId` 应替换为查询或创建结果中的实际 ID：

```json
{"name":"workspace_set_active","arguments":{"workspace":"SceneEditor"}}
{"name":"scene_set_active","arguments":{"sceneId":"场景 ID"}}
{"name":"scene_set_dimension","arguments":{"dimension":"ThreeD"}}
{"name":"scene_instance_create","arguments":{"symbolId":"元件 ID","x":120.5,"y":0}}
{"name":"scene_instance_set_transform","arguments":{"instanceId":"实例 ID","z":200,"rotationY":30,"scaleX":1.2}}
{"name":"scene_light_create","arguments":{"kind":"Point","name":"主光"}}
```

还可读取 `vector2d://editor/state` 和 `vector2d://application/settings` 两个 JSON 资源。

`animation_import_bundle` 的版本 1 文件包含 `version`、`name`、`fps`、`frameCount`、`width`、`height`、`symbols` 和 `scene`。每个元件用唯一 `key`、显示 `name`、`frameCount` 定义；可选 `frames` 中每项包含零基 `frame`、相对于 JSON 所在目录的 SVG `path`、`width` 和 `height`。SVG 帧保持到下一个关键帧。元件及场景的 `instances` 通过 `symbol` 引用先前定义的元件，按从底到顶的顺序声明；每项包含 `name`，可设置 `playbackMode: "Loop"`、位置、缩放、旋转、显隐，以及 `keys` 中逐帧的变换。关键帧未指定的字段继承前一状态，车轮或踏蹬等循环元件可以被多个实例共享。SVG 默认以原点居中，尺寸与位置使用相同坐标单位。

导入器先在独立文档中校验并构建完整动画，通过后才替换当前工程；未保存内容默认受到保护，可先 `project_save` 或显式传入 `discardUnsaved`。SVG 必须位于 JSON 目录内，不允许目录逃逸、重解析点、脚本或外部引用。导入完成后仍需调用 `project_save` 保存为原生 `.v2d` 单文件工程或 `.v2dProject` 文件夹工程。

所有编辑器工具都在 UI 线程执行；拖拽、文本编辑或模态窗口打开期间，修改操作返回忙碌错误。工具切换仍受当前工作区、图层锁定等规则约束。打开和新建工程遇到未保存内容时默认拒绝；应先保存，或显式传入 `"discardUnsaved": true`。参数错误和操作失败返回 `isError: true`，不会弹出无人操作的文件对话框。连接开关、令牌和修改权限只通过软件设置窗口调整。

以下 PowerShell 示例读取状态（设置令牌后另加 `Authorization: Bearer …` 请求头）：

```powershell
Invoke-RestMethod -Uri 'http://127.0.0.1:43521/mcp/' -Method Post `
  -ContentType 'application/json' `
  -Headers @{ Accept = 'application/json, text/event-stream' } `
  -Body '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"editor_get_state","arguments":{}}}'
```

### 固定快捷键与焦点

同一按键会根据当前焦点执行对应上下文的命令。舞台快捷键不会抢占文本框、数值框、下拉框或时间轴输入。

| 焦点 | `Ctrl+A` | `Ctrl+C` / `Ctrl+V` |
| --- | --- | --- |
| 舞台 / 绘图上下文 | 全选当前帧可见且未锁定的内容 | Basic Drawing 中复制 / 粘贴所选本地内容或嵌套实例 |
| 时间轴 | 选择当前可见图层 | 复制 / 粘贴所选 Cel |
| 文本、搜索和数值编辑器 | 由编辑器处理文本选择 | 由编辑器处理文本或数值 |

舞台选择与视图补充快捷键 / Additional Stage selection and view shortcuts：

| 按键 / Gesture | 行为 / Behavior |
| --- | --- |
| `Alt+拖拽`，兼容 `Ctrl+Alt+拖拽` | 选择工具拖动已选本地图形或 2D 场景实例的本体时，复制后移动副本；单击不复制。Select tool: drag a selected local shape or 2D scene instance body to move a copy; a click creates no copy. |
| 方向键 / `Shift+方向键` | 2D 选择微移 1 / 10 文档像素，支持本地图形、元件实例及混合选择。Nudge 2D geometry, instances or a mixed selection by 1 / 10 document pixels. |
| `Alt+A` / `Ctrl+Shift+I` | 取消全选 / 对当前帧可选对象反选。Deselect / invert current-frame selectable objects. |
| `Ctrl+D` | 原位复制并接管选择；移动刚复制的内容后再按，重复该位移；继续按可重复排列。复制不会替换内部剪贴板。Duplicate in place, then repeat the displacement after moving the copy; the internal clipboard is retained. |
| `Ctrl+Shift+V` | 内部图形或实例按原坐标粘贴，Animate 选区按舞台中心对齐。Paste internal artwork in place or align an Animate selection by stage center. |
| `Ctrl+Alt+单击` | 依次选择指针下被遮挡的本地图形或场景根实例，场景命中遵循遮罩及锁定状态。Cycle through overlapping local shapes or scene root instances, respecting scene masks and locks. |
| `Alt+框选` / `Shift+Alt+框选` | 从原选择减去框内对象 / 保留框内交集，支持本地图形及 2D 场景实例；在已选对象本体上使用 Alt 拖动时执行复制。Subtract / intersect a marquee with the original local geometry or 2D scene-instance selection; Alt dragging a selected body duplicates it. |
| `Shift+拖拽` | 二维移动可沿水平、垂直或 45° 斜线拖动。任意变形旋转时以 45° 为步长。Constrain 2D moves and Free Transform rotations to 45° increments. |
| `Backspace` | 与 `Delete` 相同，删除舞台选择。Delete the Stage selection. |
| `Home` / `Ctrl+0` | 2D 适应画布或工作区 / 实际大小。Fit the 2D canvas or workspace / actual size. |
| `Ctrl+=` / `Ctrl+-` / `Shift+2` | 2D 放大 / 缩小 / 缩放到选择。Zoom in / out / fit the 2D selection. |
| `Alt+D` | 为所选元件实例创建引用同一源元件的新实例。Duplicate selected instances with their source Symbol shared. |
| `Ctrl+Shift+单击` | 基础绘图中选中命中描边所属的连通描边。Select connected local strokes. |
| `Ctrl+B` | 基础绘图中的拆散命令。Break Apart in Basic Drawing. |
| `PageUp` / `PageDown` | 返回父级 / 进入选中元件。Return to the parent / enter the selected Symbol. |
| `H` / `Alt+H` / `Shift+H` | 隐藏所选 / 显示全部 / 孤立所选。Hide selected / show all / isolate selected. |
| `Ctrl+Alt+C` / `Ctrl+Alt+V` | 复制 / 粘贴外观。本地图形传递填色、描边与渐变；实例传递透明度、着色、滤镜与混合模式。Copy / paste appearance: fill, stroke and gradients for local geometry; opacity, tint, filters and blend mode for instances. |
| `Shift+G` | 打开选择相同菜单：填色、描边或素材标签集合。Open Select Same: fill, stroke or an identical asset-tag set. |
| `Ctrl+Numpad+` / `Ctrl+Numpad-` | 沿本地相连描边扩选 / 缩选一圈。Grow / shrink local connected-stroke selection by one ring. |
| `Ctrl+Shift+G` / `Ctrl+Shift+R` / `Ctrl+Shift+S` | 2D 数值移动 / 旋转 / 缩放；输入数值后 Enter 确认，Esc 取消。移动以文档像素、旋转以度、缩放以倍率输入。X/Y 约束轴；逗号分隔两个轴数值。Start numeric 2D move / rotate / scale; Enter commits, Esc cancels. Values use document pixels, degrees and scale factors. X/Y constrains an axis; comma separates two axis values. |
| `Ctrl+Y` / `Ctrl+Shift+Z` | 重做文档编辑；撤销后产生新编辑会清除重做分支。Redo document edits; a new edit after undo clears the redo branch. |
| 时间轴聚焦时 `Up` / `Down` | 跳到活动轨道上一 / 下一关键帧。Jump to the previous / next keyframe on the active timeline track. |
| `Ctrl+Shift+H` | 隐藏检查器和时间轴；再次按恢复原先的面板开关组合。Hide Inspector and Timeline, then restore their previous visibility combination. |

水平翻转、垂直翻转、线转填色、合并线段及对象锁定/全部解锁已加入快捷键命令目录，默认不分配按键，右键菜单显示自定义绑定。舞台拥有焦点且有选择时，`Ctrl+2` 锁定所选、`Ctrl+3` 隐藏所选；其他上下文仍切换工作区。对象隐藏和锁定状态随场景或元件保存，可撤销。`Ctrl+D` 为所选实例复制独立的顶层源元件，源元件内部的嵌套引用沿用现有复制规则；`Alt+D` 共享原源元件。默认 `H` 改为隐藏，按住 Space 仍可平移。舞台有选择时 `Ctrl+Shift+S` 执行数值缩放，其余上下文保留另存为；数值缩放也可单独设置按键。按住 `Shift+Space` 并左键拖动可旋转 2D 画布视图；同时按 Ctrl 吸附 15°，双击归零，Esc 取消本次旋转。旋转不改变图形数据，视图角度支持编辑器重启恢复。

Horizontal/vertical flip, Convert Line to Fill, Merge Lines, object locking and unlocking are configurable commands without default keys. With Stage focus and a selection, Ctrl+2 locks and Ctrl+3 hides selected objects; elsewhere they switch workspaces. Object visibility and locking are saved with scenes or Symbols and support undo. `Ctrl+D` duplicates each selected instance's top-level source Symbol; nested references follow the existing Symbol-copy rules. `Alt+D` shares the original source. Default H now hides objects; Space still pans. Ctrl+Shift+S scales numerically when the Stage has a selection and remains Save As elsewhere; numeric scaling can also receive a custom binding. Hold Shift+Space and drag with the left mouse button to rotate the 2D view. Ctrl snaps to 15 degrees, double-click resets, and Esc cancels the rotation. Geometry stays unchanged; editor restart restores the view angle.

全局与舞台命令的默认绑定（下列文件、编辑和面板命令可在快捷键方案中调整；3D 交互键及工作区切换键仍按上下文保留）：

| 按键 | 命令 |
| --- | --- |
| `F1` / `F2` | 显示或隐藏检查器 / 时间轴 |
| `Ctrl+1` / `Ctrl+2` / `Ctrl+3` | 切换基础绘制 / 场景与动画 / 场景时间轴的镜头分组（键盘上方数字键） |
| `Ctrl+4`–`Ctrl+9` | 按标签顺序预留给后续工作流模块；空槽不执行操作，`Ctrl+1`–`Ctrl+9` 均不能分配给自定义工具快捷键 |
| `Ctrl+N` / `Ctrl+O` | 新建 / 打开工程 |
| `Ctrl+S` / `Ctrl+Shift+S` | 保存 / 另存工程 |
| `Ctrl+Z` | 撤销当前编辑 |
| `Ctrl+X` / `Ctrl+C` / `Ctrl+V` | 剪切 / 复制 / 粘贴舞台多选；支持本地图形与元件实例的混合选择，以及 Scene & Animation 场景实例 |
| `F8` | Basic Drawing：把同一绘制图层中的舞台选择转换为元件；Scene & Animation 3D：把同一普通场景图层、当前帧有内容且层级连续的多个实例组合为 3D 元件 |
| `Ctrl+Up` / `Ctrl+Down` | Basic Drawing：将所选本地图形或嵌套元件实例在当前图层、当前 Cel 内前移 / 后移一层；Scene & Animation 2D：将所选场景实例在所属场景图层内前移 / 后移一层。3D 模式不执行层级排序 |
| `←` / `→`、`↑` / `↓` | Scene & Animation 3D：切换到 3D 或点击舞台后，左右横移或沿当前镜头中心视线前进 / 后退；方向随镜头旋转和俯仰同步改变，按住可连续平滑移动，配合 `Shift` 以 4 倍速度移动 |
| `G` / `R` / `S`，再按 `X` / `Y` / `Z` | Scene & Animation 3D：沿当前坐标系的指定轴移动 / 旋转 / 缩放所选实例；缩放固定使用局部轴；左键或 `Enter` 确认，右键或 `Escape` 取消 |
| `F` | Scene & Animation 3D：平滑聚焦全部选中实例；能完整显示时保持 100%，过大时自动缩小适配 |
| `Delete` | 删除舞台全部选择，包括 Scene & Animation 场景实例和 Basic Drawing 混合选择 |

空间键盘变换过程中转到文本或数值输入框输入时，会先取消变换并恢复原值，不产生撤销记录，当前按键仍交给输入框。

Typing in a text or numeric editor during a spatial keyboard transform cancels the transform without an undo entry, restores its original values, and leaves the key with the focused editor.

### 工具快捷键方案

进入 `Settings → Shortcuts / 设置 → 快捷键`，可选择方案、创建/重命名/删除自定义方案、分配或清除快捷键。点击设置底部的“保存”启用方案。搜索框按命令名或快捷键筛选当前分类；内置方案只读，点击 `New / 新建` 建立可编辑副本。命令列表支持 `Enter` 打开绑定编辑，长行悬停显示完整内容；拖动滚动条或点击轨道可浏览。录入无效或保留按键时会清除待应用绑定并禁用绑定确认按钮，避免误用上一次合法按键。绑定提示显示在「分配」和「清除」按钮左侧，悬停可查看完整提示。

「重置」将当前自定义方案的全部绑定恢复为它所基于的内置方案的默认值。点击「保存」应用，或点击「取消」放弃。

Shortcut profiles are applied with **Save** in Settings. Search by command name or key within the selected category. Built-in profiles are read-only; **New** creates an editable copy. Enter edits the selected command, and invalid key capture clears the pending gesture instead of retaining an earlier valid gesture.

传统 Flash 工具键：

| 按键 | 工具 | 按键 | 工具 |
| --- | --- | --- | --- |
| `V` | Black Arrow（整对象选择） | `A` | White Arrow（路径编辑） |
| `Q` | Free Transform | | |
| `Space`（按住 / hold） | 临时平移 / Temporary pan | `R` | Rectangle |
| `O` | Ellipse | `N` | Line |
| `P` | Pen | `Y` | Pencil |
| `T` | Text | `B` | Brush |
| `K` | Fill | `S` | Ink Bottle |
| `I` | Eyedropper | `G` | Gradient |
| `E` | Eraser |  |  |

可切换 `Number Keys` 方案，也可复制内建方案后创建自定义方案。面板采用双栏布局：左侧按全部、工程文件、编辑、绘图工具、工具组、绘制、视图与时间轴分类，右侧按“命令 / 快捷键”显示所选分类。切换分类仅筛选显示，快捷键冲突仍检查整个方案。除工具外还支持自定义以下已有操作：

- **文件**：新建、打开、保存、另存为。
- **编辑**：撤销、全选、剪切、复制、粘贴、删除、转换为元件、前移一层、后移一层。
- **面板**：显示或隐藏检查器、时间轴。
- **时间轴**：播放 / 停止、上一帧 / 下一帧、播放范围首帧 / 末帧、插入帧 / 删除帧、插入关键帧 / 清除关键帧 / 插入空白关键帧。
- **绘制**：减小 / 增大绘制宽度。

内建方案仍保留原默认键；已有自定义方案加载时自动补齐新增命令的默认绑定，已明确清除的绑定不会恢复。改键或清除后，旧按键不再执行该命令；菜单中的快捷键提示随方案更新。同一组合键冲突时可确认替换原绑定，仍受当前工作区、焦点及正在进行的舞台操作限制。文本和数值编辑器保留自己的复制、粘贴、选择与撤销键。

`Ctrl+1`–`Ctrl+9`、`Space`、`Escape`、`Tab` / `Shift+Tab` 和 `Alt+F4` 仍为工作区或交互保留键；`Enter` 仅可绑定播放 / 停止（在输入框或按钮上仍用于输入确认或按钮激活）。可以将 `F`、小键盘视图键或方向键绑定给命令。焦点和视图需要使用这些键执行固定交互时，优先执行该交互。例如 `F` 在 3D 视图中仍用于聚焦，方向键在舞台或时间轴中仍可用于相机移动、微移选区或跳转关键帧。

## 14. 常见问题

### 无法绘制

依次检查：

1. 是否位于 `Basic Drawing`。
2. 当前是否为普通绘制图层，而不是 Folder 或 Mask 的错误目标。
3. 图层是否可见、未锁定。
4. 当前帧是否允许写入；需要新 Cel 时先按 `F6` 或 `F7`。
5. 是否正在播放动画、编辑文本或操作输入框。

### 选择不到对象

- 检查图层和父文件夹是否锁定。
- 检查对象是否位于嵌套实例中；本地几何优先，双击实例可进入源对象。
- 未拆散 SVG 只能作为整体选择。
- Outline 不会禁止选择，但 Mask 和可见性会影响实际显示内容。

### 混合模式看不到预期效果

- 混合需要下方存在可见像素；确认图层顺序和可见性。
- 检查 Folder 或 Scene Layer 是否作为整体隔离混合。
- 检查 Mask 是否先裁掉了内容。
- 临时切回 `Normal` 可区分材质问题与混合问题。

### Fill 或 Stroke 颜色模块不显示

- 用 `F1` 展开检查器。
- 在 `Basic Drawing` 或 `Scene & Animation` 的二维正面视图中，选择绘制工具或可编辑图形。
- 在基础着色面板顶部点击 `Fill` 或 `Stroke` 目标。
- 滚动检查器，确认图层混合面板下方的基础着色区域已展开。

### 播放时内容被提前修改

这通常是保持曝光机制导致的。关闭 Auto Key 时，在普通保持帧编辑会修改来源 Cel。需要从当前帧开始变化时，先建立关键帧，或开启 Auto Key。

### 找不到导出元件或导入元件的命令

- 导出命令要求存在可导出的当前元件：在 Vault 中右键元件，或在舞台右键菜单的 `Symbol / 元件` 组中使用导出项（作用于当前元件）。舞台右键菜单的 `Symbol / 元件` 组中没有可用导出项，通常说明当前没有活动的可导出元件。
- Vault 的 `SVG 素材` 分类提供放置、从源更新、替换来源、独立副本和删除；素材本身不提供元件导出。
- 在 Vault 的 `图片` 分类中，右键菜单提供 `Place`、`Import Settings...`、从源更新、替换来源、独立副本和删除。要打散图片，先放置并在舞台上选中图片，再执行 `Break Apart`（`Ctrl+B`）。
- `Import Symbol File...` 位于舞台右键菜单的 `Symbol / 元件` 组，且始终可用；如果看不到，请确认是在舞台画布上右键，而不是在时间轴、Vault 或检查器上右键。
- 误把 `.V2DSymbol` 当成 SVG 打开会失败：它是有独立格式版本的压缩包，请使用导入命令，而非 `Import SVG...`。

### 性能或渲染异常

Release 构建的原生编辑器直接使用优化后的 JIT 代码，并启用持续低延迟垃圾回收，减少绘画或播放途中首次触发循环重编译和阻塞式完整回收带来的尖峰。代价是冷启动时会多做一些编译，短期内也可能保留更多内存；系统内存紧张时仍可能发生回收停顿。Release 命令行回归使用与编辑器相同的策略，不降低几何精度、采样数量或性能预算；源码 Debug 构建仍保留调试编译设置。

Release builds of the native editor use optimized JIT code from the outset and sustained low-latency garbage collection to reduce interaction-time compilation and blocking full-collection spikes. Cold startup may do more compilation and transient memory use can increase; memory pressure can still cause pauses. Release CLI regressions use the same policy without reducing geometry quality, sampling or performance budgets; source Debug builds retain their debugging compilation settings.

长笔画的软笔刷会并行计算互不依赖的透明度层与拟合片段，再按原顺序写回可编辑路径；单核模式与多核模式保留相同的控制点、颜色和透明度层次，原有最大耗时预算保持不变。

Long soft-brush strokes compute independent opacity layers and fitting spans in parallel, then append editable paths in their original order. Single-worker and multi-worker execution retain identical control points, colors and opacity ordering, with unchanged maximum-time budgets.

笔刷提交微基准在三次暖机后、七次计时前清理先前功能回归留下的堆，避免把已关闭测试窗口的存活对象扫描归因于当前笔画。七次测量仍全部计入最大耗时，包括其中发生的 GC，并输出每个样本的耗时和各代回收次数；每笔仍使用新空场景，计时覆盖撤销快照、完整构建与提交整理。

The brush commit microbenchmark collects the prior functional tests' heap after three warmups and before seven timed samples, isolating earlier closed test windows from the current stroke. All seven samples still count toward the maximum-time budget, including any in-sample GC; individual times and per-generation collection counts are logged. Every stroke still uses a fresh empty scene and includes the undo snapshot, full build and commit normalization.

- 填色桶图标绑定到系统鼠标光标，由 Windows 跟随指针显示，不再作为舞台覆盖层逐帧绘制；仅移动填色光标不会触发舞台重绘。光标保留当前填色颜色与原命中点，按颜色、主题和 DPI 缓存；区域悬停预览和填色动画保持不变。填色光标的流畅度与舞台 `Render FPS` 读数分离。
- The Fill bucket is a Windows cursor rather than a Stage overlay, so moving it alone does not repaint the Stage. It retains the active fill color and original hotspot and is cached by color, theme and DPI. Region hover previews and fill animations are unchanged; cursor smoothness is independent of Stage Render FPS.

- 填色、文本、吸管等工具的悬停反馈也会合并最新指针位置并主动排入 UI 队列，不再仅由 16ms 定时器推进。文本与吸管使用系统光标，其移动频率不等于舞台 `Render FPS`；静态画面不会为提高读数而空转重绘。120 FPS 以上的实际表现仍需在目标场景、输入设备与渲染设备上实测确认。
- Fill, Text and Eyedropper hover feedback also coalesces the latest pointer position into the UI queue instead of relying only on the 16 ms timer. Text and Eyedropper use system cursors, whose motion rate is not Stage Render FPS. Static content is not continuously repainted to inflate the counter; performance above 120 FPS still requires measurement with the target scene, input device and renderer.

- 线条、贝塞尔边界、选择拖动、二维变换和自由绘制预览会合并连续输入，只处理最新待处理位置，并主动排入 UI 队列，不再仅等待 16ms 预览定时器；定时器仍作为兜底。硬件渲染的交互同步呈现门槛为 5.5ms，不降低曲线采样精度、抗锯齿或最终画质。该门槛不是实测耗时或 180 FPS 保证；底部 `Render FPS` 统计实际完成绘制的频率，静止时不会为提高数字而持续空转重绘。
- 在全 `Normal` 混合的 2D 绘制中，舞台会把稳定底图保留在 Direct2D GPU 资源中；笔刷预览、填色/线段首移预览、选区、贝塞尔控制柄和工具光标作为实时覆盖层更新。首移只平移缓存几何并复用底图，避免先重建整幅场景再显示位移。
- Reference 3D 播放会启用有界的工作区帧缓存：已经绘制过的组合帧会保留为当前 Direct2D 目标上的 GPU 位图，后续播放或循环命中时只提交整帧位图，再绘制选区和交互覆盖层。帧缓存不跨窗口、尺寸、相机、灯光或工程编辑复用；这些状态变化会自动清空，缓存达到内存上限时按最早使用顺序淘汰。
- Reference 3D 停止播放且舞台空闲时，会按后续播放顺序逐帧预渲染邻近帧；预渲染帧在切换到对应播放头时直接复用 GPU 位图。相同窗口尺寸下，连续预渲染会复用兼容渲染目标和绘制资源，减少逐帧重建；窗口尺寸改变、渲染设备重置或关闭舞台时会释放这些资源，不改变预渲染分辨率。复杂帧每次只预取一帧，慢帧完成后会短暂让出 UI；正在编辑、镜头过渡、光学交互、遮罩或软件合成状态下会自动暂停预渲染。
- Reference 3D 的密集 Normal 场景（通常超过 100 个绘制项）会在线程池中并行准备渲染计划，并在满足条件时并行栅格化独立瓦片；最终仍由单个 Direct2D 目标按原始深度顺序提交，以保留遮挡、透明度、渐变和光照结果。连续播放时，高密度 CPU 栅格可使用约 0.7 倍预览分辨率。播放中手动缩放后，本次播放会按舞台分辨率绘制，复杂画面的帧率可能下降。暂停、停止和工作区预渲染使用完整分辨率。含复杂混合、畸变、组合遮罩、拖动预览或上下文图层时自动使用精确路径。连续播放时会跳过不会被下一帧复用的整帧 GPU 拷贝；停止播放后可用工作区预渲染缓存按帧直接回放。
- 精确布尔拓扑、填色边界和最终贝塞尔几何仍由 CPU 在提交阶段计算；GPU 负责缓存、变换、栅格化和交互反馈，因此预览提速不会降低最终矢量精度。
- 非 `Normal` 混合模式使用软件合成，大画布和多层效果可能比全 Normal 慢。
- Direct2D 创建失败时会自动回退到 GDI，功能仍可使用但性能可能下降。
- 极端舞台缩放（约 16× 以上）会收窄滤镜合成的 `padding` 以控制内存；当滤镜区域超过约 400 万像素时，GPU 滤镜光栅器会让位给 CPU，单帧可能达到数秒。这是既有的 CPU 回退成本，不是卡死，缩放、平移和保存仍可继续。
- At extreme Stage zoom (roughly 16x and beyond), filter compositing narrows its padding to bound memory. When the filtered region exceeds about 4 million pixels the GPU filter rasterizer hands off to the CPU, so one frame can take seconds. This is the existing CPU fallback cost rather than a hang; zooming, panning and saving still work.
- 查看 `logs/native-*.log` 中的 Direct2D、GDI fallback 或未处理异常信息。

### 崩溃诊断报告

软件遇到未处理错误时会自动在程序目录的 `logs/crashes/` 下写出一份崩溃报告（`crash-<日期>-<时间>-pid<进程号>.txt`）。报告与常规日志分开保存，包含：

- 崩溃来源（UI 线程、后台线程、启动致命错误）、发生时间与是否终止进程。
- 进程与运行环境：进程号、命令行、工作目录、操作系统与架构、.NET 版本、进程运行时长、内存与 GC 堆占用。
- 已加载模块及版本。
- 完整异常链：外层异常、每一层 `InnerException`、聚合异常的各成员以及各自的调用栈（含 `HRESULT`）。
- 最近约 120 条用户操作记录（工具切换、选区、跳帧、工程打开/保存等），用于还原崩溃前正在做什么。
- 崩溃前最后 200 条日志行，并附完整日志文件路径。

报告会覆盖最常见的崩溃通道：UI 线程未处理异常、后台线程未处理异常、启动阶段的致命异常，以及被遗漏的 Task 异常。需要更细的排查时，可设置环境变量 `V2D_LOG_FIRST_CHANCE_EXCEPTIONS=1` 启动，额外记录所有首次 Chance 异常（包括被后续代码捕获的异常），用于定位异常最初抛出的位置；该选项日志量较大，仅在排查时临时开启。

报告以纯文本写出，可直接附在问题反馈中。若报告未生成，`logs/native-*.log` 仍保留崩溃时的 fatal 记录与报告路径。

命令行原生回归（`--bench`、`--bench-*`）需要使用源码构建。向正式版传入这些参数时，编辑器会提示改用源码构建并返回非零退出码。源码构建运行回归用例时，异常会写入标准错误和常规日志，进程以非零退出码结束，不弹出需要人工关闭的崩溃对话框。自动化执行应同时检查退出码与性能预算结果。

## 15. 当前限制

- 当前复杂形状使用确定性的自动轮廓匹配，尚未提供 Adobe Animate 的 Shape Hints（a-z）和 Angular/Distributive 手动混合模式。自动结果不符合预期时，应像 Animate 官方建议一样增加中间关键形状来约束变化。
- 通用路径节点编辑尚未覆盖所有对象类型；文本和未拆散 SVG 不开放内部节点。
- Scene 时间轴普通内容层在恰好包含一个场景实例时支持传统补间，不支持形状补间；多个实例需分到独立图层。元件图层中的单个嵌套实例可创建传统补间；形状补间只适用于本地矢量内容。
- 单个元件可导出为静态 SVG 或可再次导入的 `.V2DSymbol` 元件包。要输出场景或元件的一段动画，请用“文件 → 导出动画…”并设置取景、帧范围和格式。保留可编辑工程时请保存 `.v2d` 文件或完整工程目录。
- `.V2DSymbol` 以元件为粒度：包内只包含所选元件及其嵌套引用的元件，不会带上引用它们的场景、场景实例或时间轴播放设置。导入是“新增”而非“替换”，无法用它对已有元件做覆盖式更新。
- 复杂 SVG 拆散是有限精度转换，无法保证与原始滤镜或混合效果逐像素一致。
- 非 Normal 混合依赖软件合成，复杂场景的实时性能低于 Direct2D Normal 路径。
- 更复杂的自动对齐规则和持久 GPU 几何缓存仍在持续完善。

## 16. 操作原则速查

- 先确认工作区，再确认活动图层和播放头。
- 先选 `Fill` 或 `Stroke`，再改材质。
- 需要从当前帧开始变化时，先建立 Cel 或开启 Auto Key。
- 图层颜色用于编辑识别，材质颜色才会进入作品。
- Outline 和 Onion Skin 都是编辑辅助，不修改工程几何。
- Scene 实例引用源元件；修改源会影响所有引用。
- Mask 先裁切，Blend Mode 后合成。
- 保存为文件夹工程时保持整个工程文件夹结构完整；保存为 `.v2d` 时只需保管这一个文件，系统托管工作区会自动维护。

## 17. 源码发布管理器

在 **发布** 页勾选插件。选择 **引擎（EXE）** 将勾选项随单个 EXE 发布，留空即可打包基础引擎。选择 **仅打包插件（.V2DPlugin）** 为每个勾选项生成独立文件。默认目录分别为 `artifacts/release` 和 `artifacts/extensions`。通过 **已验证结果** 下拉框逐一查看大小和 SHA-256。引擎包不设固定大小上限。独立 MC 包需要发布签名密钥。

In **Publish**, select **Engine (.exe)** to include the checked plugins in one EXE or leave the list empty for the base editor. Select **Plugins only (.V2DPlugin)** for one file per checked plugin. Use **Verified result** to inspect each file’s size and SHA-256. A standalone Minecraft Scene package requires the publisher key.

打开管理总览后，「Cloudflare 额度」会显示四项用量、上限和剩余额度。Pages 按 UTC 自然月统计本站部署记录，以每月 500 次估算剩余次数。Workers 请求数和 D1 读写行数按账户统计，每天北京时间 08:00 重置。用量大于零但不足 0.1% 时显示「<0.1%」，达到 80% 时提示「接近上限」，达到 100% 时提示「已达上限」。

点击「刷新额度」可重新查询。刷新期间保留上次结果，若请求失败，面板会标明当前显示的是上次结果。统计可能延迟，账户实际构建余额和计费以 Cloudflare 为准。

在「版本日志」中，每个可下载版本的日期旁会显示对应 EXE 在 GitHub Releases 上的累计下载次数。搜索框旁的总数包含所有已登记的安装包，不随搜索结果变化。点击刷新图标可重新读取。下载次数可包含同一用户的多次下载，不计源码压缩包和其他附件。仅有日志的版本不显示下载量，统计缺失时显示「暂无数据」。

桌面后台遇到网络或服务器错误时，会尝试从 GitHub 直接读取公开的发行记录。刷新失败时，只有成功读到过数据才会显示上次的下载量。刷新统计本身不会下载安装包。

源码维护者可运行 `scripts\run-release-manager.ps1` 打开独立 Release Manager；需要独立应用文件时运行 `scripts\publish-release-manager.ps1`，默认输出 `artifacts\release-manager-exe\ReleaseManager.exe`。它可以创建严格三段式版本号、管理中英文结构化 Release Notes、控制各版本是否在程序内显示、编辑中英文鸣谢、使用正式公告面板预览（含鸣谢），并调用唯一的单 EXE 发布流程。公告编辑、鸣谢编辑和预览的初始语言跟随软件界面语言设置，仍可分别切换 `English / 简体中文`。

点击 `Save Version` 会把所选版本设为当前源码版本，并同步 `Directory.Build.props` 中的四个版本属性；中英文分区的增删移动和条目数量会保持对齐。鸣谢在 `Acknowledgements` 页编辑，同样支持中英文标题、摘要、分组与名单，并可整体关闭以回退到内置默认鸣谢。新建版本的占位说明可以先保存，但替换前不会允许正式发布。工具会在保存和发布前检查源码文件是否被外部修改；发布取消采用协作式提交边界，正式文件替换开始后会完成校验再返回。`Preview` 直接读取内存草稿，编辑后无需先保存即可查看最终效果。引擎正式输出仍只能位于 `artifacts\release` 或明确选择的空目录，仓库根目录开发启动器不会被替换。完整工作流和数据职责见 [Release Manager](RELEASE_MANAGER.md)。

右侧检查器不显示滚动条；内容超出面板时可使用鼠标滚轮浏览下方参数。

右侧检查器的一级分类为**属性、外观、镜头、场景**。侧栏常驻展开**对象、工具、文档**三个同级子项；三个子项共用次级底色，当前项另有选中标记，不使用遮挡正文的弹出菜单。对象显示当前对象／元件／图像／文字与普通补间的属性；工具集中管理笔尖、笔刷大小、压力平滑、混色、铅笔和形状绘制参数，文本工具提供新建文字的默认字体、字形、字号与对齐；选中文字的排版在对象页独立编辑，互不覆盖；文档始终可手动打开，不要求先取消对象选择。切到其他一级分类时仍可直接点击任一属性子项。外观集中管理填充、描边颜色、线宽和渐变。场景页保留场景、播放和适用的灯光设置，镜头页保留相机列表、构图和镜头补间，物理尚未实现，入口暂不显示。

“属性 → 对象”的默认摘要与相机、文本面板采用统一的图标标题、分隔线和字段对齐。没有选区时只显示“未选择对象”，不再堆叠舞台提示或空图层／原子数；选中后突出对象类型与编号或元件名称，下面显示所属图层及几何原子数（元件实例显示变换摘要）。绘制对象总数与当前选区分开标注，不代表选中数量；长名称和完整变换可悬停查看。此区域只读，不改变工具默认值、文档状态或当前分类。

The default **Properties → Object** summary shares the camera/text panel styling. With no selection, it shows **No object selected** instead of additional guidance. A selection presents its type/ID or instance name, layer and geometry atom count (instance transform summary for symbols). **Drawing objects** is the total, not the selection count. Full names and transforms are available in tooltips; this read-only summary never changes tools, document data or navigation.

单选文本或编辑文本时，对象页隐藏顶部的对象摘要，可在「文本」区调整字体和排版。

Selecting a single text object or editing text hides the summary at the top of the Object page. Use the Text section to adjust font and layout.

“对象”页先展示对象限定的参数，统一的“位置和大小”放在面板最底部，默认展开，点击标题可展开或收起；切换选区和刷新数值时保留当前展开状态。普通矢量图形、线条、路径、自由形状、笔刷／混色笔触、文本、位图、SVG 和 2D 元件实例都可直接编辑中心 X／Y、局部宽／高及旋转。位置和尺寸使用 px（文档像素），不随舞台缩放变化；旋转仍使用度（°）。展开后，X、Y、宽度、高度和旋转的输入框及单位持续显示。单选可开启“保持宽高比”，多选只允许整体等比缩放，旋转字段改为相对的“旋转增量”。局部填充／描边选择仍编辑整个对象，文本在正常局部缩放后保留可编辑文本类型。专用文字、图片和实例参数仍保留在下方；SVG、位图和实例不提供无效的外观入口。

所有对象的「位置和大小」统一使用左侧箭头、右侧标题的折叠栏。展开后，X／Y 可分别编辑。宽、高之间的小锁控制等比缩放，上下斜线分别指向对应的字段。悬停折叠栏标题可查看编辑范围。拖动数值时即时预览，松手后可一次撤销，按 Esc 可取消本次拖动。

All objects share the **Position and Size** section. Edit X and Y independently. The lock between Width and Height keeps the aspect ratio during resizing. Hover over the section title for the editing scope.

Geometry scrubbing previews changes immediately, commits one undo entry on completion and restores its snapshot on Escape. Units appear once, inside the numeric field.

选中填色区域时，对象页标题显示“形状”，可在可折叠的“外观”区通过“形状颜色”编辑填色。同时选中打散的填色和描边时，标题仍显示“形状”，并提供“描边颜色”和“宽度”。宽度可拖动滑条，也可点击右侧数值精确输入，单位为 pt。点击色样可在对象页打开色板，标题右侧的“更多”可打开完整的颜色通道和渐变设置。多选时，不同的颜色、描边宽度和不透明度分别标记为“混合”，编辑应用到选中的对应部分。连续线宽／不透明度编辑沿用单次撤销和 Esc 取消。 / Selecting a fill opens **Shape** in the Object inspector. Expand **Appearance** to edit the fill under **Shape Color**. Selecting both a separated fill and stroke keeps the **Shape** title and adds **Stroke Color** and **Width**. Drag the width slider or click its value to enter an exact width in pt. Use **More** beside the section title to open the full Appearance page.
选中直线时也使用紧凑的「直线 → 外观」入口，只显示描边颜色、宽度滑条和不透明度，不再显示无效的填色行。 / Selecting a line uses the same compact **Line → Appearance** layout with stroke color, width and opacity only.

带右侧数值的滑动条可直接点击数值输入，空闲时显示数值和单位，悬停或获得焦点时显示输入框。此交互用于描边宽度、铅笔平滑、网格不透明度、元件 Alpha、空间材质、时间轴帧宽及颜色设置中的对应字段。对象材质与绘制工具默认材质分开保存，激活工具或取消选区会恢复工具原有的颜色、线宽和渐变。 / Click a slider’s value to type an exact number. The field shows the number and unit at rest, and its input outline appears on hover or focus.

路径、自由笔触和混色笔触的变换已存入几何，因此宽高显示整对象的轴对齐边界、旋转使用增量而不伪造绝对角度；线条编辑长度和方向，选择高度只读，粗细可在对象快捷区或完整“外观”页调整。绘制对象与元件实例混选时，提示分开选择后编辑，不会只修改混选的一部分。

数值编辑沿用现有撤销、关键帧／曝光与 Auto Key 流程；长按步进或拖动数值结束时统一提交，取消交互不修改对象。播放中、图层锁定、正文编辑中或 3D 视图下，通用 2D 变换字段禁用；3D 实例仍通过原有空间变换面板编辑。

单独选中位图时，对象页展示图片属性和“位置和大小”。“源文件”“图片导入设置”和“位置和大小”可通过标题左侧的箭头展开或收起。源文件栏显示文件名，悬停可查看完整路径。位图的“图片 → 显示方式”可直接切换“平滑／像素风格”，并同步舞台与缩略预览。此项是图片资产设置，会应用到同一资产的所有放置对象，可撤销；不会更改对象的位置和自定义尺寸。像素密度、最大尺寸及透明处理仍通过“图片导入设置”调整。

工具页的说明文字会随栏宽换行。工具设置、吸附、形状设置、笔尖、笔触与混色按当前工具显示，点击各自的标题可独立展开或收起。有参数的工具复用真实设置：形状的保持宽高比，形状／直线／钢笔的共享吸附开关，直线／钢笔的角度步长，以及橡皮擦的描边／填充目标；这些入口与原工具栏双向同步，不创建第二份默认值，也不修改已有选区。多边形／星形的边数、铅笔平滑、笔刷和混色设置仍由原面板提供。吸附总开关关闭时，依赖选项禁用；角度吸附未启用时，角度步长禁用。选择、套索、自由变换、3D 变换、变形、填充、墨水瓶、吸管、渐变和吸附点没有独立且已实现的其他参数时，显示其实际用法及适用的“对象属性”／“外观”入口，不添加虚假的容差等控件。手形提供视图缩放按钮，不编辑文档。选择黑箭头或白箭头时打开外观页，选择绘制工具时打开工具页；选中对象时打开“属性 → 对象”，随后仍可手动切换页面，普通刷新不会抢回对象页。

选用矩形、椭圆、三角形、多边形或星形后，可在“属性 → 工具”页直接查看新形状的填色和描边。点击色样打开色板，选择填充颜色、填充渐变或描边颜色。色板里的修改仅应用于接下来绘制的形状。线宽可在“外观”页调整。

直线、钢笔、简易钢笔和铅笔在“属性 → 工具”页显示描边色样。普通笔刷、压力笔刷和混色笔刷显示笔触的填色色样。点击色样即可在工具页为后续笔触调色。直线、普通笔刷和压力笔刷也可在色板中选择各自支持的渐变。点击“外观”进入完整调色面板，对应的描边或填色会自动选中，线宽或笔刷大小也可在这里调整。

Before drawing a rectangle, ellipse, triangle, polygon, or star, open Properties → Tool to see its fill and stroke. Click a swatch to choose a fill color, fill gradient, or stroke color for new shapes. Set stroke width in Appearance.

**Panel coverage:** object-specific settings appear first; the shared Position and Size section is last and expanded by default. Its numeric fields and units stay visible while expanded. Click its header to expand or collapse it; selection changes and value refreshes preserve its expansion state. Position and size use document pixels (px), independent of stage zoom; rotation uses degrees (°). The Object page edits center position, size and rotation for vector shapes, text, bitmaps, imported SVGs and 2D instances. Multiple selections use proportional group scaling and relative rotation; partial geometry selections edit the whole object. Native text remains editable. Existing undo, held exposure and Auto Key rules apply, with one commit per completed numeric gesture. Paths and brush geometry use bounds and incremental rotation; line thickness remains in Appearance. Mixed geometry/instance selections must be edited separately. Locked layers, playback, active text editing and 3D views disable these 2D fields. Bitmap display mode is directly editable and shared by all placements of the same image asset; advanced import settings remain in the existing dialog. Every tool retains its context help and existing settings, without dummy controls. Object selection reveals Object; ordinary refreshes do not override manual page choices.

右侧分类栏使用单色矢量图标：滑杆对应属性入口，属性下的标签对应对象、扳手对应工具、原来的列表图标对应文档；调色板对应外观、视频对应镜头、场景图标对应场景。分类栏保持 38 逻辑像素宽，不随语言加宽；三个子项使用统一次级底色、较小图标和紧凑尺寸，纵向时通过缩进与细引导线归属属性入口，并与下方常驻分类留出间隔；窄栏仍使用横向子导航，当前项使用主题高亮与侧边标记。完整名称通过悬停提示及无障碍名称提供。所有导入图标统一使用主题色，而非素材自带的固定颜色，尚未实现的物理入口不显示。图标已随应用内置，不需要安装图标字体。

The 38-logical-pixel category rail uses monochrome vector icons. Sliders identify Properties; its Object, Tool and Document pages use a tag, a wrench and the existing document-list icon. The group uses a shared secondary surface, smaller icons and compact buttons, with indentation and a guide line in the vertical rail plus extra separation from permanent categories. The compact horizontal row keeps the same child styling and active marker, with full names in tooltips and accessible names. Imported icons follow theme colors rather than fixed source colors. The group stays expanded while you browse other categories. Theme and language changes do not widen the rail. The unfinished Physics entry is hidden, and no icon-font installation is required.

右侧检查器在常规窗口中比原布局加宽一个分类栏（38 逻辑像素），展开总宽上限为 410 逻辑像素；窄窗口仍自适应收缩，保留原有 272 逻辑像素下限。所有分类页共用该宽度，切换分类不改变舞台宽度；字体、控件高度及图标栏宽度不变。

The right inspector gains one category-rail width (38 logical pixels) in regular windows, with an expanded width cap of 410 logical pixels. Narrow windows still adapt down to the existing 272-logical-pixel minimum. All category pages share the same width, so switching categories does not resize the stage. Fonts, control heights and rail width remain unchanged.

在“属性 → 文档”的“文档与图层”页，顶部显示工程名称、保存状态和场景摘要。已保存的工程可将鼠标悬停在工程名称或保存状态上查看路径。点击工程名称可重命名，`Enter` 提交、`Esc` 取消。“当前工程”、“当前图层”和“画布与背景”默认展开，可分别收起。混合模式支持撤销，点击“设置画布与背景”打开设置窗口。“播放设置”默认收起，悬停标题可查看适用范围。各区在本次运行中保留展开状态。普通刷新不会离开文档页，选中对象时打开对象页，切换黑箭头或白箭头时打开外观页。内容超出窗口时可滚动，文档与其他页面互斥显示。

概览明确将对象数和帧数标为“当前编辑”范围，不将本地对象为零等同于嵌套元件中也没有作品。层级树支持按图层名、对象类型或可解析的对象名搜索；搜索时展开命中的分支。使用“加载更多图层和对象”继续查看，仍有效的选择、折叠状态和顶部行会保留。窗口隐藏期间的刷新会合并，重新打开或主动定位时同步。主动定位未展示的图层或对象时自动扩页。没有场景时显示真实空态，不显示示例对象。

The overview counts objects and frames in the current edit scope. Nested symbols may still contain artwork when the local count is zero. Search the Hierarchy by layer name, object type or resolved object name. Matching branches expand automatically. Press `Enter` on a selected layer or object to focus it, just as you would by double-clicking it. **Load more** preserves the current selection and scroll position where possible. The hidden tree catches up when you reopen it or navigate directly to an item.

Open **Properties → Document** for **Document & layers**: project name, actual save state and location, current scene and layer, blend mode, and canvas/background status. Refreshes preserve this page. Selecting an object opens Object. Activating either selection arrow opens Appearance. Click the project name to rename it (`Enter` commits; `Esc` cancels). Blend mode keeps the existing layer editing and undo path. **Set canvas & background** opens the real settings dialog. The collapsible project overview presents existing statistics and asset counts. Overflow scrolls, and document content remains mutually exclusive with other pages.

笔刷和形状等绘制工具的参数统一在“属性 → 工具”页。文本面板采用与相机面板一致的图标标题、编辑范围摘要和“内容／字符／段落”折叠分区；不再重复堆叠通用工具标题和长说明，完整编辑范围提示可悬停查看。字段保持统一高度与留白，字号显示 pt，折叠只影响显示，不清除参数。选择文本工具时，该页显示“静态文本”，按“字符／段落”分组提供字体、字形（常规、粗体、斜体、粗斜体）、字号（4–512 pt）和左／中／右对齐；这些是新建文本的默认值，即使同时选中了已有文本，也不会修改它或增加文档撤销记录。“属性 → 对象”只在选中单个文本或编辑文本草稿时显示对应排版，修改仅作用于当前文本，不反向覆盖工具默认值。进入已有文本编辑、切换选区或继续输入，都不会把对象参数带入下次新建文本；新建文本使用工具默认值。字号拖动或按住箭头在结束时一次应用，取消不提交。填充与透明度继续在“外观”页设置，不重复建立颜色状态。当前没有实现动态／输入文本、字距／自动字距、字体嵌入、文本专用抗锯齿选项、上下标、段落缩进或文本滤镜，不提供无效控件。选中对象或开始文本编辑时打开对象子项；激活绘制工具时打开工具页，切换黑箭头或白箭头时打开外观页。对象入口在再次选中对象或编辑文本后启用。

字体下拉框用各自的字体显示字体名称。字形下拉框用当前字体预览常规、粗体、斜体和粗斜体，当前字体缺少对应字形时使用替代字体。收起后仍显示当前选项的预览。 / The Font selector shows each family name in its own font. The Style selector previews Regular, Bold, Italic, and Bold Italic in the selected family, with a fallback when that family lacks the style. Both selectors keep the current preview visible when closed.

选中文本工具后，可展开“字符／段落”下方的“外观”，通过“字体颜色”旁的色块设置新建文本的颜色，再在舞台上拖出文本框。文本框创建后，对象页中的色块用于编辑当前草稿。 / After selecting the Text tool, expand Appearance below Character and Paragraph and use the swatch beside Font Color to set the color before drawing a text box on the Stage. The swatch on the Object page then edits the current draft.

“字体颜色”标签和色块随“外观”分区一起显示或隐藏。检查器变窄时，段落对齐按钮、图层混合模式和颜色编辑区会随可用宽度收窄。 / The Font Color label and swatch appear together when Appearance is expanded. Paragraph alignment buttons, the layer blend mode selector, and the color editor adjust to the available inspector width.

文本对象页中的“外观”和“位置和大小”可通过标题左侧的箭头展开或收起。编辑文本时，拖选字符后可通过“字体颜色”旁的色块调整所选字符的填色。段落对齐应用于光标所在段落或选区覆盖的段落，不透明度应用于整个文本框。 / On the text Object page, use the arrow to the left of Appearance or Object Transform to expand or collapse the section. While editing text, select characters and use the swatch beside Font Color to change their fill. Alignment applies to the paragraph at the caret or the paragraphs covered by the selection. Opacity applies to the entire text box.

文本面板顶部的“内容”分组默认展开，支持输入和粘贴多行文字。收起后保留输入内容，工具页和对象页分别记住该分组的展开状态。工具页中的内容作为新建文本框的初始文字。对象页中的内容与舞台当前文本同步，可在面板或舞台按 `Ctrl+Enter` 提交，按 `Esc` 取消。 / The Content section at the top of the Text panel opens by default. Type or paste multiple lines and collapse the section to save space. It keeps the text, and the Tools and Object pages remember their own expansion states. Content on the Tools page supplies the initial text for new boxes. Content on the Object page stays in sync with the text on the Stage. Press `Ctrl+Enter` in either editor to commit or `Esc` to cancel.

文档页用明亮文字显示标题、工程名称和实际数值，次级文字显示字段名、路径、统计标签与操作提示；未保存状态使用警示色。次级色按面板背景保持可读对比度，跟随深浅主题切换；系统高对比度模式使用系统文字色。

The document page uses primary text for headings, the project name and actual values, secondary text for field labels, paths, statistic captions and hints, and a warning color for unsaved state. Secondary text is contrast-checked against the panel surface and follows light/dark theme changes; system high-contrast mode uses system text colors.

“场景与动画”页采用场景卡片、当前场景标识和实例数量；没有实例时显示可直接添加的空态。播放设置以双列展示帧率／循环和开始／结束帧，沿用真实的播放范围。“镜头”页按镜头设置、变换、显示与预览、2D 视差分区；2D 位置 X／Y 与旋转／缩放并排显示，窄栏改为纵向排列，3D 轴及原有相机参数保留。展开“2D 视差”后，直接显示视差强度、相机 Z、参考平面 Z、保持大小、图层深度列表与可拖动的深度图；近／远方向提示与图层色标帮助识别空间关系。仅水平／垂直响应和推拉深度缩放收在“视差响应”中，展开状态在数据刷新时保持。相机新建、定位、排序、删除、重置、预览及连续编辑仍沿用现有命令与撤销流程。小窗口可滚动，不以隐藏参数替代功能。

**Scene & Animation** uses scene cards, the active-scene indicator and instance counts, with a real Add Instance action in the empty state. Playback presents FPS/loop and start/end frames in two columns using the actual playback range. **Camera** is organized into lens settings, transforms, display/preview and 2D parallax. In 2D, X/Y position and rotation/zoom sit side by side and stack in narrow panels; 3D axes and existing camera parameters remain available. Expanding **2D Parallax** directly exposes strength, camera Z, reference-plane Z, Keep Size, layer depths and the draggable depth diagram. Near/far hints and layer color markers clarify the spatial relationship. Only horizontal/vertical response and dolly depth scaling live under **Parallax response**, whose expansion state survives refreshes. Camera creation, locating, ordering, removal, resetting, preview and continuous edits keep the existing commands and undo path. Smaller windows scroll rather than lose settings.

Properties → Tool owns drawing options and independent defaults for new static text. Character provides font family, Regular/Bold/Italic/Bold Italic and 4–512 pt size; Paragraph provides left/center/right alignment. Properties → Object edits only the selected text or active draft, without changing tool defaults. Existing-text editing and typing preserve its own typography; new text uses Tool defaults. Size scrubbing and held steppers apply once on completion and do not commit on cancellation. Fill and opacity remain in Appearance. Unsupported dynamic/input text, tracking/kerning, embedding, text-specific anti-alias settings, superscript/subscript, paragraph indents and text filters are not presented as working controls. Object also owns other selected-object attributes and ordinary tween curves. Properties → Document is explicitly accessible with or without a selection. Appearance owns fill, stroke color, line width and gradients. Camera retains camera tween curves. Selecting an object opens Properties → Object. Drawing tools open Tool and the black and white arrows open Appearance. Object becomes available when you select an object or edit text. Ordinary refreshes preserve the current page.

Properties → Object hides the top Layer section while a single text object is selected or text editing is active. Use Properties → Document to adjust the current layer’s blend mode.

选中普通图层或灯光补间时，检查器会切换到“属性”显示曲线；选中相机补间时切换到“相机”。清除补间选择后隐藏对应曲线，不修改曲线数据或增加撤销记录。

Selecting a layer or light tween reveals its curve in Properties; selecting a camera tween reveals Camera. Clearing the tween selection hides the curve without modifying it or adding an undo entry.

选中舞台或层级中的对象时，检查器统一跳到“属性 → 对象”，适用于图形、文字、位图、SVG、元件实例及多选，不仅限于图片。选中后仍可手动打开工具、文档或其他分类，普通刷新、同一选区的属性修改与帧变化不会抢回对象页，也不会重新打开已关闭的检查器。切换工具时，对象子项置灰，直至再次选中对象。取消选区时，若当前在对象页，则按当前工具返回外观页（黑白箭头）或工具页。再次点击已选对象或全选可返回对象页。外观页显示当前编辑目标；无选区时说明使用当前绘图外观，选中不支持着色的 SVG／位图时说明原因并禁用编辑器。

Selecting stage or hierarchy objects opens Properties → Object for shapes, text, bitmaps, SVGs, instances and multiple selections. Manual navigation remains available afterwards. Ordinary refreshes, same-selection property edits and frame changes preserve the current page and never reopen a closed inspector. Activating a tool disables Object until you select an object or edit text. Clearing a selection on the Object page returns to Appearance for either selection arrow and to Tool for drawing tools. Clicking a selected object again or using Select All returns to Object. Appearance identifies its editing target and disables unsupported SVG/bitmap material editing with an explanation.

分类页互斥占用检查器正文。点击属性主按钮可恢复上次可用的子项。点击对象子项或按 `Ctrl+Alt+1` 返回对象；重复点击当前对象页保留滚动位置。在导航区按 `Esc` 返回可用的对象页，没有对象目标时按当前工具返回文档页或工具页；禁用的对象子项和快捷键不会进入空面板。悬停不切换；`↑` / `↓` / `Home` / `End` 移动焦点，`Enter` / `Space` 确认并跳过禁用项。`Ctrl+Alt+1`、`2`、`4`、`5` 对应对象、外观、镜头、场景；尚未实现的物理入口不显示，`Ctrl+Alt+3` 不执行空页面跳转。`Ctrl+Alt+6` 打开属性的工具页，`Ctrl+Alt+7` 打开文档页。不适用于当前工作区的分类入口置灰，悬停时提示目标工作区。灰色入口忽略单击，双击可进入目标工作区并打开页面。在场景与动画中打开外观页会直接显示填充、描边和渐变。有绘图编辑目标时可调整这些参数，场景合成视图中的绘图默认值为只读。选中元件实例后，外观页显示实例设置。手动切换工作区仍保留已选分类。打开镜头页、添加灯光或调用绘画色板这类明确编辑命令可定位对应分类。检查器宽度小于 324 逻辑像素时，分类图标放在顶部，对象／工具／文档常驻第二行。笔尖操作在窄栏自动换行，绘图参数保持可访问。

Inspector categories are Properties (Object / Tool / Document), Appearance, Camera and Scene. The unfinished Physics entry is not shown. Clicking Properties restores the last available Properties page. Clicking Object or pressing Ctrl+Alt+1 returns to Object; repeating the current Object page preserves its scroll position. Escape with navigation focus opens Object when available. With no selection, it opens Document for either selection arrow and Tool for drawing tools. Disabled Object navigation and its shortcut never open an empty page. Arrow/Home/End moves focus and Enter/Space activates. Ctrl+Alt+1/2/4/5 opens Object/Appearance/Camera/Scene; Ctrl+Alt+3 has no empty-page action; Ctrl+Alt+6 opens Tool and Ctrl+Alt+7 opens Document. Unavailable categories appear gray. Hover over a gray icon to see the required workspace. Double-click it to switch workspaces and open the page. Appearance in Scene & Animation shows the fill, stroke and gradient controls as soon as it opens. Drawing defaults are read-only in the scene composition view. When a symbol instance is selected, the page shows its instance settings. Manual workspace changes preserve the chosen category. Explicit editing commands may reveal their category. Below 324 logical pixels, the category icons move to the top and Object / Tool / Document stay visible on the second row. Brush-tip actions wrap in narrow panels rather than clipping controls.

笔尖面板使用统一的图标标题和分隔线：预览、笔尖名称、导入和样式选择组成独立区域；传统笔刷的形状、笔尖宽度和角度各占一行，笔触参数另行分组。面板高度随笔尖类型自动调整，窄栏不挤占底部的硬度与压力平滑设置；宽度与大小分别显示 % 和 pt，颜色仍在“外观”页设置。

The brush-tip panel uses the shared icon header and dividers. Preview, tip name, import and style selection occupy their own area; traditional-tip shape, width and angle each have a separate row, followed by grouped stroke settings. Its height follows the tip type so hardness and pressure smoothing remain accessible in narrow inspectors. Width and size show % and pt respectively; color remains in Appearance.

时间轴图层组栏右上角齿轮直接打开较大的图层组排序弹窗，可拖动组标签调整顺序，确认后应用、取消不应用。重命名、颜色与删除保留在图层组右键菜单中。

图层组管理弹窗包含重命名、删除、排序、颜色和恢复默认颜色。配置在弹窗中暂存，确认后通过既有图层组编辑边界统一应用，取消不应用；内置组禁止重命名和删除。名称输入弹窗复用 ModernTextInput，关闭附加焦点下划线并使用主题底色。

在图层组管理窗口顶部选择组标签，下方会列出该组的图层。可以拖动标签或用左右移动按钮调整顺序，同时核对组内内容。所选组名称右侧提供重命名、删除、颜色和重置操作。确认后统一应用修改，按 `Esc` 放弃。

图层组标签超出窗口时采用细窄的主题横向滚动条，无系统箭头和白色轨道，支持滑块拖动、滚轮浏览与标签拖动时的边缘滚动。在标签区滚动时，每格横移 64 个逻辑像素，细小的滚轮输入按比例移动。 The group tab strip scrolls horizontally by 64 logical pixels per wheel notch, with smaller wheel deltas moving it proportionally.

按钮和菜单命令不再添加表示后续弹窗的固定省略号；仅在文本实际超长时显示截断省略号，加载状态、搜索提示及更多入口保留各自语义。

主菜单的设置与鸣谢入口使用纯文字。鸣谢入口打开主题对话框，按当前界面语言显示鸣谢标题、摘要与分组名单；中英文共用同一份鸣谢名单，Release Manager 中任一语言下的名单修改会同步到另一语言。名单来自 `release/release-notes.json` 中的 `acknowledgements` 内容，由 Release Manager 编辑，清单缺少该内容时回退到内置默认名单（聪明尼）。


颜色与渐变预设弹窗按按钮右侧对齐向左展开，并限制在屏幕工作区内；下方空间不足时向上展开。内容高度覆盖全部固定行与内边距，标题复用模块标题样式并接入本地化，边框使用主题分界线色。

「设置 → 外观」顶部提供 8 款深色和 7 款浅色主题。点击预设卡片可实时预览界面底色和高亮色。下方「自定义」包含两个独立的展开行，右侧色栏默认留空。点击「主题颜色」或「高亮颜色」行会展开色相、饱和度和明度控件，并点亮对应色栏。调整以当前配色为起点，点击「保存」保留配色，点击「取消」恢复打开设置前的配色。

Settings → Appearance offers eight dark and seven light theme presets. Select a card to preview its interface and highlight colors. The Custom section has two independent rows with empty swatches on the right. Open Theme color or Highlight color to show its swatch and hue, saturation, and brightness controls. Adjustments start from the current colors. Save keeps the new colors, and Cancel restores the colors from before you opened Settings.

「设置 → 外观 → 时间轴曝光区颜色」调整普通图层的曝光色带。默认选中「跟随主题高亮」，色带随当前主题的高亮颜色更新。「自定义」会显示右侧色块和色值，点击可挑选颜色。空白曝光的填色更接近轨道底色。「显示色带描边」默认开启，可独立于颜色模式切换，关闭后仍可通过关键帧标记辨认空白帧。时间轴实时预览，点击「保存」记住这些设置。

Use Settings → Appearance → Timeline exposure color to tint exposure bands on ordinary tracks. Theme accent is selected by default and uses the current theme's highlight color. Custom shows a swatch with a hex value on the right. Click it to pick a color. Blank exposure fills sit closer to the track background. Show exposure band outline is on by default and works with all color modes. Keyframe markers identify blank frames with the outline off. The timeline previews changes, and Save remembers these settings.

时间轴顶部的前、后、帧高和帧宽标签使用浅色次级文字，保证深色主题下的可读性。

顶部网格与吸附工具使用统一高度和间距，吸附图标扩大可见绘制尺寸，辅助数值使用次级文字。配色色板弹窗统一分区标题、内边距和色块间距，默认色块与渐变预览使用柔和的主题边框，悬浮和选中仍保留清晰反馈。

Quadratic classic-tween easing supports `quadIn`, `quadOut` and `quadInOut` when one Ease curve targets all properties. Compatible instance tweens are baked into ordinary frame states, including the endpoint; saved projects retain the sampled positions. Per-property curves and unsupported tween content still reject import. This does not establish whole-document Adobe visual parity.

FLA/XFL ZIP 内的旧版库文件名可包含 DEL 等控制字符，并按原名匹配引用；磁盘 XFL 路径仍拒绝控制字符、目录穿越和不安全后缀。

Legacy library names inside FLA/XFL ZIP archives may contain control characters such as DEL and are matched exactly; disk XFL paths still reject control characters, traversal and unsafe suffixes.

FLA 导入忽略没有可见填充边界或描边的辅助边；完全无可见内容的形状不生成图元。

FLA import ignores edges without a visible fill boundary or stroke; shapes with no visible content produce no artwork.

FLA 填充轮廓按有向线段连接，支持连接点位于同一 Edge 内部的情况，保留原始曲线与方向。

FLA fill contours join directed segments, including junctions inside an Edge, preserving original curves and direction.

FLA 填充间隙允许最多 4 个源像素的近似：优先连接最近的方向不平衡端点，以坐标顺序确定等距情况，保留原曲线，添加直线连接。导入报告记录修补次数及最大距离；细节和孔洞可能变化，应复核外观。hairline 描边近似为 1 个源像素宽，缩放行为可能不同。启用 pixelHinting 的 Flash 描边现在按普通矢量描边直接导入，保留原始几何与宽度，并报告 `pixel-hinted-stroke-approximated`；不保留 Flash 屏幕像素对齐，细线清晰度可能随缩放或变换变化。Pixel-hinted Flash strokes import as ordinary vector strokes with authored geometry and width preserved; screen-pixel alignment is approximated and reported.形状变形动画等不支持内容仍可能阻止整份工程导入。

FLA fill gaps allow an approximation of up to four source pixels: nearest degree-deficit endpoints are connected first, with coordinate ordering for ties. Original curves remain unchanged; straight connectors are added. Diagnostics report count and maximum distance; details and holes may change, so review the artwork. Hairline strokes use a one-source-pixel approximation and may scale differently. Unsupported content such as morph animation can still prevent full-project import.

FLA 支持固定轮廓的 MorphShape 渐变矩阵动画，按帧线性插值并记录诊断；末端关键帧保持至空白曝光。动画模式还可采样结构匹配的轮廓变形。Flash 缓动外观尚未核对。

FLA stationary-contour MorphShape paint matrices are baked using linear per-frame interpolation, with diagnostics. Terminal keys hold until blank exposure. Animation mode can also sample matching contour changes. Flash easing parity is unverified.

FLA 导入支持锁定原生遮罩及多个内容层共享遮罩；一帧 shape 曝光保留该帧内容，无中间形变采样。静态文字 autoKern 沿用原生排版并报告字距近似。

FLA imports locked native masks with shared content links. One-frame shape exposures retain their key artwork without intermediate morph samples. Static-text autoKern uses native layout and reports a spacing approximation.

黑箭头与白箭头工具在画布上显示对应颜色的紧凑箭头光标（原尺寸的 80%），随 DPI 缩放；手柄操作和临时导航仍显示对应操作光标。

Black and White Arrow tools display matching compact DPI-scaled arrow cursors (80% of the original size) on the canvas; handles and temporary navigation retain their action cursors.

底部状态栏显示缩放百分比、元件及帧信息，不再显示原子数量与模块热重载状态。

The bottom status bar retains zoom percentage, symbol and frame information, and omits atom count and module hot-reload status.

三角形、多边形和星形工具的拖拽预览边框按实际顶点范围显示。

Triangle, polygon and star drawing previews show bounds fitted to their actual vertices.

三角形、多边形、星形的对象世界边界按实际旋转顶点计算，任意变形框不再使用外接椭圆的参数矩形。

Triangle, polygon and star world bounds use their rotated vertices; transform bounds no longer use the ellipse parameter rectangle.

任意变形工具点击选择与黑箭头使用相同的填充/描边命中单位，Shift 可追加选择。数字键和传统 Flash 内置快捷键方案均提供 V 黑箭头、A 白箭头。

Free Transform uses the same fill/stroke hit selection as Black Arrow, with Shift additive selection. Both built-in shortcut profiles provide V for Black Arrow and A for White Arrow.

自由变换框采用蓝白配色：方形手柄用于缩放，框外圆形手柄用于旋转，菱形手柄用于倾斜，中心圆环十字用于定位变换焦点。辅助连接线淡化，缩放点保持白底蓝边；手柄位置与点击范围不变。仅在支持倾斜的选区显示菱形手柄。

The Free Transform frame uses blue outlines and white grips: squares resize, outer circles rotate, diamonds skew, and the central ring and cross mark the transform pivot. Subtle connectors keep the frame legible; handle positions and hit areas are unchanged. Diamonds appear only for selections that support skew.

无修饰键 V、A 在所有快捷键方案（含旧自定义方案）中分别切换黑箭头、白箭头；文字输入时保留输入行为。

Unmodified V and A select Black Arrow and White Arrow across all profiles, including existing custom profiles; text entry keeps normal typing.

大型矢量场景的 Direct2D 路径缓存达到容量时保留已驻留几何、逐项释放替换，避免每帧全量清空重建；缓存容量和绘制精度不变。

Large vector scenes retain resident Direct2D path geometry at cache capacity and replace entries individually, avoiding full-cache rebuilds while retaining the same capacity and drawing precision.

软件首次启动为当前用户注册 .v2d 和 .v2dProject 的图标与打开命令；正式发行版关联到外层启动器，保证运行时与主体部署完成后打开工程。已有系统默认应用选择可能需在 Windows“打开方式”中选择本软件。

First launch registers per-user icons and open commands for .v2d and .v2dProject. Distribution associations target the outer launcher so runtime and application deployment run before opening projects. An existing Windows default-app choice may require selecting this app using Open with.

二维组合遮罩在同一帧、场景内容及画布变换未变化时复用覆盖几何；内容、帧、遮罩计划或画布变换改变后重新生成，设备资源释放时清理。

2D composition masks reuse coverage geometry while frame, content and canvas transform remain unchanged; changes rebuild coverage and device cleanup releases it.

带滤镜或特殊混合模式的二维帧在内容与视图不变时复用软件合成结果；切换帧或编辑内容后重新生成。普通不透明图层直接绘入所属组，保留滤镜、透明度及遮罩边界。

2D frames with filters or special blend modes reuse software composition while content and view remain unchanged, rebuilding after frame or content changes. Ordinary opaque layers draw directly into their parent group while preserving filter, opacity and mask boundaries.

场景空间渲染不再对投影面积严格为零且不参与光学投影的挤出侧面进行相交和排序计算；斜视图中的可见侧面继续正常绘制。

Spatial scene rendering excludes extrusion walls with exactly zero projected area from intersection and ordering work when optical projection is inactive; visible walls in angled views remain rendered.

未启用光学投影时，空间渲染在相交和排序前剔除视口外表面，剔除范围保守包含描边尖角与滤镜扩展。

When optical projection is inactive, spatial rendering culls offscreen surfaces before intersection and sorting, conservatively including stroke miters and filter padding.

场景灯光为实验性功能：设置中的‘启用实验性场景灯光’是全局开关，默认关闭。关闭后不计算场景灯光效果，也不显示灯光和光学材质编辑面板；工程中的灯光数据仍保留。开启后恢复相关功能。
Scene lighting is experimental. Settings > Enable experimental scene lighting is a global switch, off by default. Disabling it bypasses scene lighting and hides lighting/material editors while preserving project data.

Flash/XFL 对象拆离：不新增图层时也保留可编辑描边；非等比缩放等必要转换仍可能将描边轮廓化。

.Vault 文件整理：新保存的工程使用元件名称作为 SVG 文件名，并按素材库文件夹建立目录。同名或不适合 Windows 文件系统的名称会安全调整；内部引用仍使用稳定 ID。旧工程打开后重新保存即可采用新布局，新格式需要支持格式 8 的软件读取。

Flash 转换性能诊断：应用日志中的 Flash import build 会记录主体转换、XFL 形状解析及原生几何转换耗时，便于定位复杂文档的瓶颈；转换精度和编辑模式不变。

V2D 工程生成：独立元件文件最多双路并行生成，清单顺序保持稳定；文件落盘、SHA-256、暂存工程重读校验和恢复日志仍在提交前完成。

工程文件写入会在文件内容完成后显式落盘，再校验并提交，减少重复的同步写入等待；暂存校验和恢复流程保留。

Flash 转换后生成 V2D 工程时，进度窗口显示已生成文件数、总数及当前元件名。准备数据、完整校验和提交阶段显示等待动画及阶段名称；生成文件完成不代表整个工程已保存成功，窗口在保存完成后关闭。

FLA/XFL 导入状态栏分别统计读取元件、读取位图、转换元件和场景的进度。各阶段单独计数。

复杂场景的空闲预渲染会根据已测得的几何准备耗时暂停，避免在界面线程连续处理未显示的重帧；同一视图和当前帧下，每个候选帧最多预渲染一次。切帧、相机及内容变化后重新评估。此调度不改变当前帧的画质或可见内容。

场景中的 SVG 元件在缩放及透视投影时，按实际缓存纹理尺寸映射完整图像，避免复用较大纹理后出现局部裁切。已有工程可直接重新打开，无需重新转换。

场景在无灯光、正交前视图下，会跳过纯 Z 厚度投影面积为零的侧面计算；前后表面和选择边仍保留。旋转视角、开启光学或存在横向厚度时恢复完整侧面计算。该优化不代表复杂场景交互已达到 200 FPS。

无灯光的正交前视图中，符合条件的路径场景会复用 GPU 矢量几何，连续缩放和平移不再逐帧重建全部路径；SVG 保持原有前后顺序，并按当前缩放解析纹理。屏幕外批次只暂停绘制，平移进入视野后正常显示。编辑内容、切帧、改变视角或重建设备会重新准备缓存；灯光、遮罩、滤镜及其他不适用的场景继续使用原渲染路径。


**快速导航预览**默认启用，可在常规设置中关闭。无灯光的正交前视图会复用矢量绘制指令。只有在倍率一致且按整像素平移时，舞台才会直接复用带外围余量的图像。缩放或小数像素平移时按当前投影绘制，细线和文字在操作中即可看清。

**Fast navigation preview** is on by default and can be turned off in General settings. Unlit orthographic front views reuse vector drawing commands. Only whole-pixel pans at the same scale can reuse a cached image directly. Zooming and fractional pans redraw the current projection so fine lines and text stay sharp during navigation.

在普通二维场景中，启用**快速导航预览**后，硬件加速的舞台会在平移、滚轮缩放和移动或旋转元件时复用未变化的密集矢量图层组。操作过程中细线和边缘可能暂时变软，停止约 250 毫秒后按当前倍率重新绘制矢量。舞台首次显示后会在空闲时分批准备预览。立即操作时，第一次绘制仍可能稍慢。关闭该选项即可在操作过程中也使用完整绘制。预览缓存不会写入工程或导出画面。

In ordinary 2D scenes, **Fast navigation preview** lets the hardware-accelerated stage reuse unchanged groups of dense vector layers while panning, using the zoom wheel, or moving and rotating symbols. Fine lines and edges may soften briefly. After about 250 ms of inactivity, the stage redraws the vectors at the current scale. The stage prepares previews in small batches during idle time after the first draw. Starting a gesture immediately can still result in a slower first frame. Turn the option off to use full drawing throughout the gesture. Preview images are excluded from project files and exports.


打开工程时显示进度窗口：元件、图片和场景阶段按实际数量显示进度及当前名称；恢复检查、清单读取、引用校验、文档还原和单文件工程解包显示阶段等待动画。计数分别对应各阶段，不代表整体百分比。读取在后台执行；取消会等待当前读取结束后丢弃结果并保留当前工程。校验成功后才将新工程绑定到工作台。
Opening a project shows a progress window. Symbols, images and scenes report actual counts and current names; recovery checks, manifest reading, reference validation, restoration and package extraction show indeterminate progress. Counts belong to each stage rather than a global percentage. Reading runs in the background. Cancel waits for reading to finish and discards the result, keeping the current project. The workbench adopts the new document only after successful validation.

Flash 场景中的纯 RGB 乘色隔离组可在无灯光正交前视图中使用 GPU 合成，避免少量乘色元件使整个场景回退到软件绘制。组边界与绘制顺序保留，矢量命令随导航复用，SVG 按当前倍率解析；编辑颜色、切帧或重建设备时重新准备。GPU 沿用普通路径的预乘 Alpha 合成，半透明交叠与 GDI 的 HighQuality Gamma 合成可能有颜色差异。颜色偏移、组透明度、模糊、其他混合模式和遮罩等暂不支持的组合仍走软件路径。默认完整矢量绘制即可受益；快速导航预览默认启用，首次准备与缓存重建不保证 5 ms。
RGB-multiplied isolation groups in Flash scenes can use GPU compositing in unlit orthographic front views, so a few tinted symbols no longer force the whole scene through software rendering. Group boundaries and paint order are retained, vector commands survive navigation, and SVGs resolve at the current zoom. Colour edits, frame changes and device recreation rebuild resources. GPU compositing follows the ordinary path renderer's premultiplied Alpha convention; translucent overlaps may differ from GDI HighQuality gamma compositing. Unsupported combinations such as colour offsets, group opacity, blur, other blend modes and masks retain software rendering. Full vector rendering benefits by default; fast navigation preview is enabled by default. Initial preparation and cache rebuilding do not guarantee 5 ms frames.

场景投影选择会跳过锁定图层、锁定父文件夹和锁定元件中的内容；前方锁定内容不会挡住后方可编辑元件的点击选择。框选同样排除锁定内容。鼠标命中查询缓存当前视图的轮廓边界，先剔除指针以外的对象，再执行精确轮廓及遮罩检查；内容或视图变化后重新准备。
Projected scene selection skips locked layers, locked parent folders and locked instances. Locked artwork in front does not block clicks on editable instances behind it. Marquee selection also excludes locked content. Pointer queries cache contour bounds for the current view, rejecting distant objects before exact contour and mask checks; content or view changes rebuild those bounds.

工程加载窗口显示当前阶段的数量与百分比、正在处理的元件或场景名称、文件相对路径，以及完整性校验、绘制数据解码、时间轴读取等子步骤。已用时间持续更新；单文件工程解包也显示文件数量和路径。百分比仅代表当前阶段，无法量化的校验和文档还原继续显示等待动画。
Project loading shows counts and percentages for the current stage, the current symbol or scene, its relative file path, and checksum, drawing decoding or timeline reading steps. Elapsed time keeps updating. Package extraction also reports file counts and paths. Percentages describe the current stage only; unquantified validation and document restoration remain indeterminate.

无灯光正交前视图中移动场景元件时，适用内容使用临时位移预览：按绘制顺序分离静态内容与移动内容，复用静态 GPU 图像，移动内容与选择轮廓缓存为带完整边界的局部图像，仅更新位移；隔离组乘色和透明度保留在原组边界。滤镜组使用原滤镜算法生成独立缓存，移动整组时复用；组内部分内容单独移动时沿用完整更新。拖动元件时亚像素抗锯齿可能暂时不同，停止后恢复当前缩放的完整结果。拖动期间不反复重建场景组合和时间轴，松开后一次提交，取消恢复原位。首次缓存准备和松开后的提交仍可能耗时。遮罩、空间姿态、Alt 拖动复制或 GPU 回退等不适用情形沿用完整更新路径；关闭快速导航也关闭此缓存策略。
Eligible scene-instance moves in unlit orthographic front views use a temporary translation preview. Static content and moving content stay in paint order, reusing static GPU images and bounded local images of moving content and selection outlines while preserving isolated colour and opacity groups. Filter groups cache the original filter algorithm's output and reuse it when moved as a whole; moving only part of a filtered group retains full updates. Subpixel antialiasing may differ during instance dragging; settling restores the full result at the current zoom. Dragging avoids repeated composition and timeline rebuilds; release commits once and cancel restores the original position. Initial preparation and release may still stall. Masks, spatial poses, Alt-drag duplication and GPU fallback retain full updates. Disabling fast navigation also disables this cache strategy.

场景编辑视口以 144 Hz 为刷新目标，静止时复用已绘制的底图，刷新请求合并且不累积补帧；隐藏或最小化窗口暂停呈现。编辑时不在 UI 线程预渲染不可见的场景帧，避免后台准备阻塞输入。实际帧率取决于当前内容、首次准备、GPU 和系统负载。
The scene editor targets 144 Hz, reusing the rendered base image while idle and coalescing refresh requests without accumulating catch-up frames. Hidden or minimized windows pause presentation. Invisible scene frames are not speculatively rendered on the UI thread while editing, keeping that preparation from blocking input. Actual rates depend on content, initial preparation, GPU and system load.

场景静止刷新会复用图层状态及渲染路径检查结果，内容和图层变化时重新计算。同一视图中移动完整元件时，尽量复用已准备的矢量命令、滤镜和选择轮廓，仅重新划分移动与静止部分；取消未改动文档的拖动时保留这些缓存。首次栅格准备、局部滤镜编辑或视图变化仍可能产生额外耗时。
Idle scene refreshes reuse layer state and rendering eligibility checks until content or layers change. Moving a complete instance in the same view reuses prepared vector commands, filters and selection outlines where possible, repartitioning moving and stationary content. Cancelling a display-only drag preserves these caches. Initial raster preparation, partial filter edits and view changes may still take additional time.

连续滚轮缩放时，状态栏合并更新缩放读数，绘制画布上的笔尖轮廓持续跟随指针和倍率。缩放动画结束后显示最终倍率，并恢复其他工具的悬停预览和光标反馈。
During wheel zoom or a Ctrl + middle-button drag on the drawing canvas, brush and eraser outlines follow the pointer and scale with the canvas. Panning and point erasing hide the outline. The status bar groups wheel zoom updates and shows the final scale when the animation settles. Other hover previews and cursor feedback then resume.

可编辑文字也支持场景导航和元件移动缓存。导入的短文本框在本机替代字体的行高不同时，若原布局无法生成任何字形，会恢复完整字形轮廓供显示和组合使用；原文字内容、字体设置和文本框数据保留。
Editable text also supports cached scene navigation and instance movement. If an imported short text box produces no glyphs because a substituted font has different line metrics, glyph outlines are recovered for rendering and composition. Text content, font settings and stored layout data are preserved.

如果平移超出缓存范围，舞台会在独立图像中重绘。若缓存已经包括全部内容，平移到周围的空白区域时仍可复用。编辑内容、切帧、调整窗口大小或重建设备后，舞台会重新准备缓存。

Panning beyond the cached area redraws the scene into a separate image. If the cache contains the entire scene, it also covers pans into surrounding empty space. Edits, frame changes, resizing and device recreation invalidate the cache.

SVG 拆离直接生成可编辑的原生路径、贝塞尔曲线和描边，不再通过位图描摹生成色块。暂不支持的渐变、滤镜、裁剪或嵌入图像等内容会提示转换失败，并保留整个拆离操作前的对象。非均匀缩放的描边可能转为可编辑矢量轮廓。不同粗细的线段可以按中心线交点拆分，保留各段线宽、颜色和描边样式；图层、帧及最小片段长度等原有拓扑规则仍适用。

SVG Break Apart creates editable native paths, Bezier curves and strokes without bitmap tracing. Unsupported gradients, filters, clipping or embedded images report a conversion failure and preserve all objects from before the operation. Non-uniformly scaled strokes may become editable vector outlines. Strokes of different widths can split at centerline intersections while retaining their widths, colors and styles; existing layer, frame and minimum-fragment topology rules still apply.

FLA 原生可编辑导入按实际库元件建立素材，不再为形状、文字、位图放置或场景时间轴生成 `XFL Shape`、`XFL Shape Part`、`XFL Text` 等辅助元件。形状直接写入所属元件的原生路径和描边，文字保持原生文字，位图引用图片资产；嵌套库元件继续共享定义。形状与实例混排时，可在原图层内增加绘制子层以保持遮挡顺序。场景文件夹内容展开为原生场景图层，并保留有效显示、锁定、轮廓和遮罩。没有任何库元件的文档仍受工程模型“至少一个元件”的限制，保留一个空的默认元件。

使用二维矩阵的 Flash 元件以零挤出深度导入。已保存的 V2D 工程继续采用文件中的元件深度设置。

Flash symbol instances with 2D matrices import with zero extrusion depth. Saved V2D projects use the depth stored in the project.

当 FLA/XFL 的当前 Flash 发布配置明确包含隐藏图层时，新导入的库元件会显示内部普通图层的图稿。主场景图层、文件夹、遮罩与实例仍保留各自的可见性。缺少明确配置时沿用源文件的图层状态。已有 V2D 工程不会自动更改。

When the active Flash publish profile explicitly includes hidden layers, newly imported FLA/XFL library symbols show artwork on ordinary internal layers. Scene layers, folders, masks and individual instances keep their visibility settings. Without an explicit setting, the importer keeps the authored layer visibility. Existing V2D projects remain unchanged.

Native editable FLA import creates assets for actual library symbols, without extra shape, text, bitmap-placement or scene-timeline helper symbols. Shapes become native paths and strokes, text remains native text, bitmap placements reference image assets, and nested symbols continue sharing their definitions. Mixed drawing/instance order may require drawing sublayers inside the source layer. Scene folder contents become native scene layers with effective visibility, locks, outlines and masks retained. Documents with no library symbols keep one empty default symbol because the project model requires at least one.

严格模式的原生导入不再以完整 SVG 叶节点作为无法编辑的回退。非均匀缩放的描边允许转换为可编辑矢量轮廓。渐变色标会转为原生渐变；径向渐变的椭圆映射、焦点偏移，以及非标准延展或插值方式会报告近似。微小形状使用最小 2 vu 范围，仍塌缩且不足 1 像素的轮廓允许两倍放大重试并记录诊断；零面积填色不生成绘制元素。尚不支持的位图填充或超出节点预算的形状仍会停止导入并报告位置；源 FLA 不会改变。内部兼容视觉路径仍保留原有 SVG 表示，不属于原生可编辑导入的完成保证。

Strict native project import no longer falls back to opaque SVG leaves. Non-uniformly scaled strokes may become editable vector outlines. Gradient stops become native paint; elliptical radial mapping, focal offsets and nonstandard spread/interpolation report approximations. Tiny shapes use a minimum 2 vu extent; collapsed sub-pixel contours may retry at twice their extent with a diagnostic. Zero-area fills create no drawing element. Unsupported bitmap fills and node-budget overruns still stop import with a source location; the original FLA remains unchanged. The internal compatibility visual path retains its older SVG representation and is not the native-editability contract.
