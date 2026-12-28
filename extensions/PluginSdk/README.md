# Vector 2D 本地插件 SDK v1

只用文本编辑器也能做插件。作者声明资源、菜单和操作参数，编辑器创建窗口，预览要改的图层，用户确认后才修改工程。通用插件没有启动脚本、网络请求、任意文件访问或加载外部 DLL 的入口。MC 签名模块使用独立接口。

## 第一个插件

将下列内容保存为 UTF-8 的 `plugin.json`，直接压缩这个文件，打开 ZIP 后第一层应当能看到它。打开 **视图 → 扩展**，进入 **扩展 → 插件管理器 → 安装或更新**。安装后重新展开 **扩展 → 镜头编号 → 给图层编号**。输入前缀，检查预览，应用后试试 `Ctrl+Z`。

```json
{
  "apiVersion": 1,
  "id": "studio.shot-numbering",
  "version": "1.0.0",
  "name": "Shot Numbering",
  "nameZh": "镜头编号",
  "commands": [
    {
      "id": "number",
      "title": "Number layers",
      "titleZh": "给图层编号",
      "action": "renameLayers",
      "input": "Prefix",
      "inputZh": "前缀",
      "defaultText": "Shot ",
      "template": "{text}{index}"
    }
  ]
}
```

## 两个可直接修改的项目

- [图层小助手](../Examples/LayerTools/plugin.json) 演示批量命名、添加前缀、新建图层和按名称显隐。先创建 Draft 图层，再试隐藏和显示。
- [暮色](../Examples/Dusk/plugin.json) 演示 PNG 和配色。把 `star.png` 与清单放在一起。配色也可以单独成包。

如果安装了 .NET 8 SDK，可以从含有 `extensions` 目录的根目录运行以下命令。工具只打包已声明文件，成功后会替换指定的输出 ZIP。安装时编辑器还会解码并检查 PNG。

```powershell
dotnet run --project extensions/PluginSdk -c Release -- extensions/Examples/LayerTools artifacts/plugin-preview/LayerTools.zip
dotnet run --project extensions/PluginSdk -c Release -- extensions/Examples/Dusk artifacts/plugin-preview/Dusk.zip
```

使用 C# 的作者可以引用 [Vector2D.ExtensionContracts.csproj](../Contracts/Vector2D.ExtensionContracts.csproj)。通过 `PluginManifest` 和 `PluginCommand` 生成声明，用 `ToJson()` 输出已校验的 UTF-8 字节，或用 `PluginManifest.Parse(bytes)` 检查清单。作者的 C# 代码在制作时运行，用户只需安装生成的 ZIP。

## 清单字段

JSON 字段区分大小写。未知字段、重复键及不兼容的接口版本会被拒绝。至少提供一项资源或命令。未填写中文文本时使用主文本。

| 字段 | 说明 |
| --- | --- |
| `apiVersion` | 必填，整数 1 |
| `id` | 必填，1–64 个小写 ASCII 字母、数字、点、下划线或连字符，首尾为字母或数字。避免连续点、Windows 设备名及保留的 `minecraft-scene`、`minecraftscene`。建议使用作者前缀 |
| `version` | 必填，三段数字如 `1.0.1`，不带前导零和版本后缀 |
| `name`、`nameZh` | 菜单名称，各最多 64 个字符，前者必填 |
| `author` | 可选，最多 80 个字符，仅作展示，编辑器不认证作者 |
| `description`、`descriptionZh` | 可选，单行简介，各最多 512 个字符 |
| `images` | 最多 64 个不同的 PNG 文件名，含扩展名最多 64 个字符，主名沿用 ID 字符规则，后缀为小写 `.png` |
| `colors` | 最多 64 个 `#RRGGBB` 字符串 |
| `commands` | 最多 16 个命令，每项生成一个菜单入口和一个独立的预览面板 |

### 命令与面板

每个命令需要唯一的 `id`（最多 48 个字符）、`title` 和 `action`。可提供 `titleZh`。标题和输入标签最多 64 个字符。文本不含控制字符。以下操作面向当前绘图、正在编辑的元件或场景主时间轴。

| `action` | 作用 | 参数 |
| --- | --- | --- |
| `renameLayers` | 逐层生成新名字 | 必填 `template`，可选 `scope` 和 `contains` |
| `createLayer` | 添加一个图层 | 必填 `template`，只允许常量和 `{text}` |
| `showLayers`、`hideLayers` | 设置图层自身的可见状态 | 可选 `scope` 和 `contains`，不接受模板 |

- `scope` 默认 `all`，可设为 `active` 仅处理当前层。`contains` 按原名做不区分大小写的子串匹配，最多 80 个字符。匹配包含文件夹。绘图锁定层及被父级锁定的层会跳过。
- `template` 最多 160 个字符。`{name}` 是原名，`{index}` 按符合条件的图层顺序从 1 编号，`{text}` 来自面板的文本框。占位符只展开一次。最终名称去除首尾空白后须为 1–80 个字符。任何一项不合规都会阻止整批应用。
- 使用 `{text}` 时需提供 `input` 作为输入框标签，可以再提供 `inputZh` 和 `defaultText`（最多 80 个字符）。没有占位符时省略输入相关字段。
- 面板最多显示前 200 项变化，实际应用全部变化。取消、没有变化或预览期间图层发生变动时不会提交。成功应用一次产生一条撤销记录。

## 包大小与更新

ZIP 最大 72 MiB，只放根目录的 `plugin.json`（最多 64 KiB）和已声明的图片，无子目录。单图最多 8 MiB，每边最多 4096 像素。全部图片解压后合计最多 64 MiB，总像素数最多 67,108,864。

更新时保持 `id` 不变，递增 `version` 后重新打包。相同 ID 的替换需要用户确认，包括重装或降级。编辑器保留上一版和原来的启停状态。回退会交换当前版与上一版。不同 ID 可以并存。插件按 Windows 用户存储在 `%LOCALAPPDATA%\VectorAnimationEngine\Plugins`，不随工程分发。发给他人前保存工程，已应用的普通图层和素材不需要接收方安装插件。

## English quick start

Zip the contents of either example folder with `plugin.json` at the archive root, or run the .NET 8 packaging commands above. Open **View → Extensions → Plugin Manager** and choose **Install / Update**. Reopen Extensions to run the plugin. Use a unique lowercase ID and keep it stable across updates. Use the same ID to replace a local version after confirmation.

API v1 accepts PNG images, RGB palettes and declarative layer commands. The host generates a preview panel for each command. A template with `{text}` requires an `input` label. Use `{name}` and `{index}` for the original name and one-based numbering. Rename and visibility commands support `scope` (`all` or `active`) and case-insensitive `contains`. Each confirmed layer operation is undoable in one step. The host does not run third-party scripts or assemblies.
