# Documentation

This directory separates current product behavior from version-specific history.

## Current Documentation

- [官网与管理后台](ADMIN_SYNC.md) 涵盖部署、双管理员协作、发布一致性与内容同步验收。

- [机制百科（Starlight 预览）](encyclopedia/README.md)：机制分类索引与本地预览方式。

- [中文图文使用手册（HTML）](manual/index.html) covers the current workflows. The [portable 0.3.0 edition](manual/用户使用手册-0.3.0.html) documents its original version.

- [User Guide](USER_GUIDE.md): current source behavior, workflows, shortcuts, troubleshooting, and limitations.
- [原生扩展与主线功能计划](NATIVE_EXTENSIONS_PLAN.md)：入口、后续文件格式和 MC 试点的实施顺序。
- [UI Composition and Layout Contracts](UI_COMPOSITION.md): component boundaries, inspector field sizing, typography, spacing, and screenshot acceptance.
- [Release Manager](RELEASE_MANAGER.md): source version, bilingual in-app release notes, visibility, preview, and formal packaging.
- [Repository README](../README.md): source development, architecture overview, validation, and release packaging.

## 源码与文档维护

| 需要查找的内容 | 代码或数据入口 | 对应文档 |
| --- | --- | --- |
| 开发启动、编辑器、引擎、舞台、扩展和发布工具 | [源码目录](../README.md#architecture) · [原生工程](../native/VectorAnimationEngine.Native.csproj) | [工作台布局](UI_COMPOSITION.md) · [原生扩展计划](NATIVE_EXTENSIONS_PLAN.md) |
| 工程文件与素材 | [单文件容器](../native/App/ProjectPackageStore.cs) · [工程目录读写](../native/App/ProjectVaultStore.cs) | [工程结构](../wiki/项目目录.md) · [素材库](../wiki/素材库.md) |
| 时间轴与层级 | [时间轴](../native/UI/TimelineStrip.cs) · [层级](../native/UI/HierarchyPanel.cs) · [素材树](../native/UI/LibraryVaultPanel.cs) | [工作区](encyclopedia/src/content/docs/workspaces.md) · [时间轴](../wiki/时间轴.md) |
| 手册与百科 | [图文手册](manual/index.html) · [百科源文件](encyclopedia/src/content/docs/) · [独立词条](../wiki/README.md) | [本地预览](encyclopedia/README.md) · [配图导出](WIKI_IMAGES.md) |
| Flash 导入 | [导入检查脚本](../scripts/test-fla-import.ps1) | [导入审计](FLA_IMPORT_AUDIT.md) · [待办记录](../FLA-to-V2DTodo.md) |
| Minecraft 扩展 | [模块源码](../native/Extensions/MinecraftScene/) | [工程交接](MINECRAFT_ENGINE_HANDOFF.md) · [回归计划](MINECRAFT_REGRESSION_PLAN.md) |

更新操作说明时同步用户指南、图文手册和相关百科词条。Starlight 在开发与构建前复制手册、配图和用户指南。请直接编辑源文件。仓库根目录的 `wiki/` 有独立的正文与索引。

## 历史评审

[面板修复记录](reviews/PANEL_FIXES_2026-11-10.md) 和 [工作区控件评审](reviews/WORKSPACE_CONTROLS_2026-11-15.md) 记录当时的界面。交接文档中的本机日志链接只在原机可用。历史记录、规划和压测目标均不能用作当前构建的验收结果。

## Release History

The [0.4.0 release notes](RELEASE_NOTES_0.4.0.md) cover changes since 0.3.0, including project tabs, pressure-sensitive drawing, Flash animation import, multitrack dubbing and animation export.

| Version | Release notes |
| --- | --- |
| 0.3.0 | [RELEASE_NOTES_0.3.0.md](RELEASE_NOTES_0.3.0.md) |
| 0.2.7 | [RELEASE_NOTES_0.2.7.md](RELEASE_NOTES_0.2.7.md) |
| 0.1.12 | [RELEASE_NOTES_0.1.12.md](RELEASE_NOTES_0.1.12.md) |
| 0.1.11 | [RELEASE_NOTES_0.1.11.md](RELEASE_NOTES_0.1.11.md) |
| 0.1.9 | [RELEASE_NOTES_0.1.9.md](RELEASE_NOTES_0.1.9.md) |
| 0.1.7 | [RELEASE_NOTES_0.1.7.md](RELEASE_NOTES_0.1.7.md) |
| 0.1.6 | [RELEASE_NOTES_0.1.6.md](RELEASE_NOTES_0.1.6.md) |
| 0.1.5 | [RELEASE_NOTES_0.1.5.md](RELEASE_NOTES_0.1.5.md) |

Release notes describe what changed in a specific package. When release notes and the user guide differ, use the release notes for that historical package and the user guide for the current source tree.
