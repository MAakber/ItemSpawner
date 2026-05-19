<div align="center">

# Item Spawner / 物品生成器

**A compact in-game item spawning panel for `Casualties Unknown Demo`.**  
**一个用于 `Casualties Unknown Demo` 的游戏内物品生成面板。**

![Version](https://img.shields.io/badge/version-1.0.1-blue)
![BepInEx](https://img.shields.io/badge/BepInEx-plugin-f6c343)
![Game](https://img.shields.io/badge/game-Casualties%20Unknown%20Demo-2f2f2f)
![License](https://img.shields.io/badge/license-MIT-green)
![Language](https://img.shields.io/badge/UI-%E4%B8%AD%E6%96%87%20%7C%20English-orange)

[![Item Spawner social preview](https://socialify.git.ci/MAakber/ItemSpawner/image?description=1&font=Inter&forks=1&issues=1&language=1&name=1&owner=1&pattern=Plus&pulls=1&stargazers=1&theme=Auto)](https://github.com/MAakber/ItemSpawner)

</div>

> [!WARNING]
> 中文：本插件只在 `Casualties Unknown Demo V6.1` 上测试过，其他游戏版本的兼容性未知。  
> English: This plugin has only been tested on `Casualties Unknown Demo V6.1`. Compatibility with other game versions is unknown.

## 目录 / Contents

- [简介 / Overview](#简介--overview)
- [功能 / Features](#功能--features)
- [安装 / Install](#安装--install)
- [编译方法 / Compile Method](#编译方法--compile-method)
- [配置 / Configuration](#配置--configuration)
- [打包说明 / Packaging](#打包说明--packaging)
- [作者 / Author](#作者--author)
- [许可证 / License](#许可证--license)

## 简介 / Overview

物品生成器是 `Casualties Unknown Demo V6.1` 的 BepInEx 插件，用于在游戏内搜索、筛选并生成已注册物品。它面向本地调试、测试和单机 Mod 使用，不包含网络访问或外部进程调用。

Item Spawner is a BepInEx plugin tested on `Casualties Unknown Demo V6.1`. It lets you search, filter, and spawn registered in-game items from an in-game panel. It is intended for local testing, debugging, and single-player mod use, with no network access or external process execution.

## 功能 / Features

| 中文 | English |
| --- | --- |
| 按名称或物品 ID 搜索并生成物品。 | Search and spawn items by name or item ID. |
| 支持全部、收藏和分类筛选。 | Filter by all items, favorites, or item categories. |
| 收藏会持久保存，重启游戏后仍然保留。 | Favorites are persisted after restarting the game. |
| UI 支持中文和 English，并可跟随游戏语言。 | The UI supports 中文 and English, with an auto language mode. |
| 面板支持拖动、缩放、复古像素边框和半透明背景。 | The panel supports dragging, scaling, retro pixel borders, and translucent backgrounds. |
| 可开启穿透模式，让面板打开时仍可操控角色。 | Passthrough mode can keep player controls active while the panel is open. |
| 鼠标悬停在物品图标上时，复用游戏原生物品详情弹窗。 | Hovering item icons reuses the game's native item tooltip. |

## 安装 / Install

1. 先为游戏安装 BepInEx。 / Install BepInEx for the game first.
2. 将 `ItemSpawner.build.dll` 放到以下位置。 / Copy `ItemSpawner.build.dll` to:

```text
BepInEx/plugins/ItemSpawner/ItemSpawner.build.dll
```

3. 启动游戏。 / Launch the game.
4. 默认按 `LeftControl + I` 打开或关闭面板。 / Press `LeftControl + I` by default to open or close the panel.

## 编译方法 / Compile Method

在本地游戏目录中编译：

Compile from the local game directory:

```powershell
cd Tools\ItemSpawner
.\build.ps1
```

该方法会编译 `Plugin.cs`，并把生成的 DLL 放到：

This method compiles `Plugin.cs` and places the generated DLL at:

```text
BepInEx/plugins/ItemSpawner/ItemSpawner.build.dll
```

如果游戏正在运行，Windows 可能会锁定已部署的 DLL。请关闭游戏后重新编译。

If the game is running, Windows may lock the deployed DLL. Close the game and compile again.

## 配置 / Configuration

BepInEx 会把配置写入：

BepInEx writes the config to:

```text
BepInEx/config/casualtiesunknown.item-spawner.cfg
```

| 配置项 / Setting | 说明 / Description |
| --- | --- |
| `Hotkey/ToggleShortcut` | 打开或关闭面板。 / Opens or closes the panel. |
| `Favorites/FavoriteItemIds` | 已收藏物品 ID。 / Persisted favorite item IDs. |
| `UI/Language` | `Auto`、`ZhHans` 或 `English`。 / `Auto`, `ZhHans`, or `English`. |
| `UI/MousePassthrough` | 面板打开时是否允许继续操控角色。 / Whether player controls keep working while the panel is open. |
| `Layout/PanelScale` | 面板缩放比例。 / Panel scale multiplier. |

## 打包说明 / Packaging

上传 Mod 时只需要包含插件 DLL 和文档，不要包含游戏本体文件、BepInEx 核心 DLL、Unity DLL 或本地配置文件。

When uploading the mod, include only the plugin DLL and documentation. Do not include game files, BepInEx core DLLs, Unity DLLs, or local config files.

推荐包含：

Recommended files:

```text
BepInEx/plugins/ItemSpawner/ItemSpawner.build.dll
README.md
LICENSE
SECURITY.md
```

## 作者 / Author

**Aakber (小叶子)**

## 许可证 / License

MIT。详见 `LICENSE`。

MIT. See `LICENSE`.

本项目不包含游戏资源、游戏程序集、BepInEx、Harmony、Unity 程序集或 TextMeshPro 程序集；这些仅作为本地构建和运行依赖。

This project does not include game assets, game assemblies, BepInEx, Harmony, Unity assemblies, or TextMeshPro assemblies. Those are external dependencies required only for local build and runtime.
