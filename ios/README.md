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
3. 点「全量测速」，或用标签地区、搜索和勾选缩小范围。快测优先分地区抽取最多 8 条，深测可测所选节点或分地区抽取 6 条，并在通用探测阶段采样最多三次。初筛最多并发 4 条，超过 1,500 ms 的节点会复查。合格节点按延迟进入站点复测，默认前 12 条。站点可选 ChatGPT、Google、X 和 YouTube。
4. 在各用途的结果中查看前三及失败原因。测速可停止，已完成的结果会保留。左上角可回看最近 6 批实测。

「查看演示」可以用示例节点体验测速和排行。默认模式使用 Clash Mi 的单节点延迟接口。HTTP 状态、出口、吞吐和选线需要配置独立测速通道。

## 独立测速通道

1. 在测速 App 点「配置独立测速通道」，导出 `.js` 覆写到「文件」。在 Clash Mi 的覆写管理中从文件导入，为当前订阅选择该覆写并重新连接。已有自定义 JavaScript 覆写时，将导出文件中的 `addClashNodeLabProbe` 加入原脚本，在现有 `main` 返回配置前调用它。保留原覆写备份，回退时切回原覆写并重新连接。
2. 开启「下载、出口和站点状态」再运行一轮。脚本追加只监听 `127.0.0.1:17890` 的 HTTP 通道和独立选择组。测速 App 会检查该组是否被日常路由引用。规则模式遇到 `SUB-RULE` 时，Clash Mi 的控制接口无法提供子规则内容，应用会停止独立测速，普通延迟模式仍可使用。站点和出口查询按复测名额执行，2 MiB 下载每批最多 13 次，快测最多 2 次。各项只在各自连接的源端口和出站链均核验后计入排行，下载失败时仍保留已经取得的出口和站点结果。
3. 核验出口为香港的线路不参与排行。综合榜先按用途覆盖数，再按分项名次得分排序。站点测试访问公开首页，风控和其他 HTTP 状态会显示在详情中。「下载速率」按已核验的实际下载吞吐列出前三，单位为 Mbps。点「全部结果」查看其余样本和失败原因。
4. 从当前批次的已核验线路点「选线」，选择与当前运行模式匹配的策略组并确认。确认时会重新检查网络、结果时效、策略组状态及节点通用延迟，再保存切换前的状态并写入。切换后读取生效值，可从首页撤回上一次切换。

iPhone 通过 Clash Mi 的活动连接核对实际代理链和出口，Windows 版额外核对物理网卡。iOS 界面在前台执行测量和选线。Windows 的常驻后台巡检及自动故障转移仍由桌面服务负责。

## 接口

本机控制接口固定为 `127.0.0.1`。代理集节点使用单节点健康检查接口，普通节点使用单节点延迟接口。使用独立通道或确认选线时，App 另外调用策略组选择接口。测速历史保存在本机，面板密钥保存在钥匙串。 [Mihomo API](https://wiki.metacubex.one/en/api/)

在 Mac 上可从本目录运行以下命令，自检请求路径编码和排序逻辑。自检使用示例数据，不访问网络。

```sh
swiftc ClashNodeLab/ClashAPI.swift Checks/CoreCheck.swift -o /tmp/clash-node-lab-check
/tmp/clash-node-lab-check
```
