<h1>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/psygames-lab/.github/main/profile/assets/marks/dark/psyunity.png">
    <img align="absmiddle" src="https://raw.githubusercontent.com/psygames-lab/.github/main/profile/assets/marks/psyunity.png" width="56" height="56" alt="">
  </picture>
  PsyUnity
</h1>

[English](README.md) · [官网](https://psygames-lab.github.io/) · [PsyGames Lab](https://github.com/psygames-lab/.github/blob/main/profile/README.zh-CN.md) · [契约速查](https://github.com/psygames-lab/psyspec/blob/main/README.zh-CN.md#契约速查)

**Unity 行为采集包 0.2.0。** 写入 PsySpec 0.2.0 会话文件，核验固定步长回放。Windows 独立播放器可通过 [PsyBridge](https://github.com/psygames-lab/psybridge) 协议 0.1 单独或同时启用 Mock 模拟打标和 OBS 录像。当前版本未启用真实设备打标。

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

## 在 Windows 上接入 PsyBridge

录像需使用独立播放器。开启 OBS WebSocket，静音全局桌面音频和麦克风，退出工作室模式，停止其他输出。保持游戏窗口可见且标题唯一。临时场景采集该窗口与应用音频，拒绝录制编辑器。可参考 [Pearl Drift 的完整实现和事件表](https://github.com/psygames-lab/unitygames/tree/main/games/pacman-unity)。

1. 分别获得行为记录与录像同意。创建会话时可传入 `catalogId` 和 `catalogVersion`。需要模拟标记或录像时，紧接着调用 `session.OpenBridge(mock, recordVideo, fallbackExecutable)`。SDK 从当前用户的私有文件发现 Desktop。没有桌面端或旧版缺少 Unity 录像支持时，使用传入的可信命令行版 `PsyBridge.exe` 绝对路径。保留同目录依赖。私有子进程使用本机回环、临时端口和管道凭证。
2. 在主线程 Update 中持续调用 `session.PollBridge()`，暂停和结算时也要轮询。等到 `BridgeState.Ready` 再开始区块。例如 `session.Log("gameplay", "round_start", markerCode: 10)` 会在 Mock 模式下请求标记。代码 0 跳过标记。仅录像使用驱动 `none`。
3. 调用一次 `session.CloseBridge()`，它会结束当前区块。轮询到 `BridgeState.Closed` 后调用 `session.End()`。SDK 在首尾记录 241、242 同步事件，录像结束前预留 650 毫秒，画面提示由游戏绘制。首尾及期间每五秒交换时钟读数。
4. 打开、记录、轮询、关闭均需捕获异常。失败或退出时释放会话，提前结束会留下未完成记录。重试请开新会话，避免重发标记。

会话目录包含 `clock_pairs.jsonl`、`bridge.json`、`markers.jsonl` 及 Mock 的 `marker_requests.jsonl`。录像文件名为 `<session_id>_gameplay.*`，见 OBS 回执。使用事件表时，在 PsySpec 目录运行 `python check.py "会话目录" --rules "marker_config.json 的路径"`。另行检查画面和声音。时钟和 Mock 回执仅反映软件观测结果。
