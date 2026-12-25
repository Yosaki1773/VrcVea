# ArcPractice Unity 6 迁移与开发交接文档

> 本文档整理了前期需求确认、算法验证、实机踩坑经验及已定位的全部本地资源与开源底座，供新对话直接加载并启动 **Unity 6000.0 LTS** 版本开发（无需重复调研）。

---

## 1. 项目定位与目标环境

- **项目性质**：从零开发的独立音游谱面练习器（不修改、不 Hook 任何闭源商业客户端），面向自制/本地 `.aff` 谱面与音频练习。
- **目标设备**：iPadOS 16+ / iOS 16+（支持 4:3 iPad 与 19.5:9 iPhone，支持 120Hz ProMotion，兼容 TrollStore 无签名安装及高版本 iPadOS 自签安装）。
- **开发环境**：
  - 本地 Windows 机器已安装 `dotnet`（.NET SDK），计划安装 **Unity 6000.0 LTS**（国际版）+ **`iOS Build Support`** 模块。
  - **核心研发闭环**：在 Windows 本地 Unity Editor 按 Play **所见即所得实时调校 3D 画面、特效与练习界面** → 满意后本地一键导出 iOS `Xcode Project` → 推送至 GitHub，由免费 `macos-latest` Actions 自动编译校验 `Info.plist` 并输出无签名 `arm64` `.ipa`。
- **新工程目录**：`D:\servers\github\Practice\ArcPracticeUnity`（保留旧原生 Swift 工程 `D:\servers\github\Practice\ArcPractice` 作为 C/C++ 插件源码与测试对照备份）。
- **Git 远程仓库**：`https://github.com/Yosaki1773/VrcVea.git`（分支 `main`）。

---

## 2. 完整 10 项核心功能需求

1. **倍速、音高与流速控制**：播放倍速以 **`0.01×`** 步进调节（整数百分率 `rateCenti`，如 `25...200` 对应 `0.25× ~ 2.00×`）；可选择倍速是否改变音高（保原调 / 变调）、谱面流速是否跟随倍速；提供独立谱面流速调节（`1.0 ~ 6.5`）。
2. **高刷新率平滑同步（60/120Hz）**：预备完成与暂停恢复后不逐帧吸附音频缓冲位置，减少重复音频接口调用；采用单调时钟自由运行 + 动态门限 `max(120, 250 × rate)` + `24 × rate` 死区 + **8% 斜率平滑追赶**（零重复帧、零时间倒退）；设备延迟严格按**原速基准换算** `round((用户原速设置 + 硬件延迟) × 倍率)`，且不覆盖原速设置值，`AFF AudioOffset` 不随倍率缩放。
3. **高质量变速音频缓存与原音直通**：`1.00×` 直接播放原音乐（`.ogg` 仅无 DSP 损耗解码）；非 `1.00×` 使用 **MIT `Signalsmith Stretch 1.3.2`** 双精度频谱保调拉伸（`<0.50×` 采用 `rate×2 → 0.50×` 两级级联防相位发散）或 64 阶 Blackman 窗 Sinc 抗混叠变调重采样，输出 32-bit Float PCM 磁盘 LRU 缓存。
4. **练习核心播控**：自动播放（AutoPlay）、A-B 片段循环、一键重播，以及**绝对现实墙钟 3.000 秒**的片段预备阶段（对应虚拟谱面起点 `segmentStartMs - 3000.0 * playbackRate`）。
5. **原生谱面可视化时间轴**：叠加 1,536 桶真实音频峰值波形（按 `AudioOffset` 对齐）与音符密度/BPM/6K 区间；顶部 28% 区域直接拖动金色 `A` / 紫粉 `B` 边界手柄（最小间隔 `1000ms`），下半区拖动定位游标；**拖动时冻结判定与音效**，并从 $0 \to t$ 确定性恢复起点之前的 `camera` / `scenecontrol` 状态。
6. **透明度调节**：练习控制面板透明度与入口悬浮按钮透明度分别可调（含安全下限与长按兜底防误藏），持久化保存。
7. **ZIP / 整包文件夹导入**：支持单曲/整包 `.zip`、整包文件夹（如 `- Rotaeno/`）及共享目录 `Inbox/` 扫描；防路径穿越，校验 `.aff` 语法、音频（含 `base.ogg` Vorbis 头）、曲绘与背景名；重复导入已有曲目时**保留既有歌名与作者信息**；无 `songlist` 导入时按曲目 ID/后缀自动匹配内置 232 张背景（如 `rotaeno_vulcanus → vulcanus.jpg`）。
8. **歌曲 / 曲包 / 分类管理与单步撤销**：支持新建、跨曲包移动、软删除与**最近一次修改单步原子撤销**；`songlist` / `packlist` 严格输出 **UTF-8（无 BOM）+ 4 空格缩进 + 不转义 `/`**，无损透传未知扩展字段。
9. **独立曲包管理页与竖版封面**：按 **`403 × 717`** 竖版卡片规格生成默认封面；上传自定义图片经 EXIF 方向校正后执行 Aspect-Fill 等比放大/缩小 + 居中裁剪，并实时刷新封面缓存。
10. **全曲背景 / 轨道替换恢复与 6K 兼容**：全局替换背景/轨道并支持一键恢复；自定义 4K 轨道贴图在触发 `enwidenlanes` 或 `lane 0 / 5` 时自动采样单轨 UV 切片（`[0, 0.25]` 与 `[0.75, 1.0]`）平滑展开左右扩展轨，且同步切换 6K 判定线延伸段配色。

