# LinguaLite · 轻量级大模型翻译

一个只做一件事的 Windows 桌面翻译工具：把文本（或截图里的文字）交给任意 **OpenAI 兼容**的大模型 API 翻译。

纯 WPF 原生界面，**没有浏览器内核**，不打包 .NET 运行时——程序本体约 520 KB，空闲时私有内存约 95 MB
（Electron 类工具的常见量级是 400 MB 起）。

```
翻译 → Ctrl+Enter → 译文（流式逐字出）
```

## 特性

- **多服务商 / 多模型**：只要求 OpenAI 兼容接口（Base URL + API Key），`GET /models` 自动拉模型列表；服务与模型随时切换。
- **区域截图翻译**：点「截图翻译」或 `Ctrl+Shift+S`，在屏幕上拖一个框，截到的区域立刻送翻译（多模态 / OCR / 原图排版共用同一条图片链路）；右键托盘图标也能触发。
- **Markdown 预览**：右栏译文右上角一个 M↓ 按钮，把译文按 Markdown 渲染成标题 / 列表 / 表格 / 代码块；纯 WPF 实现、零依赖，点一下随时切回原文。
- **按原图排版**：图片翻译不再只回一段文字——系统 OCR 出文字框、一次批量翻译、擦掉原文、把译文按原框字号写回原位，
  截图 / 文档 / 网页都能保持版式。装上可选外挂（MI-GAN，独立进程、不装就零开销）后，照片背景也能补干净。
- **102 种语言**：语言表与腾讯混元 Hy-MT3 对齐。常用 22 种直接列在「译为」里，其余 80 种收在「其他语言」分组，
  默认折叠不占地方，但**能选、能搜、能识别、能翻译**；源语言自动判断覆盖全部 102 种的书写系统（纯本地判定，不额外发请求）。
- **推理开关**：翻译不需要"先想一大段"。可以把推理关掉或调档（关闭 / 最低 / 低 / 中 / 高），
  程序按服务商自动挑写法（`reasoning_effort` / `thinking.type` / `reasoning.enabled` / `enable_thinking`），
  服务端不认某个字段会自动降一级重试，**永远不会因为推理参数把翻译搞挂**。
- **图片翻译**：`Ctrl+V` 贴截图或拖图片进来。多模态模型直接把图发给模型；纯文本模型自动转 Windows 自带 OCR，
  识别结果填进左栏还能改。
- **模型状态灯**：每次真实请求结束后统计首字延迟、流式停顿、失败原因，用一颗小圆点显示绿/黄/红，
  **不额外发任何请求**（不额外烧 token）。
- **7 套主题色**：森林绿 / 海水蓝 / 藤蔓紫 / 青碧 / 蜜橙 / 玫瑰 / 石墨，点一下立刻生效。
- **窗口边界**：系统投影（DWM）+ 1px 描边，白底窗口叠在别的白底软件上也能看清边界。
- **便携**：配置、历史都在 exe 同目录；唯一会写注册表的地方是主界面可选的「开机自启」开关。
- **托盘常驻**：点 × 收进托盘，空闲时主动裁工作集；`--tray` 参数支持登录后台启动。

完整功能说明、快捷键、配置字段、状态灯阈值、图片能力判定、推理档位写法表，都在
**[LinguaLite/README.md](LinguaLite/README.md)**。

## 目录

| 目录 | 内容 |
| --- | --- |
| [`LinguaLite/`](LinguaLite/) | 应用源码（C# / .NET 8 / WPF，零第三方 NuGet 依赖）+ 完整文档 |
| [`性能测试/`](性能测试/) | 运行时内存 / CPU 基线测试：本地 mock 服务、采样脚本、原始 CSV 与[测试报告](性能测试/报告.md) |

`LinguaLite/` 主要文件：

