# 节点测速 · iPhone

这是 Clash Mi 的原生 SwiftUI 伴侣应用，支持 iOS 17 或更新版本。可扫描全部节点，也可只扫描勾选的节点。通用探测完成后，应用按延迟选出前 K 个合格节点，在同一轮复测所选站点，并显示各项延迟前三、全部结果及失败原因。

## 安装到自己的 iPhone

### Windows 和 GitHub Actions

1. 在私仓的 Actions 中运行 **Build iPhone IPA**，构建完成后下载 `ClashNodeLab-iPhone-unsigned`，解压得到 `ClashNodeLab.ipa`。
2. 在 Windows 上使用 [Sideloadly](https://sideloadly.io/) 签名并安装到自己的 iPhone。免费 Apple 账户的签名有效期为 7 天。

### Mac 和 Xcode

1. 将整个 `ios` 目录复制到 Mac，在 Xcode 15 或更新版本打开 `ClashNodeLab.xcodeproj`。
2. 在 `ClashNodeLab` target 的 **Signing & Capabilities** 选择自己的 Team。如果 Bundle Identifier 已被占用，填一个自己可用的标识。
3. 连接 iPhone，在 Xcode 的运行目标中选择它，点击 **Run**。如系统提示开启开发者模式，按 iPhone 上的提示操作。免费 Personal Team 的设备安装配置有效期为 7 天，到期可用 Xcode 重装。 [Apple 签名说明](https://developer.apple.com/help/account/basics/about-your-developer-account/)

## 使用

1. 在 Clash Mi 连接 VPN，从「核心设置」查看外部控制端口和面板密钥。默认地址为 `127.0.0.1:9090`。 [Clash Mi 面板说明](https://clashmi.app/guide/online-panel)
2. 打开「节点测速」，点右上角齿轮，填端口和密钥，点「保存并读取」。密钥保存在这台 iPhone 的钥匙串。
3. 点「全量测速」，或用搜索筛选后勾选候选，点「测速已选节点」。通用初筛最多并发 4 条，超过 1,500 ms 的结果会复查一次。通过者按延迟排序，默认前 12 条进入复测。可在「站点复测」调整名额，并选择 ChatGPT、Codex、Antigravity 和 Google。
4. 在各用途的结果中查看前三及失败原因。测速可停止，已完成的结果会保留。左上角可回看最近 6 批实测。

「查看演示」可以用示例节点体验测速和排行。四项站点结果均为 Clash Mi 对指定 URL 的探测延迟。Codex 与 Antigravity 端点不执行 Windows 版的 WebSocket 或匿名请求状态检查。下载吞吐、出口核验、综合评分及选线回滚依赖其他能力，当前 iOS 版本尚未接入。

## 接口

应用只向 `127.0.0.1` 发送 GET 请求。代理集节点使用单节点健康检查接口，普通节点使用单节点延迟接口。测速历史保存在本机，面板密钥保存在钥匙串。 [Mihomo API](https://wiki.metacubex.one/en/api/)

在 Mac 上可从本目录运行以下命令，自检请求路径编码和排序逻辑。自检使用示例数据，不访问网络。

```sh
swiftc ClashNodeLab/ClashAPI.swift Checks/CoreCheck.swift -o /tmp/clash-node-lab-check
/tmp/clash-node-lab-check
```