---

## 3. 本机可直接复用的关键路径与资源清单

### 3.1 开源 Unity 渲染几何底座（核心复用）
- **`D:\servers\github\Affdata.Core`**（Unity UPM 本地包，`package.json` 声明 `"name": "net.affdata.core"`, `"unity": "6000.0"`）
  - 在 `ArcPracticeUnity/Packages/manifest.json` 中直接添加：`"net.affdata.core": "file:../../Affdata.Core"`
  - 已包含经实战验证的 1/100 原版尺度核心：
    - `ArcCoordinates`：`LaneWidth = 4.25f`，`ArcY0 = 1.0f`，`ArcY1 = 5.5f`
    - `ArcColors`：蓝/红/绿/灰精确 `NormalHigh` / `NormalLow` 双色板 + `GoldTrace`
    - `ArcRenderOrder`：按端点高度与颜色独立排序左右子网格（Submesh 1 & 2），根治蛇穿模
    - `ArcSampling`：`FillProgress`（`<1s` 每秒 14 段 / `>=1s` 每秒 7 段）
    - `NoteMeshDefinitions` & `NoteMeshDefinitions.Sfx.cs`：全套网格工厂（`CreateArcSegment`、`CreateArcHead`、`CreateArcShadow`、`CreateArcCap`、`CreateArcTap`、`CreateSfxArcTap` 108+12 三角形双子网格、`CreateGroundNote` + `TapLength` 动态长度、`CreateArcTapShadow`、`CreateConnectionLine`、`CreateHeightIndicator` + `HeightIndicatorClipState` / `HeightIndicatorStyle`）
    - `BeatLineGenerator`：完整游戏拍线生成规则

