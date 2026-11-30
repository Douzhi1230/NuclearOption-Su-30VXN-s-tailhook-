# Su-30 Tail Hook / 苏-30 尾钩

I apologize for this AI-made mod; I'm an outsider to all this. 
生成这一坨AI模组，作为完全的外行，我很抱歉

If something breaks, the AI is the only one fixing it — and I'll push it as far as I can.
如果有问题，我会尽可能让AI去修复的

All of the following content was written by DeepseekV4.1F.
以下内容皆为大肥鱼V4.1F生成

A BepInEx plugin that gives Su-30 variants a working carrier arrestor hook, reusing the game's own `TailHook` physics — deploy, wire catch, and retract are all original-game behaviour.

一个给苏-30 系列加装舰载尾钩的 BepInEx 插件。直接复用游戏原版 `TailHook` 物理：放下、勾索、收回全部走原版逻辑，不自己实现一套。

> Tested on Su-30VXN (Solar Su-30). No game or third-party mod assets are included in this repository.
> 在 Su-30VXN（SolarSu30_1.0.1.1）上验证。本仓库不包含任何游戏或第三方模组资源。

---

## Features / 功能

- Adds a `Tail Hook` loadout station to matching Su-30 aircraft.  
  给匹配的苏-30 增加一个 `Tail Hook` 挂载列。
- Uses the original `TailHook` component: same deploy conditions, wire detection and trap forces as stock carrier aircraft.  
  使用原版 `TailHook` 组件：放下条件、阻拦索检测、勾索受力与原版舰载机一致。
- Hook model is cloned at runtime from the game's own `TailHook_Multirole1` definition — no external model files.  
  尾钩模型在运行时从游戏自带的 `TailHook_Multirole1` 定义克隆，不附带任何外部模型文件。
- Geometry is tunable in-game via Configuration Manager (F1), applied within a second.  
  几何参数可在游戏内用 Configuration Manager（F1）调整，约 1 秒内生效。
- Optional multiplayer definition sharing so the custom mount survives network serialization.  
  可选的联机定义共享，让自定义挂载能通过网络序列化。

## Requirements / 依赖

- Nuclear Option 0.34.6  
  Nuclear Option 0.34.6
- BepInEx 5.x (Harmony is bundled with BepInEx)  
  BepInEx 5.x（Harmony 随 BepInEx 提供）
- Solar Su-30. **Not included** — you need your own copy.  
  Solar Su-30。**本插件不包含它**，需要自备。

## Installation / 安装

1. Install BepInEx 5.x into the game folder.  
   把 BepInEx 5.x 装进游戏目录。
2. Copy `Su30TailHook.dll` into `BepInEx/plugins/`.  
   把 `Su30TailHook.dll` 复制到 `BepInEx/plugins/`。
3. Start the game and spawn the Su-30. The hook is created automatically on player aircraft.  
   启动游戏、出生苏-30，玩家机会自动建钩。

Do not keep two copies of this plugin (same GUID) in `plugins/` — remove the old file when upgrading.  
不要在 `plugins/` 里放同 GUID 的两份插件，升级时删掉旧文件。

## Configuration / 配置

Config file: `BepInEx/config/com.dsh.su30tailhook.cfg`. Every value can also be edited live in F1.  
配置文件：`BepInEx/config/com.dsh.su30tailhook.cfg`，所有项也可在 F1 面板实时修改。

### General

| Key | Default | Meaning |
|---|---|---|
| `Enable` | `true` | Master switch / 总开关 |
| `Verbose` | `true` | Extra logging / 详细日志 |

### Hook

| Key | Default | Range | Meaning |
|---|---|---|---|
| `Hinge Aft (m)` | `2.0` | -8..8 | Hinge position along the tail; positive = toward the tail / 铰点沿机身前后，正数向机尾 |
| `Hinge Height (m)` | `2.019` | -2..6 | Hinge height above the lowest point (tyre contact) / 铰点相对整机最低点的高度 |
| `Hook Length (m)` | `2.9492` | 0.3..6 | Hook arm length; the visual is scaled to match / 钩长，模型按比例缩放 |
| `Hook Mass (kg)` | `120` | 10..2000 | `TailHook.mass`, affects trap force / 勾索时的质量参数 |
| `Hook Pitch (deg)` | `30` | 0..90 | Downward swing when deployed / 放下时向下摆的角度 |
| `Nudge X/Y/Z (m)` | `0` | -5..5 | Final offset / 最后的位置微调 |

### Visual

| Key | Default | Meaning |
|---|---|---|
| `Show Visual` | `true` | Draw the hook model / 显示钩子模型 |
| `Donor Key Contains` | `kr67` | Filter for the last-resort scene donor / 场景兜底捐献者的筛选词 |
| `Stock Hook Model` | `true` | Use the stock mesh instead of a cylinder / 用原生模型而不是圆柱 |
| `Template Key Contains` | `kr67` | Filter for standalone `*_tailhook` definitions / 独立尾钩定义的筛选词 |

`Template Key Contains` notes / 说明:

