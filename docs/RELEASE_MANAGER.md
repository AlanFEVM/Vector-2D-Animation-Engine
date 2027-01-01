# Release Manager

[文档索引](README.md) · [当前用户指南](USER_GUIDE.md)

Release Manager 是源码工作区中的独立发布工具，用于管理版本号、双语 Release Notes、程序内公告可见性和正式单 EXE 发布。它使用与编辑器一致的 WinForms 主题与控件，但不会进入正式编辑器载荷。

## 启动

需要 `global.json` 指定的 .NET 8 SDK。在仓库根目录运行：

```powershell
scripts\run-release-manager.ps1
```

需要一个可复制的独立应用时运行：

```powershell
scripts\publish-release-manager.ps1
```

默认生成 `artifacts\release-manager-exe\ReleaseManager.exe` 及同目录的 `ReleaseManager.runtimeconfig.json`。这个自包含 x64 工具省去编辑器基准用例、独立发布的 MC 场景扩展和重复的 FLA 导入器。点击发布时会单独构建目标包，引擎始终包含 FLA 导入器。管理器不会替换仓库根目录的编辑器开发启动器。

工具会自动定位当前仓库并读取：

- `Directory.Build.props`：当前源码和程序集版本。
- `release/release-notes.json`：全部版本的双语程序内公告，以及双语鸣谢。
- `scripts/publish-single-exe.ps1`：唯一正式发布入口。

## 管理版本

左侧版本列表按版本号从新到旧排列。选择版本后可编辑：

- `Version`：严格使用 `major.minor.patch` 三段数字格式。
- `Release date`：使用 `yyyy-MM-dd`。
- `Show in application`：控制该版本是否出现在程序内 Release Notes 查看器中。
- `English / 简体中文`：分别编辑标题、摘要、分区标题和分区条目。

`New version` 以当前最高版本的下一个补丁号建立草稿，并生成中英文占位内容。添加、删除和移动分区时会同步维护中英文结构；在条目编辑框中增加或删除行时，另一语言会补齐或移除对应位置的占位条目。两个语言必须拥有相同数量的分区和条目；标题、摘要、分区及条目都不能为空。草稿可以保存，但包含占位内容时不能正式发布。

`Delete` 只修改当前草稿状态，点击 `Save Version` 后才写入源码。关闭带 `*` 的窗口前会要求确认是否放弃未保存修改。

## 管理鸣谢

`Acknowledgements` 页编辑程序菜单 `Help → Acknowledgements` 打开的鸣谢内容，与版本无关，因此更换或删除版本时不受影响。公告编辑、鸣谢编辑和预览的初始语言跟随软件的界面语言设置；可分别切换 `English / 简体中文` 查看对应语言内容。可用控件：

- `Include acknowledgements`：关闭时保存的清单不再包含 `acknowledgements` 节点，程序回退到内置默认鸣谢；重新开启会以默认鸣谢内容重建。
- `English / 简体中文`：分别编辑标题、摘要和分组标题；鸣谢名单中英文共用，每行一个人名，在任一语言下修改名单都会同步到另一语言。
- `Add / Remove / Move` 图标：添加、删除和调整分组顺序；添加分组时同时为中英文各建一个分组，删除时同时删除两语言同一位置的分组。至少保留一个分组，若要完全隐藏鸣谢请关闭 `Include acknowledgements`。

鸣谢位于 `release/release-notes.json` 顶层的 `acknowledgements` 节点，与版本公告同样要求中英文分组数和条目数一致；保存前会做这项校验，若外部文件缺少该节点也能正常打开并使用默认鸣谢。改动与版本内容共用同一份草稿状态，同样只在 `Save Version` 时写入源码。

## 保存与显示

`Save Version` 会执行一次带校验与异常回滚的暂存保存：

1. 校验版本唯一性、日期和双语结构。
2. 把全部公告按版本号降序写回 `release/release-notes.json`。
3. 把所选版本设为当前源码版本，同时更新 `Version`、`AssemblyVersion`、`FileVersion` 和 `InformationalVersion`。
4. 回读两个文件；进程内任一步骤失败时尽力恢复保存前内容。

保存和发布前都会检查两个源码文件是否在工具打开后被其他程序修改；检测到外部变更时会拒绝覆盖或发布，并要求重新启动工具载入最新内容。发布脚本还会在构建开始与正式提交前核对管理器传入的两个 SHA-256，避免预览内容与实际打包内容不一致。两个文件分别替换，因此断电或进程被强制结束不属于跨文件原子事务保证范围。

程序只显示满足以下条件的公告：

- `Show in application` 已开启。
- 公告版本不高于当前程序集版本。

因此可以隐藏当前版本公告，也可以提前管理未来版本，而不会让较旧的正式包显示未来公告。`Preview` 使用正式编辑器的 `ReleaseNotesPanel` 渲染所选语言，并在所选版本公告之后附加当前草稿中的鸣谢，预览结果与发布包内一致。预览直接读取内存中的草稿，编辑标题、摘要、分区或鸣谢后无需先保存即可切到 `Preview` 查看最终效果；发布前的保存与指纹校验仍按原规则执行。

## 发布版本

在 **发布** 页用复选框选择插件。新增插件或修改资源后，点击 **刷新列表**。刷新按 ID 保留选择。可用的目标如下。

| 打包类型 | 选择规则 | 默认输出 |
| --- | --- | --- |
| 引擎（EXE） | 所选版本必须已保存且与源码一致。留空生成基础引擎，也可勾选一个或多个插件 | `artifacts/release` 中的单个 EXE |
| 仅打包插件（.V2DPlugin） | 至少勾选一项。各插件使用自己的版本，不要求保存引擎公告草稿 | `artifacts/extensions` 中每个插件一个文件 |

