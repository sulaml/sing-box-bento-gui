# SingBox Bento GUI

一款现代、轻量、**零外部依赖**的 Windows `sing-box` 图形前端（WPF / `.NET Framework 4.8`），采用悬浮胶囊顶栏 + 非对称 Bento 仪表盘设计，使用 Windows 系统自带 `csc.exe` 即可一键编译为单文件 `SingBoxGUI.exe`。

**通用设计**：不绑定任何特定服务商或协议——无论你使用的是**任意自建 VPS**（单协议或多协议）还是**机场多节点订阅**，均可即插即用；分流策略既可**保留你原有的 `config.json`**，也可按需选用本仓库附带的**通用精选分流模板**。

---

## 核心特性

- **现代 Bento 仪表盘**：圆形状态核心开关、实时链路拓扑、点击复制公网出口 IP、上下行平滑波形图、活动连接与分流占比可视化。
- **双模式 8 套皮肤库 + 4 档矢量字号**：
  - 4 套浅色皮肤：`纯净牛奶白`（默认）、`柔雾暖珠白`、`微暖晨杏白`、`清透云母白`
  - 4 套深色皮肤：`曜夜深炭`（默认）、`深海午夜蓝`、`暖炭黑咖`、`暗黑霓虹紫`
  - 主界面右上角按钮在「已选浅色 ↔ 已选深色」间一键切换；`标准 / 舒适 / 大字 / 特大` 四档矢量字号实时生效。
- **通用多协议与多分组适配**：
  - 自动读取 `sing-box` Clash API 中的所有 `Selector` 分组与节点，支持 `VLESS/REALITY`、`Hysteria2`、`Trojan`、`Shadowsocks`、`VMess`、`TUIC`、`AnyTLS`、`WireGuard`、`URLTest` 等常见协议。
  - 多分组时自动开启「联动切线」开关，单分组时自动简化显示。
- **全链路只读健康体检**：一键检测国内直连、本机主代理端口、可选独立隔离端口与当前节点延迟（自动从 `config.json` 读取端口，未配置隔离口自动跳过）。
- **连接管理 / 分流可视化 / 日志终端**：
  - 连接页支持分类筛选、多维排序、右键复制目标或一键添加域名/进程分流规则。
  - 分流页支持查询任意域名/IP/进程命中路径，并在界面直接增删改自定义规则（自动备份 `config.json`）。
  - 日志页支持级别过滤、关键字搜索、暂停滚动、清屏、双击复制。
- **可选 VPS 套餐流量页（KiwiVM API）**：若使用支持 KiwiVM API 的 VPS，放入 `tools/.kiwivm-cred.json` 后自动显示本月套餐进度、重置倒计时与近 7 天用量柱状图；其他 VPS 或机场用户直接忽略即可，零报错。
- **零依赖编译**：无需 Visual Studio、无需 .NET SDK、无需 Python，Windows 10/11 直接运行 `gui-src\build.ps1` 即可编译。

---

## 目录结构

```text
├── gui-src/
│   ├── MainWindow.xaml              # WPF 界面定义
│   ├── Program.cs                   # C# 5 核心逻辑（单文件编译）
│   ├── build.ps1                    # 一键编译脚本（调用系统自带 csc.exe）
│   └── make-icon.ps1                # 从 icons/app.png 重新生成多尺寸 .ico
├── icons/
│   ├── app.png / app-off.png        # 釉瓷罗盘应用图标（运行 / 未运行灰标）
│   └── app.ico / app-off.ico        # 多尺寸 Windows 图标（16~256px）
├── config.example.json              # 可选：通用精选分流配置模板（23 条规则 + 26 规则集，完全脱敏）
├── gui-profile.example.json         # 可选：自定义窗口标题、主卡片名称、位置标签、端口显示
├── tools/.kiwivm-cred.example.json  # 可选：KiwiVM API 流量查询凭据模板
├── 使用说明.md                       # 本地中文使用指南（GUI 内可直接打开）
└── 给朋友的AI.txt                    # AI 辅助配置交接说明（适配任意 VPS / 机场）
```

---

## 快速开始

### 1. 编译单文件 EXE（或直接使用发行包内已编译好的 `SingBoxGUI.exe`）

```powershell
powershell -ExecutionPolicy Bypass -File .\gui-src\build.ps1
```

编译成功后会在根目录生成 `SingBoxGUI.exe`，将其与 `icons/` 文件夹放到你的 `sing-box.exe` 同目录下。

### 2. 配置方式（二选一）

#### 模式 A：保留你原有的 `config.json`（推荐已有配置/机场用户）
无需改动你现有的节点和分流策略，只需确认你的 `config.json` 中已启用 `experimental.clash_api`：

```json
"experimental": {
  "clash_api": {
    "external_controller": "127.0.0.1:9090",
    "secret": ""
  }
}
```
> 若你设置了 `secret`，GUI 会自动从 `config.json` 或同目录 `.clash-secret` 读取。

#### 模式 B：使用附带的精选通用分流模板（`config.example.json`）
将 `config.example.json` 复制为 `config.json`，把 `outbounds` 中的占位符替换为你自己的 VPS 节点或机场节点：
- 已内置 **TUN + IPv6 拦截防绕行**、国内/海外 DNS 分流、内网/CGNAT/SSDP 直连、国内直连修正、广告拦截、Apple/Microsoft/Steam 国内 CDN 直连、Spotify 媒体优化、QUIC UDP 443 回落与可选独立隔离端口（`10801`）。
- 仅使用单节点或机场多节点时，可自由增删 `outbounds` 中的节点，并同步更新 `selector` 分组里的 `outbounds` 列表；不需要独立隔离通道时，删除 `claude-in` 入站和相关规则即可。

### 3. 可选个性化：`gui-profile.json`

复制 `gui-profile.example.json` 为 `gui-profile.json` 放到客户端同目录，即可自定义界面展示文案，例如：

```json
{
  "appTitle": "sing-box",
  "heroTitle": "我的东京 VPS",
  "heroSubtitle": "智能分流运行中 · 稳定低延迟",
  "vpsLocation": "东京"
}
```
不创建此文件时，GUI 会自动检测 `config.json` 中的监听端口，并使用简洁的默认通用文案。

### 4. 可选流量查询（仅支持 KiwiVM API 的 VPS）

复制 `tools/.kiwivm-cred.example.json` 为 `tools/.kiwivm-cred.json`，填入你自己的 `veid` 与 `api_key`。该文件已被 `.gitignore` 忽略，请勿上传至公开仓库。

---

## 快捷操作

- `Ctrl + 1 ~ 6`：快速切换 6 个主页面
- `Ctrl + F`：聚焦当前页搜索框
- `F5` / `Esc`：刷新当前页 / 清空筛选条件
- 连接页**右键任意连接**：快速复制目标、断开连接、一键添加域名或进程分流规则

## 安全与免责声明

- 本项目仅提供 `sing-box` 的本地可视化前端与通用配置模板，**不包含任何代理节点、订阅链接或个人凭据**。
- 请务必将 `config.json`、`.clash-secret`、`tools/.kiwivm-cred.json` 等包含个人密钥的文件保存在本地，切勿提交到公开仓库。