- `kr67` matches nothing as a standalone definition (KR-67's hook is skinned into its mesh), so it falls back to any loaded hook — usually `TailHook_Multirole1`.  
  `kr67` 在独立定义里匹配不到（KR-67 的钩子焊在蒙皮里），会回落到任意可用钩子，通常是 `TailHook_Multirole1`。
- Set `trainer` for the TA-30 style, or `multirole` to pin the current model.  
  想用 TA-30 造型填 `trainer`，锁定当前造型填 `multirole`。

### Loadout

| Key | Default | Meaning |
|---|---|---|
| `Station Name` | `Tail Hook` | Name of the extra loadout column / 挂载列名称 |
| `Strict Station Requirement` | `false` | Only build the hook when the station is selected / 仅当该挂载列被选中时才建钩 |

### Network

| Key | Default | Meaning |
|---|---|---|
| `Share Definition Index` | `true` | Register the runtime mount in `Encyclopedia.IndexLookup` so loadout serialization does not throw / 把运行时挂载注册进索引，避免挂载序列化抛异常 |

## How it works / 原理

1. A Harmony prefix on `WeaponManager.InitializeWeaponManager` appends a synthetic `HardpointSet` named `Tail Hook` with a runtime `WeaponMount` (`jsonKey = dsh_tailhook`, `tailHook = true`).  
   在 `WeaponManager.InitializeWeaponManager` 上加前缀，追加一个名为 `Tail Hook` 的合成挂载组和运行时 `WeaponMount`（`jsonKey = dsh_tailhook`，`tailHook = true`）。
2. `LoadoutSelector.ShowHardpoints` and `WeaponChecker.GetAvailableWeaponsNonAlloc` are patched so the column and its option exist in the hangar.  
   修补 `LoadoutSelector.ShowHardpoints` 与 `WeaponChecker.GetAvailableWeaponsNonAlloc`，让挂载列和选项出现在机库。
3. For player Su-30s, the plugin builds a `Su30TailHookRig` (`hinge` / `hook` / `hookEnd`) and attaches the game's `TailHook` component via reflection.  
   对玩家的苏-30 建 `Su30TailHookRig`（`hinge` / `hook` / `hookEnd`），用反射挂上原版 `TailHook` 组件。
4. Anchor is computed from the airframe's local bounds, then frozen once valid; re-computed only when the aircraft is parked and the config changes.  
   锚点由机体局部包围盒算出，有效后冻结；只有停在地面且配置变化时才重算。
5. `TailHook.CheckDeployConditions` handles deployment (low, slow, descending) and retraction; `FixedUpdate` does the wire `Linecast` and `ArrestorGear.Hook`.  
   `TailHook.CheckDeployConditions` 负责放下（低空、低速、下降）与收回；`FixedUpdate` 做阻拦索 `Linecast` 和 `ArrestorGear.Hook`。

## Known limitations / 已知限制

- With `Strict Station Requirement = false`, the hook is built for every player Su-30 even if the station is not selected — the game drops the extra loadout entry at spawn, so per-selection gating is unreliable in this version.  
  `Strict Station Requirement = false` 时，即使没选挂载列也会给所有玩家苏-30 建钩——游戏在出生时会丢掉多出来的挂载项，因此这个版本里“按选择决定”并不可靠。
- Multiplayer requires the same plugin version and the same mod load order on every client.  
  联机需要所有客户端使用相同插件版本、相同模组加载顺序。
- Only Su-30 variants whose `jsonKey`/name normalizes to contain `su30` are handled.  
  只处理 `jsonKey`/名称归一化后包含 `su30` 的苏-30 变体。

## Build / 编译

```bat
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set MANAGED=E:\SteamLibrary\steamapps\common\Nuclear Option\NuclearOption_Data\Managed
set CORE=E:\SteamLibrary\steamapps\common\Nuclear Option\BepInEx\core

%CSC% -nologo -target:library -platform:anycpu -out:Su30TailHook.dll src\Su30TailHook.cs ^
  -r:"%MANAGED%\netstandard.dll" -r:"%CORE%\BepInEx.dll" -r:"%CORE%\0Harmony.dll" ^
  -r:"%MANAGED%\Assembly-CSharp.dll" -r:"%MANAGED%\Mirage.dll" ^
  -r:"%MANAGED%\UnityEngine.dll" -r:"%MANAGED%\UnityEngine.CoreModule.dll" ^
  -r:"%MANAGED%\UnityEngine.PhysicsModule.dll" -r:"%MANAGED%\UnityEngine.InputLegacyModule.dll"
```

The build uses C# 5 (no `out var`, no string interpolation).  
构建使用 C# 5 语法（不支持 `out var`、字符串插值）。

## Credits / 致谢

- Hook model: cloned at runtime from the game's built-in `TailHook_Multirole1` definition.  
  尾钩模型：运行时从游戏自带 `TailHook_Multirole1` 定义克隆。
- Made with permission from Solar (KyLE), author of Solar Su-30.  
  经 Solar（KyLE，Solar Su-30 作者）许可制作。
- No third-party mod files, models, textures or audio are bundled.  
  不打包任何第三方模组文件、模型、贴图或音频。

## Disclosure / 声明

The code in this repository was written entirely by an AI agent, with only minimal human intervention and testing.  
本仓库代码全程由 AI 编写，人工仅做最低限度的干预与测试。

## License / 许可证

MIT — see `LICENSE`. The license covers this plugin's source code only and does not grant any rights to third-party mod assets.  
MIT，见 `LICENSE`。许可证只覆盖本插件源码，不授予任何第三方模组资源的权利。
