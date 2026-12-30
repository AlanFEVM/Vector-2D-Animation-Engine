# Documentation

This directory separates current product behavior from version-specific history.

## Current Documentation

- [用户指南](USER_GUIDE.md) 和 [图文手册](manual/index.html) 介绍工作流、快捷键和已知限制。[便携版手册](manual/用户使用手册-0.3.0.html) 对应 0.3.0。
- [工程开发](../README.md) 说明源码结构、启动与验证方式。[工作台布局](UI_COMPOSITION.md) 记录面板组合与控件交互约定。
- [Release Manager](RELEASE_MANAGER.md) 介绍版本和双语发布说明管理。[官网与管理后台](ADMIN_SYNC.md) 说明内容同步、部署与协作流程。

## 源码与文档维护

| 主题 | 代码入口 | 相关资料 |
| --- | --- | --- |
| 工程与素材 | [单文件容器](../native/App/ProjectPackageStore.cs) · [工程目录读写](../native/App/ProjectVaultStore.cs) | [工程结构](../wiki/项目目录.md) · [素材库](../wiki/素材库.md) |
| 时间轴与层级 | [时间轴](../native/UI/TimelineStrip.cs) · [层级](../native/UI/HierarchyPanel.cs) · [素材树](../native/UI/LibraryVaultPanel.cs) | [工作区](encyclopedia/src/content/docs/workspaces.md) · [时间轴](../wiki/时间轴.md) |
| 手册与百科 | [图文手册](manual/index.html) · [百科源文件](encyclopedia/src/content/docs/) · [独立词条](../wiki/README.md) | [本地预览](encyclopedia/README.md) · [配图导出](WIKI_IMAGES.md) |
| Flash 导入 | [编辑器入口](../native/App/Import/Flash/FlashProjectImport.cs) · [格式转换](../native/App/Import/Flash/) · [动画包](../native/App/Import/AnimationBundleImporter.cs) | [验证方法](#flash-import-checks) · [历次导入审计](FLA_IMPORT_AUDIT.md) |
| Minecraft 扩展 | [编辑器集成](../native/Extensions/MinecraftScene/) · [天气模块](../extensions/MinecraftScene/) | [扩展边界与规划](NATIVE_EXTENSIONS_PLAN.md) · [升级与性能回归](MINECRAFT_REGRESSION_PLAN.md) |

更新操作说明时同步用户指南、图文手册和相关百科词条。Starlight 在开发与构建前复制手册、配图和用户指南。请直接编辑源文件。仓库根目录的 `wiki/` 有独立的正文与索引。

## Flash import checks

- **复现编辑器打开文件**时，使用 [交互测试](../scripts/test-fla-interaction.ps1)。它与主窗体共用 `FlashProjectImport.Load`。`.fla` 交给 [q0fla](../tools/q0fla/README.md)，两个测试模式都走这条路径。对照导入报告检查帧率、可见内容和转换损失。
- **批量检查 XFL 兼容性**时，使用 [扫描脚本](../scripts/test-fla-import.ps1)。它调用 `FlashDocumentImporter.Load`，记录导入、保存、重开与结构比较结果。记录构建、素材清单和首个失败阶段，修复后用同一清单复测。
- **修改导入链路**时，把最小夹具加入 [Timeline 的 Flash 回归](../native/App/Benchmark.FlashImport.cs)。核对曝光、稳定引用、原件不变和失败时的工程保护。保留路径、DTD、递归、容量和冲突校验。分别记录可编辑性、整帧烘焙、脚本或音频缺失，有视觉变化时另做 Adobe 对照和回退渲染检查。

## Release History

| Version | Release notes |
| --- | --- |
| 0.4.0 | [RELEASE_NOTES_0.4.0.md](RELEASE_NOTES_0.4.0.md) |
| 0.3.0 | [RELEASE_NOTES_0.3.0.md](RELEASE_NOTES_0.3.0.md) |
| 0.2.7 | [RELEASE_NOTES_0.2.7.md](RELEASE_NOTES_0.2.7.md) |
| 0.1.12 | [RELEASE_NOTES_0.1.12.md](RELEASE_NOTES_0.1.12.md) |
| 0.1.11 | [RELEASE_NOTES_0.1.11.md](RELEASE_NOTES_0.1.11.md) |
| 0.1.9 | [RELEASE_NOTES_0.1.9.md](RELEASE_NOTES_0.1.9.md) |
| 0.1.7 | [RELEASE_NOTES_0.1.7.md](RELEASE_NOTES_0.1.7.md) |
| 0.1.6 | [RELEASE_NOTES_0.1.6.md](RELEASE_NOTES_0.1.6.md) |
| 0.1.5 | [RELEASE_NOTES_0.1.5.md](RELEASE_NOTES_0.1.5.md) |

Release notes describe what changed in a specific package. When release notes and the user guide differ, use the release notes for that historical package and the user guide for the current source tree.
