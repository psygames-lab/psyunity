<h1>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/psygames-lab/.github/main/profile/assets/marks/dark/psyunity.png">
    <img align="absmiddle" src="https://raw.githubusercontent.com/psygames-lab/.github/main/profile/assets/marks/psyunity.png" width="56" height="56" alt="">
  </picture>
  PsyUnity
</h1>

[简体中文](README.zh-CN.md) · [Website](https://psygames-lab.github.io/) · [PsyGames Lab](https://github.com/psygames-lab) · [PsySpec contract](https://github.com/psygames-lab/psyspec#protocol)

**Development scaffold.** You can inspect the target PsySpec versions locally. Event capture, session export and [PsyBridge](https://github.com/psygames-lab/psybridge) connections are still planned.

The C# assembly has been compiled independently. Unity Editor import and Play mode are unverified.

## Try the Unity package

In a scratch project, open Package Manager, choose **Install package from git URL** and paste the URL below. To work on a local checkout, use **Install package from disk** and select [package.json](package.json).

```
https://github.com/psygames-lab/psyunity.git
```

Create `Assets/CheckPsyUnity.cs` in the host project. Attach the script to an active GameObject and enter Play mode.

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

The Console should show `PsySpec 0.2.0 / Bridge 0.1`. If the script belongs to a custom assembly, add a reference to `PsyGamesLab.PsyUnity`.

[Runtime/PsySpecTargets.cs](Runtime/PsySpecTargets.cs) declares the integration targets. The first recording milestone is a local three-response session that passes [PsySpec verification](https://github.com/psygames-lab/psyspec#check-a-session).
