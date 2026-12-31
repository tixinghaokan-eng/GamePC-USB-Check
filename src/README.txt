源代码与复核

主程序为 C# Windows Forms，面向 .NET Framework 4.8，使用当前用户权限。先运行上层的 Build-USB.cmd 生成 EXE。

开发者可在装有 .NET Framework 4.8 开发工具的 Visual Studio 开发者命令提示符中，进入本目录执行下列命令复核源码。编译后的文件保存在当前目录，不覆盖交付的程序。

csc /nologo /target:winexe /optimize+ /platform:anycpu /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.IO.Compression.dll /out:GamePC-USB.exe App.cs Probe.cs Scope.cs Tools.cs
csc /nologo /target:exe /reference:System.IO.Compression.dll /out:Tests.exe Tests.cs Probe.cs Scope.cs Tools.cs
Tests.exe

不传参数时测试使用模拟数据。可追加 Google 官方 Windows 37.0.3 原版 ZIP 的路径作为第一个参数，验证官方 ZIP 校验、解压及缓存。测试不发起 USB 请求。查询范围和隐私说明见上层目录的使用说明。选用重连检测后，日志查询只接受目标应用的十进制主进程号。

公开版更换了目标应用 ID，请使用离线测试和自己的设备复核。\r\n