# 节点测速 · iPhone

这是 Clash Mi 的原生 SwiftUI 伴侣应用，支持 iOS 17 或更新版本。读取节点后，可以勾选最多 12 个节点，针对同一个网址测速。页面显示延迟前三名，并可逐条查看全部结果或失败原因。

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
3. 选择通用探测、Google 首页或 ChatGPT 首页，勾选节点并开始测速。停止后可以查看已完成的结果。看完排行后，回 Clash Mi 切换节点。

「查看演示」可以用示例节点体验测速和排行。实测结果是指定 URL 的延迟。登录、真实下载吞吐和出口地区属于另外的测量能力。

## 接口

应用只向 `127.0.0.1` 发送 GET 请求。代理集节点使用单节点健康检查接口，普通节点使用单节点延迟接口。当前测试结果在本次会话内可查看。 [Mihomo API](https://wiki.metacubex.one/en/api/)

在 Mac 上可从本目录运行以下命令，自检请求路径编码和排序逻辑。自检使用示例数据，不访问网络。

```sh
swiftc ClashNodeLab/ClashAPI.swift Checks/CoreCheck.swift -o /tmp/clash-node-lab-check
/tmp/clash-node-lab-check
```