**已验证结果** 下拉框可切换各个文件，核对大小和 SHA-256。点击 **打开目录** 定位当前文件。插件批量发布先暂存整批，提交失败时回滚本批已替换的文件，保留目录内其他文件。

声明式插件放在 `extensions/Plugins/<目录>/plugin.json`，也可从 `extensions/Examples` 选择示例。管理器和 [SDK](../extensions/PluginSdk/README.md) 共用清单、图片校验与源码指纹。声明式插件的包名为 `<id>-<version>.V2DPlugin`，使用 ZIP 容器。打包引擎时会在临时目录试装内嵌插件，不写发布者的用户安装目录。

```powershell
# 随引擎带上暮色和 MC 场景扩展
scripts\publish-single-exe.ps1 -Package Engine -PluginIds "example.dusk,minecraft-scene"

# 分别生成两个独立插件
scripts\publish-single-exe.ps1 -Package Plugins -PluginIds "example.layer-tools,example.dusk"
```

`-Package Plugins` 返回 schema 2 结果，`artifacts` 中每项列出 ID、版本、路径、大小、上限和摘要。引擎和旧的单 MC 命令继续返回 schema 1。

MC 场景扩展的版本来自 `extensions/MinecraftScene/MinecraftScene.csproj`。引擎勾选 MC 时引用内置天气模块，纹理作为一个归档随 EXE 发布，首次使用时解压到用户目录并按内容摘要复用。独立发布可使用 `-Package Plugins -PluginIds minecraft-scene` 或兼容命令 `-Package MinecraftScene`。产物 `MinecraftScene-<version>.V2DPlugin` 包含描述文件、纹理和签名的 `MinecraftScene.dll`。引擎提供 `Vector2D.ExtensionContracts.dll`。

独立 MC 扩展使用 ECDSA P-256 签名。发布账号的密钥位于 `%LOCALAPPDATA%\Vector2DAnimationEngine\Publishing\minecraft-scene-v1.dpapi`，由当前 Windows 用户的 DPAPI 保护。发布前请备份发布身份，迁移时需由原账号解密并在新账号下重新保护。核对 `extensions/MinecraftScene/publisher.pub` 后再签名，私钥缺失或不匹配会中止发布。更换公钥会影响已发布引擎对新包的信任。

引擎发布流程包括以下步骤。

1. 校验源码版本、公告版本和四个程序集版本属性一致。
2. 构建编辑器并实际加载嵌入的 Release Notes 清单。正式引擎打包时脚本传入 `-p:IncludeBenchmarks=false`，将开发用的基准和回归用例留在源码构建中。需要运行 `--bench` 或 `--bench-*` 时，请使用仓库的验证脚本。
3. 构建引导程序，校验应用 DLL 与引导 EXE 的产品版本和文件版本。
4. 在内存中按固定顺序归档引擎，使用 Windows LZMS 以 16 MiB 的块压缩。验证日志留在临时目录。再次打包时，只有将上一次的压缩缓存解开后，长度和 SHA-256 都与本次完整归档一致，才会复用。删除 `distribution-launcher\obj\application.zip.lzms` 即可强制重新压缩。
5. 启动器自检验证引擎、渲染库、扩展契约和 `Tools\q0fla` 下的导入器、许可证与说明。自检还会模拟导入器丢失，重新部署并调用恢复的导入器读取一份小型 FLA。
6. 生成唯一的 `VectorAnimationEngine-<version>-win-x64.exe`，校验路径、实际字节数和 SHA-256。引擎结果中的 `maximumBytes` 为 `null`，没有固定的 EXE 大小上限。解包安全限制继续生效。独立 MC 插件包须小于 128 MiB，声明式插件包最大 72 MiB。

引擎默认输出为 `artifacts\release`。自定义引擎输出目录必须为空；仓库根目录始终被拒绝，因为根目录 `VectorAnimationEngine.exe` 只属于源码开发启动器。

正式引导 EXE 和编辑器共用 `assets/branding/vector2d-icon.ico`，并将其内嵌为窗口图标资源。该 ICO 由同目录的 `vector2d-icon.svg` 生成，包含 16、20、24、32、40、48、64、128、256 像素的透明图像；更新 SVG 后须同步重新生成 ICO。发布目录不额外输出图标文件。

发布时编辑功能会锁定，输出和错误会实时显示在日志区。点击 `Cancel` 会发出协作式取消请求；当前构建或自检步骤完成后，脚本会在正式文件提交前停止。进入最终提交后不会强制中断，而是完成文件替换、校验和结果回传，避免留下部分提交的发布目录。新包完成全部校验前不会替换已有成功产物。

提交成功后的旧产物清理失败只产生警告，不回滚已验证的新 EXE。若提交回滚无法恢复全部文件，脚本会保留发布目录旁的 `.v2d-release-backup-*` 备份并输出恢复位置；确认恢复前不要删除它。正式输出目录仍仅包含发布 EXE。

Failure to clean up an old artifact after a successful commit only produces a warning; it does not roll back the verified new EXE. An incomplete rollback preserves the sibling `.v2d-release-backup-*` directory and reports its recovery path. Do not delete that backup before recovery is confirmed.

## 数据职责

- `release/release-notes.json` 是程序内双语公告和鸣谢的唯一数据源，并作为资源嵌入正式编辑器。
- `docs/RELEASE_NOTES_<version>.md` 是对应历史发布包的阅读文档，不由 Release Manager 自动覆盖。
- 正式发布始终通过 `scripts/publish-single-exe.ps1`，不得把其他构建结果复制到发布目录冒充正式包。
