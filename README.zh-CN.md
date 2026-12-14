<h1>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/psygames-lab/.github/main/profile/assets/marks/dark/psyunity.png">
    <img align="absmiddle" src="https://raw.githubusercontent.com/psygames-lab/.github/main/profile/assets/marks/psyunity.png" width="56" height="56" alt="">
  </picture>
  PsyUnity
</h1>

[English](README.md) · [官网](https://psygames-lab.github.io/) · [PsyGames Lab](https://github.com/psygames-lab/.github/blob/main/profile/README.zh-CN.md) · [契约速查](https://github.com/psygames-lab/psyspec/blob/main/README.zh-CN.md#契约速查)

**当前为开发骨架。** 现阶段只能在本地查看计划对接的 PsySpec 版本。行为事件采集、会话导出及 [PsyBridge](https://github.com/psygames-lab/psybridge) 通信仍在规划中。

C# 程序集已单独编译通过。尚未在 Unity 编辑器中验证导入和 Play 模式。

## 试用 Unity 包

在测试项目的 Package Manager 中选择 **Install package from git URL**，粘贴下方地址。本地开发可用 **Install package from disk** 选择仓库根目录的 [package.json](package.json)。

```
https://github.com/psygames-lab/psyunity.git
```

在宿主项目中新建 `Assets/CheckPsyUnity.cs`，将脚本挂到已激活的 GameObject，然后进入 Play 模式。

```csharp
using PsyGamesLab.PsyUnity;
using UnityEngine;

public class CheckPsyUnity : MonoBehaviour
{
    void Start()
    {
        Debug.Log($"PsySpec {PsySpecTargets.EventSchema} / Bridge {PsySpecTargets.BridgeProtocol}");
    }
}
```

控制台预期输出 `PsySpec 0.2.0 / Bridge 0.1`。如果脚本位于自定义程序集中，请添加对 `PsyGamesLab.PsyUnity` 的引用。

[Runtime/PsySpecTargets.cs](Runtime/PsySpecTargets.cs) 声明计划对接的版本。首个采集目标是记录一局包含三次响应的本地会话，并通过 [PsySpec 核对](https://github.com/psygames-lab/psyspec/blob/main/README.zh-CN.md#第一次使用)。
