# 从源码构建

使用 Windows、PowerShell 7、.NET 11 SDK 和 Python 3。需要本机已有的 MeitouClient 0.61.0 与 Kenshi 数据。请按实际安装位置调整路径，在仓库根目录运行。

```powershell
python -m pip install numpy
./meitou/build.ps1 -MeitouDir 'D:/Meitou/versions/0.61.0' -GameDir 'D:/Steam/steamapps/common/Kenshi'
```

构建会生成美术资源和 FCS 记录，随后使用本机数据运行离线检查。构建脚本不会启动游戏或覆盖已安装的 MOD。

- `build/Meitou/SkyFortressLab.zip` 是飞艇运行包，解压后的顶层文件夹为 SkyFortressLab。
- `build/Meitou/BuildSandbox.zip` 是可选的单独测试工具，会改变研究和建造规则。请只在测试档启用。
- `meitou/Checks` 包含回归测试，运行时不需要它。
- `mod/FloatingBaseMovementLab` 保留基础模型、材质及 FCS 模板，供构建脚本读取。引擎、游戏文件和旧版插件均未打包。

修改船体和甲板时，请验证标准炮位、球炮下射、机舱和登船路径。离线模拟无法复现实机帧时间、所有第三方建筑或完整的战斗 AI。

## 可选的规模测试

在运行构建脚本的 PowerShell 会话中设置 `$env:SKYFORTRESS_SCALE='1'`，即可追加 [ScaleChecks](Checks/ScaleChecks.cs) 的九组离线测试。测试完成后用 `Remove-Item Env:SKYFORTRESS_SCALE` 恢复默认。每组包含 50、100 或 200 名已登船船员，以及 200、500 或 1000 个建筑对象，含船体。测试密集布置小麦田和供水终端，在移动中核对人员、名字、建筑和机器的位置。

日志中 `SCALE` 的 `us` 为预热后五批每次调用平均微秒数的中位数，`bytes` 为对应的线程分配量中位数。`tick` 测单线程模拟步，`draw` 测人物及标签定位，`stable` 和 `turn` 分别单测船体静止和移动转弯时的建筑更新。四项不能相加。对比版本时应使用同一测试程序和游戏数据，交替运行多轮。场景不包括完整 AI、城镇、战斗和 GPU，不能据此推算帧率。

项目使用 [MeitouClient](https://github.com/VlcekM/MeitouClient) 的载体接口，开发时参考了 [Cicada](https://github.com/deseven/MeitouMadBeep) 与 [Vehicle Framework](https://github.com/deseven/MeitouVehicleFramework)。
