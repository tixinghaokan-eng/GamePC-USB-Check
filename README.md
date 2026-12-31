# GamePC USB Check + FrameScope

电脑上玩游戏卡顿，先测电脑的帧耗时。手机串流时怀疑解码器选择有问题，再通过 USB 观察手机端的解码资源。这两个工具可以独立使用。

## 电脑端游戏性能诊断

安装带 Tcl/Tk 的 Python 3.12+，打开 `FrameScope` 文件夹，双击 `Start.cmd`，点“演示”体验两轮模拟数据。无需连接手机或安装 Python 第三方包。

### 第一圈卡，第二圈顺

1. 固定分辨率、画质和帧率上限。输入游戏的进程名，例如 `Game.exe`，填写目标 FPS。选择记录 A、录制 30 秒。
2. 想采集帧耗时，请从 [PresentMon 官方发布页](https://github.com/GameTechDev/PresentMon/releases) 下载可信的 Console 版本并在工具里选择对应 EXE。没有它时只能用系统的 nvidia-smi 采集整卡指标。点击“开始录制”后有 5 秒切回游戏。
3. 原地转动视角并经过一段固定路线。切到记录 B，沿同一路线再走一次。尽可能保持动作和录制时长一致。
4. 查看两轮平均 FPS、1% Low、P99、最高帧耗时、连续长帧和固定 50 ms 超时帧。图上显示每段的最高耗时，横轴按帧序归一化。左右对照的是相对进度。
5. 也可直接导入两个已有 CSV。每轮先导入帧 CSV，再导入同一轮的 GPU CSV。导出 JSON 摘要只含数值、指标名称与模拟标记。原始 CSV 可能包含进程名、进程号或时间戳，默认不提交。

第一轮独有的长帧可以作为进一步排查着色器、资源加载或后台任务的线索。仅靠一组曲线无法确定根因。复测时一次只改一个设置，不建议为验证卡顿反复清空着色器。

### 离线命令

```powershell
cd FrameScope
py -3 check.py --demo
py -3 check.py A.csv B.csv --process Game.exe --target 60
py -3 check.py A.csv --gpu gpu.csv --json
py -3 -m unittest -v
```

| 指标 | 算法与限制 |
|---|---|
| 帧间隔 | 优先读取 MsBetweenPresents，也接受单位为毫秒的 FrameTime、FrameTimeMs、FrameTime (ms)。只接受 0.001 至 60000 毫秒 |
| 平均 FPS | 1000 除以平均帧间隔。粒度是应用提交帧，未排除未显示的帧 |
| 1% Low | 取最慢 1% 帧耗时的均值再换算 FPS，不足 100 帧时不显示 |
| P99 | 将有效间隔从小到大排序，取排名向上取整的第 99 百分位 |
| 连续长帧 | 超过目标帧周期两倍和本轮中位数两倍中的较大值。连续超标合并为一次。跨轮另列固定 50 ms 的计数 |
| 位置 | 按有效帧间隔累加。丢失记录、空档和跨流会使位置与实际录屏时间有偏差 |
| GPU | 约每 500 ms 记录一次占用、温度、显存和功耗，按设备编号分组。整卡平均值和峰值不一定由目标游戏产生 |

多进程、多交换链会分组，在符合过滤条件的组中自动选有效帧最多的一组，报告列出其他组的排除行数。若列中没有 Application，则无法按进程过滤。自动选取可能误选高帧率叠加层。输入限 128 MiB、50 万行。导入支持 UTF-8、UTF-16 BOM 和 GB18030，以及逗号、分号或制表符分隔。小数逗号请使用分号分隔。

数据源说明可查阅 [PresentMon 控制台文档](https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md) 和 [NVIDIA SMI 文档](https://docs.nvidia.com/deploy/nvidia-smi/index.html)。不同版本的列名和参数可能变化。系统不提供的值不会填成零。采集需要系统允许访问相应性能事件。无法采集时可直接导入已有的帧记录。

## 安卓 USB 解码检测

使用 Windows 10/11 与 .NET Framework 4.8。双击 `Build-USB.cmd`，先编译并执行离线测试，再生成 `bin\GamePC-USB.exe`。使用官方 Platform-Tools，通过 USB 连接自己已授权的单台手机。详见 [使用说明](使用说明.txt)。

- 常规检测读取目标进程和系统媒体资源。重连检测还会在确认后按目标进程号和时间段查询解码组件创建记录。无须关闭系统安全保护。
- 公开版检测目标是云游直连 3.6 的新包名或原生 Moonlight Android。旧安装包的应用 ID 不同，如需检查旧版，请使用原先配套的检测程序。
- 资源归属只能说明采样时持有哪些资源。未确认不表示软解，检测到硬件资源也不能证明每帧均由它解码。

## 已知不足

本次在非 Windows 环境用合成 CSV 验证了帧率计算、短样本、分组过滤、编码、缺失值、多显卡、图表尖峰和两轮对比。尚未真机验证图形界面、驱动采样、PresentMon 录制或新版 USB 程序编译。没有自动安装驱动、读取游戏内存、修改画质、清理缓存或主动上传数据。录制原始文件会在用户选择的位置保留，请自行按需管理。

## 许可证

本仓库的 USB 检测工具和 FrameScope采用 [GNU 通用公共许可证第 3 版](LICENSE)（`GPL-3.0-only`，仅限第 3 版）。

可以按许可证条款使用、修改和商用。分发修改版时，须保留适用的版权和许可声明，标明修改及日期，并按同一许可证授权。分发可执行程序时，须按许可证第 6 条向接收者提供完整的对应源码或规定的获取途径。

另行获取的 PresentMon、NVIDIA System Management Interface（nvidia-smi）和 Android SDK Platform-Tools 适用各自的许可条款。
