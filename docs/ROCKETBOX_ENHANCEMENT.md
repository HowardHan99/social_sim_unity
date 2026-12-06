# Rocketbox 人物与动作增强

日期：2026-10-27。工程：`D:\SEAN-SOCIAL-REASONING-controlled`，分支 `codex/controlled-stimuli`。

## 本次接入

- 原有 62 个顶层人物 prefab 保留，补建原始库中缺少的 53 个，共 115 个可按名称选择的人物 prefab。
- 接入 24 个官方动画：20 个原地动作、4 个带根位移的步行动作。动作包括等待、观察、交谈、倾听、挥手、手机操作、查看文件、蹲姿和坐姿。
- 固定官方版本 `0943055db6ec570bcef9f2c8b41c9e5467c808f9`，下载字节约 77.9 MiB；每个下载文件保留 Git blob SHA-1、SHA-256、大小与来源路径。
- 保存官方全部 471 个动画 FBX 的目录。不同根运动版本分别计文件，不能宣称有 471 种独立行为；本次实际接入的是其中 24 个。
- 添加人物生成、动画检查及渲染预览菜单；新增 `rocketboxMotion` 配置字段。旧配置不指定该字段时沿用原路径。
- 旧导入器只处理原 Rocketbox 人物目录，不再全局重写其他 FBX 的骨架，也不再强制把 Humanoid 改回 Generic。四个新接入儿童原始 FBX 的导入设置调整为优化 Humanoid；文件内容及 GUID 保留。

## 直接使用

用 Unity **2022.3.40f1** 打开上述工程。

人物仍使用已有的 snake_case 规则。例如：

```json
{
  "appearance": "medical_female_01",
  "personality": "Indifferent",
  "pedMotion": "standing",
  "rocketboxMotion": "static_f_idle_waiting_01"
}
```

这是需要合并到完整 AutoTrial JSON 的字段片段；不能单独当完整 trial 运行。

仓库提供完整配置样例：

- `tools/examples/rocketbox_waiting.json`：新增女性成人 + 原地等待。
- `tools/examples/rocketbox_walking.json`：新增施工人员 + 常速步行。

生成观察刺激的命令示例（PowerShell，在工程根目录）：

```powershell
python tools/run_controlled_trial.py `
  --unity 'C:\Program Files\Unity\Hub\Editor\2022.3.40f1\Editor\Unity.exe' `
  --project 'D:\SEAN-SOCIAL-REASONING-controlled' `
  --config tools/examples/rocketbox_waiting.json `
  --out trial_outputs/rocketbox_waiting_01 `
  --decision-time 6 --history-seconds 5
```

这条采集路径仍需要已有 SEAN 场景和 ROS 就绪条件；本次资产验证不依赖 ROS，也不证明 ROS 控制闭环已经跑通。样例场景坐标继承先前 controlled trial，需要在实际场景内确认；`--out` 必须是新目录。

## 动作如何接入

`RocketboxMotionLibrary` 位于 `Assets/Resources/Rocketbox/MotionLibrary.asset`。每条记录包括 clip、根运动类型、实测 clip 平均速度和所需道具。

- 行走动作只替换原控制器的前进 walk clip，保留原 idle、转弯、反应状态、参数和转换。
- 原地动作只替换原控制器的 idle clip，必须使用 `pedMotion: "standing"`。它仍遵守原状态机，触发其他反应时可能被打断；不是全程强制姿态覆盖器。
- 动作导入时原地动作烘焙根位移，步行动作保留 XZ 根位移。步速缩放器使用 clip 测得的平均地面速度；实际不同体型的滑步、转弯和物理接触仍需场景验收。
- `rocketboxMotion` 当前应用于主行人；额外行人的配置接口仍沿用旧机制，没有自动继承主行人的动作。
- 只支持普通人物 Zone A，拒绝与 `mixamoClip`、`carriedBox` 同时指定，拒绝用于轮椅等 Zone B 容器，防止两套控制器互相覆盖。
- 手机、文件、椅子动作只提供人体动画。必须先布置并检查对应道具，再设置 `rocketboxPropsStaged: true`。该字段是制作人员的确认，不会自动检测道具接触，也不会自动创建道具。
- 动作名的 `f_` / `m_` 是上游命名，Humanoid 重定向允许跨人物使用；不应把动作性别前缀当实验人口标签。

## Unity 菜单和批处理

Unity 菜单：

1. `SEAN > Rocketbox > Build enhancement`：补建缺失 prefab、配置动画、生成动作库与单动作预览控制器。已存在的 prefab 不覆盖。
2. `SEAN > Rocketbox > Validate motion playback`：检查 24 个动作的实际变形网格变化、控制器参数保留和非法配置拒绝。
3. `SEAN > Rocketbox > Render validation gallery`：渲染 12 个人物 × 3 个动作的 36 张预览。单动作预览使用独立控制器，不等于 AutoTrial 场景运行录像。

批处理方法名：

```text
SEAN.AutoTrial.RocketboxEnhancementBuilder.Build
SEAN.AutoTrial.RocketboxEnhancementBuilder.ValidateMotions
SEAN.AutoTrial.RocketboxEnhancementBuilder.ValidateActors
SEAN.AutoTrial.RocketboxEnhancementBuilder.RenderGallery
```

使用 Unity 的 `-batchmode -projectPath <project> -executeMethod <method> -logFile <log>`。方法在批处理下自行退出；渲染画廊不要加 `-nographics`。执行时关闭同一工程的另一个 Editor 实例。

`Assets/Resources/Rocketbox/PreviewControllers` 有每个动作的单状态控制器，可用于孤立观察；AutoTrial 运行时使用保留原状态机的 override，不直接安装这些预览控制器。

## 下载、校验和继续扩充

```powershell
# 已接入文件的离线完整性验证
python tools/rocketbox_assets.py --verify

