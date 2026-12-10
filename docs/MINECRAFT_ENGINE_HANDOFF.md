# Minecraft 扩展与引擎性能接手报告

## 可以直接交给新对话的提示词

> 请接手 Vector 2D Animation Engine 的 Minecraft 扩展卡顿和调用边界问题。工作区是 `D:/hyxwork/project/code/Vector-2D-Animation-Engine-master`，真实复现工程是 `C:/Users/Administrator/Desktop/wer-fixed.v2d`。先读仓库的 `AGENTS.md` 和本报告，核对当前工作树，保留已有修改和未跟踪文件。用这个工程复现新导入位图后的第一次拖动、第一次中键平移和滚轮缩放，再给位图加色调，开启相机视图、软件播放头预览、视差和抖动，检查 60 FPS 镜头播放的实际帧间隔，以及快速来回拖时间轴后画面能否停在鼠标松手的位置。
>
> 先核实现有外部调用工具是否已经覆盖这些操作。用户希望外部工具通过稳定接口提交操作，引擎统一处理场景、撤销、渲染和缓存。能用现有接口的地方直接复用，发现缺口时列出具体命令、缺少的参数和复现证据。接着定位并修复真实工程里仍然超时的操作，每次用相同工程和现有门槛复测。尤其要分清接口接通、画面正确、性能达标这三件事。请从下文的日志和代码入口继续，完成后用通俗中文交代哪些修复通过、哪些仍失败、哪些因提前退出未执行。

## 用户的目标

- 希望把引擎内部实现封装起来，让外部工具通过已有调用接口发命令。Minecraft 自有的地图解析、方块语义和贴图选择留在扩展。场景修改、撤销、合成、缓存失效和画面呈现由引擎统一负责。
- 用户最在意真实工程里的操作体感。导入一张普通位图后应能马上拖动、缩放、平移。位图加色调后，相机、软件播放头、视差和抖动一起工作时，仍应连续播放。快速拖播放头时，画面应跟随最新位置，松手后应显示准确的最终帧。
- 用户的镜头是 **60 FPS**。记录中的工程时间轴是 **30 FPS**。这两个数要分别核对。60 FPS 的理想帧间隔是约 **16.7 毫秒**，上一轮播放器测试的门槛允许更长的间隔，因此还需要报告实际慢帧和缺失的相机采样。

## 已查明的调用边界

