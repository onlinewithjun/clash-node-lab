# Clash 节点测速与选线

双击 `ClashNodeLab.exe` 打开 Windows 桌面应用，保留同目录中的 `Start.ps1`、`server.mjs` 和 `lib` 目录。桌面应用会自动连接或启动本机测速服务。也可运行 `Start.ps1`，由脚本在服务就绪后打开客户端。电脑需要运行 Clash Verge Rev，测速服务使用现有 Mihomo 内核、Node.js 22+ 和 Python 3。首次启动会在本项目内安装固定版本 PyYAML。可用 `CNL_MIHOMO` 指定 Mihomo 程序，`CNL_PROFILE` 指定 Clash 生效配置，`CNL_PYTHON` 指定 Python，`CNL_PORT` 更换本机服务端口。

使用 iPhone 和 Clash Mi 时，可从 [iPhone 版](ios/README.md) 查看安装和使用说明。

从源码克隆后，先在 Windows 运行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\Build-Windows.ps1` 生成 `ClashNodeLab.exe`。

## 测速

默认窗口显示结果表和节点详情。窗口变窄时详情会自动收起，可用「显示详情」手动打开。点击列标题排序，用 Ctrl+F 搜索节点，用 Ctrl+1/2/3 切换结果、用途排行和历史记录。表内延迟条越长代表延迟越高，下载条越长代表相对速率越高。

桌面应用的「全地区测速」先检查全部非香港候选的出口和低成本 HTTPS 延迟。延迟超过 1,500 ms 的线路会复查后淘汰，通过者在全地区一起按延迟取 Top K，默认 K=12。只有入围者才复测四种站点和下载。界面给出综合、ChatGPT、Codex、Antigravity、Google 和下载各自最多 3 个候选。综合分使用本站点与下载样本，覆盖数表示五个用途里有有效测量的项数。全量上限约 4 分钟。

「出口未验证」表示这轮证据不足以把结果归属于指定节点。常见原因包括出口查询失败，或者出口服务返回了地区，但未从本机套接字确认测试内核使用了预期物理网卡。详情会保留原因，排名只纳入已验证的线路。

1. 在「更多操作」中点击「快速测速」，完成后在「用途排行」查看各用途的候选节点。默认抽测至多 8 条，覆盖日本、台湾、新加坡、美国，并为其他已识别地区留名额。快测在最多两个合格候选上各做一次 1 MiB 下载，整轮最多约 30 秒。可先选「按地区」限制范围。右键单个节点可发起定向深测。香港标签会预先过滤，任何实测出口为香港的节点也会排除。
2. 查看节点详情，确认「出口已验证」以及所需站点状态。测试实例只在本机监听，固定对应节点，并绑定物理网卡。程序核对内核的出站套接字和出口地区，证据不足时明确标记。探测会访问 Cloudflare 以识别出口和测下载，此外访问 OpenAI、Google 和 Google AI 的相关域名。
3. 选了地区时，可以在「更多操作」中发起深度测速。右键「仅测此节点」会先按延迟筛选目标，再复测通过的线路。默认延迟上限 1,500 ms。初筛偏慢会再测一次。两次初筛都达不到门槛，或深测延迟中位数仍超限，会跳过站点和下载。每条通过的线路最多 9 次健康探测、每站 3 次请求、两次 2 MiB 短下载。下载串行，批次响应体最多 26 MiB，时间上限约 2 分钟，超时保留已完成的样本。

Codex 和 Antigravity 使用匿名探测，分别检查 WebSocket 握手路径和本机观察到的 Google AI 后端。标为「需认证」表示收到认证响应。账户可用性和真实生成速度需要在应用中验证。桌面应用可回看最近 6 批。最近 30 批保存在 `%LOCALAPPDATA%\ClashNodeLab\history.json`。

## 选线与回滚

默认启动允许测速和导出规则。需要启用写入时，先退出现有只读测速服务，再用 `powershell -NoProfile -ExecutionPolicy Bypass -File .\Start.ps1 -EnableSwitch` 启动服务，客户端会自动打开。切换要求所选节点近期通过当前网络的出口和健康验证。切换后读取 Clash 状态，并保留上一次切换的撤回记录。切换会影响新连接或重连中的请求。

- **全局模式**。面板可切换 `GLOBAL` 当前节点。所接管的应用共用该出站。
- **按服务独立选线**。先备份当前 Clash 配置与原有扩展脚本，再用「更多操作 → 导出 Clash 规则脚本」保存脚本，并合并到当前订阅的扩展脚本。保存后确认三个 `测速 ·` 策略组均出现。通过 Clash 切到规则模式，再从连接页检查 Codex、Antigravity 和 Google 分别命中对应策略组。回到原模式并还原扩展脚本即可撤回整个分流部署。
- **动态故障转移**。在规则模式、策略组可用和写入已启用时，可在「更多操作」开启。每 10 分钟轮巡一个用途，每批最多 3 MiB，只做健康和站点探测。同一当前节点在同一网络的相邻两轮自动巡检均有充分的传输失败证据，且替代线路通过健康与站点探测时，才自动切换对应组。限流、验证页和认证状态单独显示。正常提速只给复测或切换建议。关闭测速服务或在菜单取消启用会停止巡检。
- **离线恢复**。若客户端不可用，运行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\Recover.ps1 -WhatIf` 检查本地回滚记录，去掉 `-WhatIf` 执行。工具通过本地 Clash 命名管道校验并恢复记录中的选线。规则扩展本身用 Clash 的原脚本备份恢复。
  如果客户端提示切换结果待核对，可传入 `-RollbackPath "$env:LOCALAPPDATA\ClashNodeLab\pending-rollback.json"`，先用 `-WhatIf` 检查。

参考 [Clash Verge 扩展脚本](https://www.clashverge.dev/guide/script.html)、[Mihomo API](https://wiki.metacubex.one/en/api/) 和 [OpenAI 网络要求](https://help.openai.com/en/articles/9247338-network-recommendations-for-chatgpt-errors-on-web-and-apps)。

## 许可证

本项目采用 [MIT 许可证](LICENSE)。Clash Verge Rev、Clash Mi、Mihomo 等外部工具受各自的许可证约束。
