# 从源码构建

使用 Windows、PowerShell 7、.NET 11 SDK 和 Python 3。需要本机已有的 MeitouClient 0.53.0 与 Kenshi 数据。请按实际安装位置调整路径，在仓库根目录运行。

```powershell
python -m pip install numpy
./meitou/build.ps1 -MeitouDir 'D:/Meitou/versions/0.53.0' -GameDir 'D:/Steam/steamapps/common/Kenshi'
```

构建会生成美术资源和 FCS 记录，随后使用本机数据运行离线检查。构建脚本不会启动游戏或覆盖已安装的 MOD。

- `build/Meitou/SkyFortressLab.zip` 是飞艇运行包，解压后的顶层文件夹为 SkyFortressLab。
- `build/Meitou/BuildSandbox.zip` 是可选的单独测试工具，会改变研究和建造规则。请只在测试档启用。
- `meitou/Checks` 包含回归测试，运行时不需要它。
- `mod/FloatingBaseMovementLab` 保留基础模型、材质及 FCS 模板，供构建脚本读取。引擎、游戏文件和旧版插件均未打包。

修改船体和甲板时，请验证标准炮位、球炮下射、机舱和登船路径。离线模拟无法复现实机帧时间、所有第三方建筑或完整的战斗 AI。

项目使用 [MeitouClient](https://github.com/VlcekM/MeitouClient) 的载体接口，开发时参考了 [Cicada](https://github.com/deseven/MeitouMadBeep) 与 [Vehicle Framework](https://github.com/deseven/MeitouVehicleFramework)。
