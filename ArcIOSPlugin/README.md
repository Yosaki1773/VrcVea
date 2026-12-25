# ArcIOSPlugin — Phase 0 最小注入验证方案

面向本地 `original.ipa`（Arcaea iOS 6.0.0，`moe.low.arc.v5`，已脱壳 ARM64）的最小可行注入验证包。

## 验证目标
1. **启动兼容性**：仅追加一条 `LC_LOAD_DYLIB`（`@rpath/ArcPracticePlugin.dylib`），**不改动 `__TEXT` 任何字节**，验证非越狱自签真机能否正常启动且不闪退。
2. **可写 `__DATA` 虚表 Hook**：在运行时校验 `GameScene` 虚表（`init` / `visit` / `~GameScene`）地址匹配后，通过可写 `__DATA,__const` 替换虚表槽位（零 W^X 冲突），验证进歌/退歌事件与实时 `chartTimeMs` 读取。
3. **UIKit 悬浮穿透层**：顶部居中显示可拖动的半透明 `PRACTICE READY` / `PRACTICE MM:SS.d` 探针胶囊，非按钮区域完全穿透不拦截游戏多点触控；点击胶囊弹出诊断详情，并同步写入 `Documents/arc_practice_probe.log`（可在 iOS「文件」App → Arcaea 中直接查看）。

## 使用步骤

### 1. 编译 ARM64 `.dylib`
- **方式 A（推荐，无 Mac）**：推送到 GitHub 后，在 Actions 中手动触发 `Build iOS Practice Probe Dylib`（`.github/workflows/ios-ipa-practice-probe.yml`），下载产物 `ArcPracticePlugin-arm64-dylib` 内的 `ArcPracticePlugin.dylib`。
- **方式 B（本地 Mac）**：
  ```bash
  bash ArcIOSPlugin/build_dylib.sh
  ```

### 2. 在本地（Windows 或 Mac）注入 `original.ipa`
```bash
python ArcIOSPlugin/inject_ipa.py original.ipa ArcPracticePlugin.dylib Arcaea-Practice-Probe.ipa
```
可选参数（若想与原版共存）：
```bash
python ArcIOSPlugin/inject_ipa.py original.ipa ArcPracticePlugin.dylib Arcaea-Practice-Probe.ipa \
  --bundle-id moe.practice.arc \
  --display-name "ArcPractice Probe"
```
若在 macOS 上生成给巨魔（TrollStore）的 ad-hoc 签名包，可追加 `--adhoc-sign`。

### 3. 自签安装与真机验证清单
使用 AltStore / SideStore / Sideloadly / 证书自签安装 `Arcaea-Practice-Probe.ipa`（**纯离线测试，请勿登录正式账号**），依次核对：
1. 启动后顶部出现可拖动的 `PRACTICE READY` 胶囊（不闪退）。
2. 点击胶囊，确认 `Version 6.0.0 Match: YES` 且 `__DATA Vtable Hooks: ACTIVE`。
3. 进入任意免费曲目游玩，确认胶囊实时跳动 `PRACTICE 00:xx.x`，多点触控与判定不受影响。
4. 退出歌曲后确认 `Song Enters / Exits` 计数正确增加。
5. 打开 iOS「文件」App → 我的 iPhone/iPad → Arcaea，确认可看到 `arc_practice_probe.log`。

完成上述 5 项验证后，即可在下一阶段按 `Arcaea-practice-main` 的架构逐步移植倍速、FMOD 音频缓存、3 秒预备、A-B 循环与暂停页练习面板。