```
Program.cs              入口（未处理异常写 error.log）
LinguaLite.csproj       net8.0-windows / UseWPF / 无第三方包
Core/LlmClient.cs       OpenAI 兼容 /chat/completions（文本 + 多模态 + 额外字段合并）与 /models
Core/Reasoning.cs       推理档位 → 各家服务商的请求字段写法（自动识别 + 降级候选）
Core/Config.cs          配置模型 + 原子写盘
Core/SystemOcr.cs       Windows 自带 OCR（不联网、不装东西）
Core/ModelCapabilities  模型能不能看图：手动覆盖 > 服务端探测 > 模型名启发式
Core/ModelHealth.cs     首字延迟 / 流式停顿 / 失败 → 绿黄红
Ui/MainWindow.cs        主窗口（纯代码，不用 XAML）
Ui/Panels.cs            翻译设置 / 历史 / 模型选择 / 模型状态
Ui/Theme.cs             7 套主题色（可热切换）+ 中性色
Ui/Widgets.cs           自绘按钮、开关、分段控件、图标、状态灯
```

## 运行要求

- Windows 10 / 11（64 位）
- [.NET Desktop Runtime 8.x](https://dotnet.microsoft.com/download/dotnet/8.0)（项目设了 `RollForward=LatestMajor`，装更高版本也能跑）

## 编译

```powershell
cd LinguaLite

# 调试运行
dotnet run

# 打包到 dist\LinguaLite（框架依赖，产物只有几百 KB）
powershell -ExecutionPolicy Bypass -File build.ps1

# 顺便重建桌面快捷方式
powershell -ExecutionPolicy Bypass -File build.ps1 -Shortcut
```

产物在 `LinguaLite/dist/LinguaLite/`：`LinguaLite.exe` + `LinguaLite.dll` + 两个 json 描述文件，拷到任何位置都能跑。

## 首次使用

1. 双击 `LinguaLite.exe`（首次运行会在 exe 同目录生成 `config.json` 并自动弹出「翻译设置」）。
2. 填 **服务名称**（随意）、**Base URL**、**API Key** → 保存；程序会自动 `GET /models` 取回模型列表。
3. 在模型列表里关掉不想用的，回主界面输入文本，`Ctrl+Enter` 翻译。

常见服务的 Base URL：DeepSeek `https://api.deepseek.com/v1`、OpenAI `https://api.openai.com/v1`、
Moonshot `https://api.moonshot.cn/v1`、本地 LM Studio `http://127.0.0.1:1234/v1`、Ollama `http://localhost:11434/v1`。

## 数据与隐私

- 所有数据都在 `LinguaLite.exe` 同目录：`config.json`（服务商 / 参数）、`history.json`（历史，最多 400 条）、
  `error.log`（异常栈）。目录不可写时退回 `%AppData%\LinguaLite`。
- **本仓库不含任何 API Key、翻译历史或个人配置**：`config.json` / `history.json` / `error.log` / 构建产物
  都在 [`.gitignore`](.gitignore) 里。图片只在内存里处理，OCR 临时文件用完即删。
- 程序只在你主动翻译时向你自己配置的 API 地址发请求；状态灯完全靠本地计时，不做额外探测。

## 性能

`性能测试/报告.md` 有完整数据（同一台机器、mock 服务、每秒采样）：

| 指标 | 实测 |
| --- | --- |
| 空闲 CPU | 平均 0.03% |
| 私有工作集 / 总工作集 | 30 MB / 119 MB（其中约 89 MB 是共享页） |
| 私有提交 | 95 MB |
| 收进托盘后裁剪工作集 | 164 MB → 6 MB（恢复窗口按需回涨） |

## 已知取舍

为了轻量和简单，有意没做：全局快捷键、PDF / 整篇文档 OCR、Markdown 渲染、划词悬浮翻译、
内置厂商预设（只走通用 OpenAI 兼容）、多图一次翻译。细节见 [LinguaLite/README.md](LinguaLite/README.md) 第 9 节。