# 重新下载或校验固定的 24 个 pilot 动画；遇到本地文件被改动时拒绝覆盖
python tools/rocketbox_assets.py --preset pilot

# 可选：下载固定版本的全部 471 个动画 FBX，约 1.36 GiB
python tools/rocketbox_assets.py --preset all

python -B -m unittest discover -s tools -p test_rocketbox_assets.py -q
```

`--preset all` 只扩充原始资产；生成器仍只启用已定义的 24 个 pilot 动作。新增其他动作时需选择模式、循环设置、所需道具并通过检查后再注册，不能把所有静态/XY/XYZ 版本都当可直接行走的动作。

资产来源文件：

- `Assets/ExternalAssets/RocketboxEnhancement/provenance.json`：本次下载文件的完整性记录。
- `Assets/ExternalAssets/RocketboxEnhancement/catalog.json`：全部官方动画目录和本地人体来源。
- `Assets/ExternalAssets/RocketboxEnhancement/existing-source-audit.json`：1,214 个可对应上游路径的既有人物、贴图等文件的哈希比对，全数一致；不包括 Unity meta、自动生成材质和其他第三方特殊人物。
- 同目录 `LICENSE.md`、`README.md`：来自该固定官方版本。

旧目录内的研究许可证作为历史文件保留。当前 MIT 来源对应的具体文件由上述哈希记录说明，不把轮椅、手杖等其他来源的资产混入 Rocketbox 的 MIT 范围。没有覆盖原模型 FBX、贴图或已有 62 个 prefab 的内容。

## 验证证据和范围

验证报告保存在 `docs/rocketbox_validation`；原始日志与画面在本地 `rocketbox_validation` 目录及本次工作附件目录。报告分别记录初次生成数量、最终导入检查、动作播放检查和人物播放检查。

本次结果：Unity 2022.3.40f1 最终批处理导入和 C# 编译成功；115/115 人物通过挥手动作的实际网格变化检查；24/24 动作在 Business_Male_01 上通过实际网格变化检查，同时保留原控制器的 8 个参数并验证冲突配置拒绝；完成 12 人物 × 3 动作的 36 张预览。6 项新增 Python 测试和 29 项受控观察回归测试全部通过。重复生成时新增 prefab 为 0、保留 115 个；原有 62 个 prefab 没有文件内容差异。

验证区分三个层级：有效 Humanoid、采样后网格确实变化、渲染预览。有效 Avatar 本身不足以证明会动，儿童模型问题就是通过后两项发现的。离线渲染会强制更新蒙皮矩阵，避免用未刷新姿态的画面误判。

本次没有迁移全部面部 blendshape、ARKit/HeadBox、动物资产；这些不属于当前 pilot 的主要动作接入目标。没有验证所有 115 × 24 个组合，也没有完成新动作在 ROS 导航、人体接触和固定历史重放下的全组合验收。通用碰撞胶囊也不代表设备的真实占地。

## 研究使用建议

同一 base scene 的对照条件尽量保持同一人物和服装，在不同 base scene 间平衡身份；优先使用普通衣着，只有研究活动需要时加入明显职业制服。先从通过场景验收的 8–12 个人物和少量动作开始，不把模型数量当作实验质量。
