<h1>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/psygames-lab/.github/main/profile/assets/marks/dark/psyunity.png">
    <img align="absmiddle" src="https://raw.githubusercontent.com/psygames-lab/.github/main/profile/assets/marks/psyunity.png" width="56" height="56" alt="">
  </picture>
  PsyUnity
</h1>

[English](README.md) · [官网](https://psygames-lab.github.io/) · [PsyGames Lab](https://github.com/psygames-lab/.github/blob/main/profile/README.zh-CN.md) · [契约速查](https://github.com/psygames-lab/psyspec/blob/main/README.zh-CN.md#契约速查)

**Unity 本地行为采集包 0.1.0。** 支持写入 PsySpec 0.2.0 会话文件，核验固定步长模拟。当前版本尚未接入 [PsyBridge](https://github.com/psygames-lab/psybridge)、硬件打标或录像。协议版本常量仅标识计划接入的版本。

## 试用 Unity 包

在 Package Manager 选择 **Install package from disk**，打开仓库根目录的 [package.json](package.json)。依赖项为 Unity 的 Newtonsoft JSON 包。自定义程序集需要引用 `PsyGamesLab.PsyUnity`。本地验证环境为 Unity 6000.7.0f1 与 Windows x64。

在测试场景中，将以下脚本保存为 `ThreeResponses.cs` 并挂到活动对象。进入 Play 会写入三条模拟响应。

```csharp
using PsyGamesLab.PsyUnity;
using UnityEngine;

public class ThreeResponses : MonoBehaviour
{
    void Start()
    {
        using (var session = new PsySession("three-responses", "pilot"))
        {
            session.BeginBlock();
            session.BeginEpisode();
            session.BeginProbe();
            for (int i = 1; i <= 3; i++)
                session.Log("gameplay", "response", new { number = i, hit = i != 2 });
            session.End();
            Debug.Log(session.DirectoryPath);
        }
    }
}
```

控制台会输出 `Application.persistentDataPath/Sessions` 下的本局目录。安装同级 `psyspec` 仓库的依赖后，在该仓库执行 `python check.py "会话目录"`。预期 11 条事件，含会话首尾和三个层级的起止事件。

## 采集与回放

- 获得同意后，在 Unity 主线程为每局创建一个 [PsySession](Runtime/PsySession.cs)。参与者只填代号。事件载荷和游戏状态使用普通 JSON 对象，先将引擎对象转换成简单数值字段。
- 可按 block → episode → probe 嵌套分段。结束外层会自动关闭活动的内层。最后一条事件写入后调用 `End()`。直接释放对象会将记录标为中断。进程崩溃可能丢失缓冲区末尾数据，初始清单会保留未完成状态。
- 可选的 draft-1 回放需要提供 `initialState`、`stepUsec`、`seed`、`stateSchema` 和 `inputMap`。每步更新后调用 `RecordStep(actions, state)`，即使没有输入也传入空数组。每步写入有序输入和结果状态。单调时钟微秒时间戳反映软件端的记录时刻。
- [PsyReplay.Verify<T>](Runtime/PsyReplay.cs) 读取原始名称的 Unity 会话目录。提供匹配的构建、状态版本、输入映射、初始状态、步长和种子。回调在独立模拟器上执行一步并返回状态，避免写入记录、成绩或控制设备。核验器逐步精确比较序列化的状态值，成功后返回各步输入，失败时抛出异常。
