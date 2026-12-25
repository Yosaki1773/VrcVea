# ArcPractice — 原生 iOS 音游谱面练习器

从零构建的独立原生 iOS（Swift 5.9 + SwiftUI + Metal + AVAudioEngine）谱面练习器，完整支持 `.aff` 谱面（含 4K / 6K、负 BPM / 0 BPM 时停 / 极端瞬移、`timinggroup`、`hidegroup`、`camera` 与 `scenecontrol` 状态回放）。

## 目录结构

- `Packages/ChartCore`：AFF 解析器、分段 BPM 积分器、`0.01×` 倍速配置、确定性 `camera/scenecontrol` 状态回放器与时间轴直方图构建器。
- `Packages/AudioSyncEngine`：120Hz 高刷新率单调同步时钟（无逐帧缓冲吸附）、OGG Vorbis 校验与解码协议、高质量离线变速音频缓存（`1.00×` 直通原音，保调/变调可选）、独立打击音效池与播控总控（3 秒绝对预备、A-B 循环、重播、AutoPlay）。
- `Packages/LibraryManager`：UTF-8 + 4 空格缩进 `songlist`/`packlist` 序列化器、歌曲/曲包/分类增删改移与单步撤销、ZIP 谱面校验导入（保留已有歌名与作者）、曲包默认封面生成与上传等比放大居中裁剪、全曲背景/轨道替换与恢复。
- `Packages/TrackRenderer`：Metal 2.5D 轨道与音符着色器（含 `arcahvdistort` / `redline` 效果）及替换模式下的 6K 轨道切片兼容几何。
- `App/`：SwiftUI 主曲库页、独立曲包管理页、背景/轨道替换页、原生时间轴与透明度可调的练习播控界面。
- `Tools/`：Windows 端实测与全链路验证脚本。

## 在 macOS / Xcode 上构建

1. 安装 [XcodeGen](https://github.com/yonaskolb/XcodeGen)：
   ```bash
   brew install xcodegen
   cd ArcPractice
   xcodegen generate
   open ArcPractice.xcodeproj
   ```
2. 运行各核心 SwiftPM 包单元测试：
   ```bash
   swift test --package-path Packages/ChartCore
   swift test --package-path Packages/AudioSyncEngine
   swift test --package-path Packages/LibraryManager
   ```
3. **内置 `.ogg` 音轨解码**：`AudioSyncEngine` 已内置纯 Swift 的 `OggVorbisInspector` 校验器与公有领域 `stb_vorbis` v1.25 C 桥接目标（`CStbVorbis` + `StbVorbisOggDecoder`），并已直接接入 `AppEnvironment.audioCache`，真机无需额外配置即可流式解码并缓存所有 `base.ogg` 谱面音频。

## GitHub Actions 自动化流水线

- **持续集成与模拟器编译**：`.github/workflows/ios-ci.yml`（每次推送/PR 自动运行 Python 校验器、3 套 SwiftPM 单元测试与 iOS Simulator 编译）。
- **无签名真机 `.ipa` 打包**：`.github/workflows/ios-unsigned-ipa.yml`（支持手动触发选择 `Release`/`Debug`，或推送 `v*` 标签自动构建 `arm64` 无签名 `ArcPractice-unsigned.ipa` 及 SHA-256 校验文件，可直接下载后用个人证书签名安装）。