- 最早接入 Minecraft 扩展的提交 `6ea661b1` 同时把方块网格和区块批量渲染加进了引擎。当前扩展的 C# 默认随原生引擎编译。独立 ZIP 打包的是扩展描述、贴图和贴图元数据。项目设置支持编译时排除扩展 C#。 [项目配置](../native/VectorAnimationEngine.Native.csproj#L17) · [打包规则](../scripts/publish-single-exe.ps1#L131)
- 导入会直接建立 `SceneBlockGrid` 并向场景批量写位图。扩展的编辑逻辑也会调用内部项目模型，部分入口直接写在 `MainForm` 的扩展文件里。优先查现有外部调用协议是否已覆盖用户需要的命令，这一点此前没有逐项验证。 [导入代码](../native/Extensions/MinecraftScene/MinecraftSectionImport.cs#L579) · [扩展入口](../native/Extensions/MinecraftScene/MainForm.MinecraftSceneExtension.cs#L3) · [外部调用协议](../native/App/CodexBridgeProtocol.cs) · [外部调用入口](../native/UI/MainForm.Codex.cs)
- 区块位图复用、相机渲染计划、播放和拖帧的状态由引擎代码维护。扩展也有方块编辑状态、贴图缩略图等自己的数据。引擎里可以分别观测地形缓存重建、场景重新合成、GPU 上传和画面呈现，定位时应把这些指标分开看。 [区块缓存](../native/Rendering/Direct2DStageRenderer.BlockTiles.cs#L133) · [渲染计划](../native/Rendering/StageControl.Reference3D.cs#L2407) · [播放与拖帧](../native/UI/MainForm.PlaybackComposition.cs#L165)

## 上轮实际改动

- 扩展了 Direct2D 的平面相机位图绘制路径，让满足条件的普通位图和地形位图都能直接提交绘制。复测中，视差拖动通过了避免重建空间渲染计划的断言。保留对旋转、变形、剪裁等复杂情形的原有路径。 [绘制路径](../native/Rendering/Direct2DStageRenderer.ShotLayerBlends.cs#L223) · [相机预览调用](../native/Rendering/Direct2DStageRenderer.ShotPreviewCapture.cs#L262)
- 调整滚轮结束判定，缩放动画仍在进行时继续暂停工具悬停和光标反馈，回归加入了对应断言。四套复验的渲染套件在较早的界面断言处中断，这项新增断言需要继续验证。 [缩放结束判定](../native/UI/MainForm.SelectionAndTopology.cs#L837) · [滚轮测试](../native/App/Benchmark.StageInteraction.cs#L8144)
- 修正了一个测试坐标。旧用例把鼠标松手位置传成 `(0, 0)`，同时断言画面留在第 2 帧。改为在第 2 帧的刻度位置松手后，该检查通过。真实工程的快速拖帧也有单独的正反向输入和最终帧检查。 [地形播放头测试](../native/Extensions/MinecraftScene/Benchmark.MinecraftBlockEditing.cs#L641) · [真实工程测试](../native/Extensions/MinecraftScene/Benchmark.MinecraftCameraScrub.cs)
- 新增了 `package_fresh_bitmap` 用例。它打开真实工程，在内存中导入并放置一张 **3058 × 1836** 的测试 PNG，测拖动、平移和滚轮首响，再加色调和抖动，测镜头播放及拖播放头。工程原件未保存改动。这个用例使用原工程的相机设置，接手时应核对并明确记录视差开关、实际显示的位图和预览状态。 [用例入口](../native/Extensions/MinecraftScene/Benchmark.MinecraftPerformance.cs)

## 已跑回归及实测结果

以下结果来自文件名含 `20261209` 的历史运行。当前工作树仍有大量已有修改，接手后需要重新取基线。主日志里的构建通过，Minecraft 和 SelectionPerf 的原生进程退出码为 0，但各自因性能门槛失败。Timeline 和 Render 各因界面断言失败而退出。一轮较早的修复后运行中，Timeline 曾整套通过。 [四套复验日志](C:/Users/Administrator/AppData/Local/Temp/vector2d-wer-verified-20261209.log#L644) · [较早复验日志](C:/Users/Administrator/AppData/Local/Temp/vector2d-wer-candidate-20261209.log)

| 用例 | 当时结果 |
| --- | --- |
| 真实工程新导入位图后第一次拖动 | **39.446 ms**，超过 **33.333 ms**。后续拖动较快，12 次平均 **6.696 ms**。 |
| 真实工程新导入位图后第一次中键平移 | **50.289 ms**，超过 **50 ms**。32 次平移平均 **4.985 ms**。 |
| 真实工程新导入位图后第一次滚轮出画 | 四次滚轮输入最慢 **7.849 ms** 出画，测得的连续出画间隔最大 **13.771 ms**，通过当时门槛。 |
| 新位图加色调后播放镜头 | 播到结尾。时间轴 **30 FPS**，镜头 **60 FPS**。预览帧间隔平均 **18.075 ms**，P95 **27.045 ms**，最大 **29.225 ms**。通过原用例门槛，但仍需判断慢帧和缺失采样。 |
| 加色调后快速拖播放头 | 真实工程的「镜头」「全部」组和观察相机、相机视图四组通过，四组地形缓存重建次数均为 **0**。 |
| 合成测试场景拖视差 | 避免重建空间渲染计划的断言通过。该轮最慢 **21.839 ms**，另一次超过了其性能门槛。 |
| 合成测试场景图层重排 | 24 次操作产生 24 次地形缓存重建，最慢 **126.813 ms**。需要检查只是图层顺序变化时，能否保留未改动的区块位图。 |
| 合成测试场景移动元件 | 最慢 **167.564 ms**，地形缓存重建 **0 次**。需分别测事件处理、场景重新合成、撤销记录、界面刷新及呈现耗时。 |
| 其他超时 | 合成场景的 60 FPS 镜头播放、切换高级色彩模式、真实工程复制地形元件后的拖动与部分平移缩放档位，以及批量位图移动、斜切和缩放。 |
| 套件提前退出 | Timeline 发现工具栏换行后越出舞台容器。Render 的场景搭建 2D 工具栏状态断言失败。先复现并检查调用链，说明每项是否挡住后续用例。 |

最初一轮日志还记录了平面视差拖动重建空间渲染计划、播放头松手断言和滚轮工具反馈断言失败。Render 提前退出后，另跑了 SelectionPerf 补测真实工程的地形元件拖动。 [最初回归日志](C:/Users/Administrator/AppData/Local/Temp/vector2d-wer-regression-20261209-191432.log) · [拖动专项日志](C:/Users/Administrator/AppData/Local/Temp/vector2d-wer-selectionperf-20261209.log)

## 接手时怎么复现

样本路径为 `C:/Users/Administrator/Desktop/wer-fixed.v2d`。记录中的文件为 **237,500 字节**，SHA-256 为 `88AF24B6C52B4C391A5D748E684C5933E9DC0758672ED6E4E04E7BAAC82055F7`。如果桌面样本已换版，记录新的文件摘要后再比较性能数据。

下例是当时使用的套件和参数。执行前遵循仓库当前的回归验证准则，并把实际结果保存到单独日志。渲染和性能测试串行执行。Render 能调用选区性能回归，但可能在前置检查处提前退出，SelectionPerf 可以补测。

```powershell
git status --short --branch
$env:VECTOR_BENCH_MINECRAFT_SCRUB_PROJECT = 'C:/Users/Administrator/Desktop/wer-fixed.v2d'
$env:VECTOR_BENCH_BLOCK_CHUNK_DRAG_PROJECT = $env:VECTOR_BENCH_MINECRAFT_SCRUB_PROJECT
$validation = './.agents/skills/vector2d-validate-change/scripts/invoke-validation.ps1'
& $validation -Suite Minecraft,Timeline,SelectionPerf,Render -Plan
& $validation -Suite Minecraft,Timeline,SelectionPerf,Render -ContinueOnFailure -EnforcePerformanceBudget -LockTimeoutSeconds 45
```

## 下一轮验收

1. 用同一份工程，从刚打开和刚导入两个状态测第一下操作。分别记录导入到可交互、拖动和平移从输入到出画、滚轮首响与连续出画的耗时。保留预热后的统计做对照。
2. 在同一工程里叠加位图色调、相机预览、视差和抖动，确认位图、地形和预览都实际呈现。记录 60 FPS 镜头的预期采样、实际呈现样本、超过 16.7 ms 的间隔及最长间隔。保留现有性能门槛，同时说明显示刷新率和测量条件。
3. 快速拖播放头跨过有内容、空白关键帧和下一处有内容的帧，检查最新位置、最终画面、松手后临时状态清理。记录快速拖动时有意合并的中间刷新，以及任何显示旧帧或落错帧的问题。
4. 对外部接口做一张可核对的清单，列出操作、现有命令、缺口和实际结果。接口已经具备的操作走同一调用路径。涉及编辑的改动验证撤销、保存重开以及普通舞台和预览中的一致性。
5. 对性能超时先量耗时和失效范围，再做有证据的修复。保留现有门槛、画质、可见对象和回退路径。报告按子用例说明真实工程上的通过、失败和未跑到，并说明工作树已有修改带来的归因限制。

## 本轮源码核对

下表按当前命令声明及处理代码核对。实际接口调用、写入后的撤销和保存重开仍待验证。

| 操作 | 可用命令及参数 | 待补能力 |
| --- | --- | --- |
| 打开、保存、撤销 | `project_open(path, discardUnsaved?)`、`project_save(path?)`、`editor_undo`。打开和保存处理器接受绝对的 `.v2d` 和 `.v2dProject` 路径。 | 用实际连接验证状态返回和保存重开。 |
| 定位帧、播放 | `timeline_set_frame(frame)` 先停止播放，再走编辑器切帧入口。`timeline_set_playback(playing)` 走现有播放入口。 | 播放头拖动会话的开始、更新和松手提交。 |
| 移动场景元件、重排图层 | `scene_instance_set_transform` 接受元件 ID、场景 ID、位置、旋转和缩放。`layer_reorder(layerId, index)` 调整层序。 | 直接绘制的位图对象变换、元件色调，以及跨多次输入合并为一步撤销的手势。 |
| 视口移动、缩放 | `scene_view_update` 接受参考视图的 `targetX/Y/Z` 和 `zoomScale`。 | 普通二维舞台的视口偏移、缩放倍率、缩放锚点，以及中键和滚轮首次呈现的反馈。 |
| 位图导入和放置 | `animation_import_bundle` 可从 SVG 动画包新建工程。 | 向当前工程导入单张位图的源路径和导入设置，再用资产 ID、图层、帧和坐标放置。 |
| 镜头和监视器 | `scene_camera_get`、`scene_camera_update` 读写场景文档相机。 | 镜头 ID、关键帧位置、镜头采样率、视差和抖动设置、监视器展开与视图模式。 |
| Minecraft 地形编辑 | `layer_reorder` 可通过项目编辑入口修改场景图层顺序。 | 扩展解析后，将方块网格、图层和贴图引用作为一个可撤销的操作提交给引擎。 |

[命令声明](../native/App/CodexBridgeProtocol.cs) · [文档命令](../native/App/CodexBridgeProtocol.Document.cs) · [空间命令](../native/App/CodexBridgeProtocol.Spatial.cs) · [编辑器处理器](../native/UI/MainForm.Codex.cs)

本轮候选改动按新图层顺序绘制，并保留像素相同的区块贴图。镜头预览调度直接使用正常到达的显示器刷新信号。新位图用例在内存开启 60 FPS、视差和抖动，记录首拖、首平移、预览呈现间隔及漏采样数。真实工程摘要与上轮一致。历史首拖与首平移超时仍需用新日志确定原因，软件回退、实际画面和现有预算也待运行验证。

## 2026-12-10 真机复测

首轮运行了 Minecraft、Timeline、SelectionPerf、Render，原生构建通过。新位图拖动发现区块轮廓会抢占普通位图的命中，成组区块拖动也在选区命中处失败。修正后重跑 Minecraft 和 SelectionPerf。两轮运行期间 RDR2 持续占用 CPU，以下耗时反映该次机器负载。工程文件摘要与原样本一致。

| 检查 | 复测结果 |
| --- | --- |
| 新位图首拖 | 命中和位移断言通过。44.841 ms，超过 33.333 ms。处理阶段记录 17.090 ms，绘制 11.601 ms。 |
| 新位图首平移 | 157.762 ms，超过 50 ms。绘制 16.759 ms，区块缓存重建 1 次，纹理上传 0 次。 |
| 新位图滚轮 | 首次呈现最慢 6.243 ms，连续出画间隔最长 11.620 ms，两个门槛均通过。 |
| 60 FPS 镜头 | 30 FPS 时间轴，180 Hz 显示器，984 × 450 GPU 监视器，位图色调、视差和抖动开启。82 个预期采样中呈现 79 个，78 个间隔中有 36 个超过 16.7 ms。平均 17.475 ms，P95 35.006 ms，最长 40.882 ms。P95 超过原门槛 33.333 ms。 |
| 快速拖播放头 | 「镜头」「全部」组下的观察相机与相机视图均通过，四组都停在松手位置，区块缓存重建 0 次。 |
| 图层重排 | 24 次重排仍重建 24 次绘制批次，纹理上传 0 次。重排后的画面与逐对象绘制一致性断言通过。最慢 275.893 ms，仍超过 100 ms。 |
| 成组拖区块 | 100 个区块、25,600 个方块的成组拖动与撤销通过。360 次采样最大间隔 9.361 ms，通过 90 FPS 门槛。 |

Timeline 首轮停在二维正交运动轨迹的快速点击断言，后续检查未执行。Render 通过了二维工具栏和投影切换检查，停在取消 3D 选区时的 Transform 面板退场断言，后续检查未执行。SelectionPerf 复跑通过了成组拖动和纹理复用，随后停在一万个对象选区的平移检查，实测 64.3 FPS。Minecraft 复跑原生进程退出码为 0，严格预算检查仍失败。软件呈现路径和外部接口的实际调用待验证。

[四套首轮日志](C:/Users/Administrator/AppData/Local/Temp/vector2d-wer-followup-20261210-131017.log) · [修正命中后的复跑日志](C:/Users/Administrator/AppData/Local/Temp/vector2d-wer-pointer-20261210-132404.log)

### 关闭 RDR2 后的复测

二维舞台在平移手势的第一次有效移动中直接提交硬件帧。展开监视器播放时，捕获节奏同时考虑显示器刷新间隔和镜头采样间隔。时间轴工具栏重排会恢复已打开菜单的层叠顺序。舞台尺寸回归已同步传入拖动起始坐标，并验证了 GPU、Direct2D 与 GDI 的窗口像素。Timeline 整套通过。工程文件摘要仍与原样本一致。

| 检查 | 最新数据 |
| --- | --- |
| 首次中键平移 | 修改前 46.891 ms，输入调用 0.016 ms，其余主要是等待出画。修改后 2.787 ms，输入返回前已出画。32 次平移 P95 4.619 ms，最大 48.547 ms，均在预算内。 |
| 新位图首拖 | 35.538 ms，预算 33.333 ms。切换到正式 Stage 鼠标入口后，用例仍能验证原位置反馈、实际位移和区块合批。 |
| 滚轮、拖播放头 | 滚轮首响最慢 4.020 ms。四组拖帧用例全部通过，松手停在目标帧。 |
| 展开 GPU 监视器 | 180 Hz 显示器，30 FPS 时间轴、60 FPS 镜头，呈现 82/82 个采样。32/81 个相邻间隔超过 16.7 ms，P95 26.298 ms，最大 44.237 ms。 |
| 紧凑位图监视器 | 呈现 82/82 个采样，37/81 个相邻间隔超过 16.7 ms，P95 25.533 ms，最大 31.502 ms。此用例验证位图呈现，纯 GDI 播放吞吐仍待实测。 |
| 图层重排 | 24 次重排上传 0 张区块纹理，首轮重排 116.586 ms，P95 42.059 ms，两项均超现有预算。 |

最新 Minecraft 和 Render 原生进程均完整运行并以 0 退出。严格预算检查仍报告首拖、合成场景镜头播放、图层重排及大型选区变换超时。此前同一轮四套验证的 SelectionPerf 也跑完，失败项集中在千张位图斜切及斜切后的移动、缩放。

[四套回归日志](C:/Users/Administrator/AppData/Local/Temp/vector2d-wer-cadence-20261210-143528.log) · [首平移复验日志](C:/Users/Administrator/AppData/Local/Temp/vector2d-wer-pan-verified-20261210-144516.log) · [最新 Minecraft 和 Render 日志](C:/Users/Administrator/AppData/Local/Temp/vector2d-wer-drag-verified-20261210-144657.log)

### 首拖与图层重排的分段排查

真实工程仍使用原 SHA-256。首拖分段基线为 35.494 ms，只有一次输入内绘制，测试调用的收尾刷新用时 0.176 ms。细分显示原位置反馈准备约 6.7 ms。单对象预览改用增量空间索引和 LOD 统计，单选跳过排序与共享位图快照准备，关闭 Auto Key 时跳过运动目标查询。覆盖原位置反馈、实际位移和地形合批的三轮测试分别测得 31.435、31.276 和 33.203 ms，均低于 33.333 ms。

合成场景的首次重排基线为 122.428 ms，其中松手提交约 7 ms、舞台绘制约 100 ms。细分后定位到普通位图高亮被前景地形遮挡时的轮廓计算。把少量重叠的矩形遮挡区域转成互不重叠的水平条带，可保留覆盖范围和空洞。复杂路径沿用通用裁剪。去掉临时插桩后，首次重排为 **46.050 ms**，24 次 P95 为 **26.319 ms**，通过 100 / 33.333 ms 门槛。24 次均绘制至少 4,099 个对象，区块纹理上传 0 次。

最终 Minecraft 复跑中，新位图首拖 **31.523 ms**，位置反馈、实际位移和地形合批断言通过。有一轮中间复测为 33.668 ms，故首拖仍有跨越门槛的波动。首次中键平移 2.782 ms，32 次最大 47.611 ms，滚轮首响最慢 4.028 ms。四组播放头松手检查通过。展开 GPU 监视器呈现 **81/82** 个采样，P95 23.673 ms，38/80 个相邻间隔超过 16.7 ms。紧凑位图监视器呈现 **82/82** 个采样，P95 23.345 ms。合成场景镜头呈现 **60/62** 个采样，P95 25.178 ms。三组均通过原帧间隔预算。紧凑监视器结果仍不能代表纯 GDI 播放吞吐。

Minecraft 原生进程退出码为 0，严格预算检查因移动元件首轮 **102.003 ms** 超过 **100 ms** 返回失败。该项 P95 为 24.941 ms。串行复验的 Timeline 整套通过。SelectionPerf 和最终 Render 原生进程均以 0 退出，严格预算检查仍报告复制地形拖动或导航、位图选区移动和千张位图斜切后的变换超时。最终 Render 通过了重叠地形遮挡、部分露出的位图轮廓以及 Direct2D 和 GDI 的高亮检查。内置外部工具 authoring 回归通过，真实工程仍待验证通过外部连接调用并另存重开。

[分段基线](C:/Users/Administrator/AppData/Local/Temp/vector2d-wer-phase-baseline.log) · [遮挡计时](C:/Users/Administrator/AppData/Local/Temp/vector2d-wer-phase-highlight.log) · [四套串行验证](C:/Users/Administrator/AppData/Local/Temp/vector2d-wer-layer-order-regression.log) · [最终代码复验](C:/Users/Administrator/AppData/Local/Temp/vector2d-wer-final-highlight-regression.log)