### 3.2 已有 C/C++ 原生音频引擎与验证资产（可直接复用）
- **`D:\servers\github\Practice\ArcPractice\Packages\AudioSyncEngine\Sources\CStbVorbis\`**：公有领域 `stb_vorbis.c` v1.25 + 4 函数无宏污染 C 桥接（`arc_stb_vorbis_bridge.h/c`），可直接迁入 Unity `Assets/Plugins/`。
- **`D:\servers\github\Practice\ArcPractice\Packages\AudioSyncEngine\Sources\CSignalsmithDSP\`**：MIT 许可 `signalsmith-stretch.h` + 完整 `signalsmith-linear/*.h`（`approx.h` / `fft.h` / `linear.h` / `stft.h`）+ `<0.50×` 两级级联与 64 阶 Sinc 重采样 C++17 封装（`arc_signalsmith_dsp.h/cpp`）。
- **`D:\servers\github\Arcaea-practice-main\`**：MIT 算法设计文档参考（`AUDIO_QUALITY.md`、`AUDIO_ORIGIN_FIX.md`、`FRAME_PACING.md`、`OFFSET_BASELINE.md`、`playback_sync.h`、`PracticeTimeline.java`、`PackCovers.java`）。
- **本地全量原版视觉/音频素材**：`D:\servers\arcaea\assets\Documents\`
  - 整理脚本：`D:\servers\github\Practice\ArcPractice\Tools\stage_local_assets.py`（已验证可提取 **317 个文件**，含全部 232 张 `img/bg/**`、20 张 `img/track*.png`、音符/蛇/天键/粒子/双门/回忆条/结算评级/音效与字体，打包结果在 `D:\servers\github\Practice\ArcPractice\build\ArcPractice-SkinPack.zip`）。

### 3.3 真实测试谱面与对比录屏
- **`D:\servers\github\Practice\arcahv.aff`**：`AudioOffset:-1256`，194 条 timing（44 条负 BPM + `57300`/`195584` 瞬移），`arcahvdistort`/`arcahvdebris`/`redline`。
- **`D:\servers\github\Practice\testify.aff`**：6K（`0~5` 轨、`enwidenlanes`/`enwidencamera`）、`color=3`、7 处非单调 Tap。
- **`D:\servers\github\Practice\- Absolute Nihil\`**（5 曲 17 份 `.aff` + 5 份 `base.ogg`）：重点回归 `nihil_alterego/4.aff`（11 个 timinggroup、2 个 `noinput`、28 条 `hidegroup` 含开场 `t=0` 提前隐藏、TG#9 正负交替震动 BPM）。
- **`D:\servers\github\Practice\- Rotaeno\`**（5 曲 18 份 `.aff` + 5 份 `base.ogg`）：重点回归 `rotaeno_vulcanus/2.aff`（`9999999` 瞬移 BPM + `0.00` 时停 + `color=2` 绿蛇）与 `rotaeno_mvurbd/2.aff`（分组显隐互换）。
- **原版目标参考录屏**：`D:\servers\github\Practice\vulcanus.mp4`（960×720 4:3 AutoPlay 全程，包含 `00:00–00:04` 开场双门、`01:25–02:55` 蛇/长条/双押/光效、`02:56–03:04` `PURE MEMORY` 横幅 + 双门切屏 + 结算页）。
- **既有跨平台验证脚本**：`ArcPractice/Tools/` 下的 `verify_aff_core.py`、`verify_audio_sync.py`、`verify_pack_batch_import.py`、`verify_full_project.py`。

---

## 4. 前期真机实测总结的关键避坑清单（Unity 版必须全部规避）

对照原版录屏 `vulcanus.mp4` 与首版 iPad 实机录屏，以下细节已全部实证确认：

1. **3D 蛇体渲染规则**
   - 严禁让蛇体越过判定面 `z = 0` 冲向相机；活跃/过线蛇段必须在 `z = 0` 严格截断。
   - 严禁把 `arc_cap.png` 画成巨大深色实心菱形；使用 `Affdata.Core` 的 `CreateArcHead()` 棱锥端帽 + `ArcColors.NormalHigh/NormalLow` 高亮半透明着色 + `ArcRenderOrder` 排序。
   - 远端轨道与音符需要平滑距离雾化淡入，避免地平线生硬截断。
2. **音效与打击特效还原**
   - **Hold 与 Arc 的连续判定 Tick 在原版中是完全静音的**（绝不能触发点击音）；仅地面 Tap 播放 `tap.wav`，天空 ArcTap 播放 `arc.wav` 或谱面自定义 `fx` `.wav`。
   - 每次非 Tick 命中需同步触发三层 `ease-out` 曲线特效：① `img/touch_effect.png`（4×4 14 帧扩散圆环，标准 Alpha）、② `particle/note_light/conflict/colorless.png`（4×4 16 帧晶体碎裂，Additive）、③ `particle/particle_arc.png`（X 型星芒 + 地面命中时判定线横闪，Additive）。
   - 按住蛇头与长条接触点需按 `particle/particle_arc.plist` 渲染 5 粒子**由大向内收缩并高速旋转**的 Additive 漩涡星芒，并在判定线位置绘制彩色倒三角光标。
   - 浮空判定字标（`hit_pure/far/lost.png`）保持精致比例，上方支持可开关的 `EARLY`（天蓝）/ `LATE`（珊瑚红）提示。
3. **HUD、过场与字体坑**
   - `img/air_input.png` 需贯穿屏幕 100% 宽度且用**标准 Alpha**（避免 Additive 在亮白轨道上泛白不可见），右侧配 `img/skylabel.png`。
   - **字体真实 PostScript 名**：`Exo-SemiBold.ttf` 内部 PostScript 名为 **`Exo-DemiBold`**；曲名/中文界面必须搭配 `NotoSansCJKsc` 回退字体，避免出现 `[?]` 豆腐块乱码。
   - **练习控制台交互**：进入游玩时**默认收起**，绝不能遮挡判定线；展开时使用高对比白字深色玻璃风格，内含实时流速调节；曲终横幅与结算页弹出时自动隐藏练习面板。
   - 左上角回忆条使用真实 `img/hp_bar_overflow.png` / `hp_bar_overflow_clear.png` + `hp_bar_course_grid.png` + `hp_bar_grade.png` 底部遮罩实现；不要把 `1708×225` 的 `bgshape-pause.png` 硬挤进正方形暂停键。
   - 开场（`song_confirm.wav` + `shutter_close.wav` → `shutter_l/r.png` + `songload_shadow.png` 展示曲绘/制作名单/曲名与可选变速缓存进度 → `shutter_open.wav`）与结算切屏（纯双门闭合→切结算页→开门 + `grade_appear.wav`）完整串联，开门后自动开播。
4. **iPadOS 16+ / TrollStore 打包与文件导入坑**
   - **必须锁定编译后 `Info.plist`**（Unity `IPostprocessBuildWithReport` + GitHub Actions `PlistBuddy` 强校验）：确保 `UIFileSharingEnabled`、`LSSupportsOpeningDocumentsInPlace`、`UISupportsDocumentBrowser`、`UIRequiresFullScreen`、`UIStatusBarHidden`、`CADisableMinimumFrameDurationOnPhone` 全部为 `true`，锁定横屏。
   - 首次启动在 `Application.persistentDataPath`（即 iOS `Documents/`）顶层自动创建 `Inbox/`、`SkinAssets/` 和可见文件 `使用说明.txt`，确保 iPadOS「文件」App 立即索引并显示 `我的 iPad / ArcPractice`，并在界面提供沙盒路径复制（供 Filza 直达）。
   - iOS 文件导入（原生 `.mm` 桥接 `UIDocumentPickerViewController`）必须把 **ZIP 选择器（`[.zip, .archive]`, `asCopy: true`）** 与 **文件夹选择器（`[.folder]`）** 严格拆分为两个独立入口，绝不可混用 `[.zip, .folder]`，并在后台异步解压配加载进度提示。

---

## 5. Unity 6 工程模块拆分与 5 阶段开发计划

### 目录结构（`D:\servers\github\Practice\ArcPracticeUnity`）
- `Packages/manifest.json`：引用 URP、TextMeshPro 及 `"net.affdata.core": "file:../../Affdata.Core"`。
- `Assets/Scripts/Chart/`：`AFFParser`、`ChartModels`、`TimingIntegrator`、`ChartStateReplayer`、`JudgmentEngine`。
- `Assets/Scripts/Audio/`：`NativeAudioBridge`、`SpeedAudioCache`、`AudioWaveformExtractor`、`HighRefreshClock`、`PracticeTransport`。
- `Assets/Plugins/iOS/` & `Assets/Plugins/x86_64/`：`CStbVorbis` + `CSignalsmithDSP` 原生音频插件。
- `Assets/Scripts/Gameplay3D/`：1/100 尺度相机、4K/6K 轨道与 6K 替换切片、基于 `Affdata.Core` 的蛇/天键/地面键/连线/高度线渲染器、URP Shader 与 ParticleSystem VFX。
- `Assets/Scripts/Library/`：`SonglistModels`（4 空格 UTF-8）、`LibraryRepository`（单步撤销）、`BatchPackImporter`、`PackCoverManager`（`403×717`）、`ThemeOverrideManager`、`AssetSkinManager`、`iOSDocumentPicker.mm`。
- `Assets/Scripts/UI/`：原版三区 HUD、可折叠高对比练习面板 + 1,536 点波形 A/B 时间轴、咬合双门过场、结算出屏与成绩页、选曲与曲包管理页。
- `Assets/Editor/`：一键场景/材质/Prefab 自动生成脚本 + `iOSPostBuildProcessor`（自动写入并锁定 `Info.plist`）。

### 5 阶段里程碑
1. **阶段 1 — 工程骨架与纯 C# 核心验证**：搭建 `ArcPracticeUnity`（接入 `Affdata.Core`）与 `Chart` / `Library` 核心 C#，用 `dotnet` 跑通全部 37 份真实 `.aff` 与 `songlist` 单元测试。
2. **阶段 2 — 3D 游玩画面与原版 1:1 视觉验收（核心里程碑）**：接入 `Affdata.Core` 网格/排序/色板、URP Shader、317 份本地素材、粒子 VFX、双门过场与原版 HUD；**在 Windows Unity Editor 按 Play 跑 `Vulcānus` 对照 `vulcanus.mp4` 现场调优至满意**。
3. **阶段 3 — 高音质变速缓存与高刷同步**：打通 `Signalsmith Stretch + stb_vorbis` 双端插件、`0.01×` 缓存、1.00× 直通、3 秒绝对预备、A-B 循环、1,536 点波形时间轴与 8% 平滑同步。
4. **阶段 4 — 曲库、曲包封面、主题替换与原生导入**：补齐主选曲页、`403×717` 曲包管理页、全曲背景/轨道替换与 6K 兼容、iOS 分离式 ZIP/Folder 选择器及 `Inbox` 扫描。
5. **阶段 5 — iOS 导出与 GitHub Actions 无签名 IPA 打包**：在 Windows Unity Editor 导出 Xcode 工程，配合 GitHub Actions `macos-latest` 自动校验 `Info.plist` 并产出 iPadOS 16+ 无签名 `.ipa`。

---

## 6. 新对话快速启动提示词（可直接复制）

> 请先阅读 `D:\servers\github\Practice\UNITY_MIGRATION_HANDOFF.md`，我已（或正在）安装 Unity 6000.0 LTS（含 iOS Build Support）。请按照文档中的架构与避坑清单，从阶段 1 开始在 `D:\servers\github\Practice\ArcPracticeUnity` 搭建基于 `Affdata.Core` 的 Unity 6 谱面练习器工程。
