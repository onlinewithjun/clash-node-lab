import SwiftUI
import UniformTypeIdentifiers

private enum ScanDepth: Equatable, Sendable { case quick, standard, deep }

@MainActor
struct ContentView: View {
    @Environment(\.scenePhase) private var scenePhase
    @StateObject private var transport = TransportRevision()
    private static let historyFile = URL.applicationSupportDirectory.appending(path: "probe-history.json")
    private static let rollbackFile = URL.applicationSupportDirectory.appending(path: "route-rollback.json")
    @AppStorage("controllerPort") private var port = "9090"
    @AppStorage("deepLimit") private var deepLimit = 12
    @AppStorage("routedTests") private var routedTests = false
    @State private var nodes: [Node] = []
    @State private var selected: Set<Node> = []
    @State private var sites = Set(ProbeTarget.sites)
    @State private var report: ProbeReport?
    @State private var history: [ProbeReport] = []
    @State private var phase: ProbeTarget = .health
    @State private var phaseTotal = 0
    @State private var filter = ""
    @State private var region: NodeRegion?
    @State private var error: String?
    @State private var working: Task<Void, Never>?
    @State private var loadingNodes = false
    @State private var shownSettings = false
    @State private var demo = false
    @State private var routedCompleted = 0
    @State private var shownProbeSetup = false
    @State private var exportingProbe = false
    @State private var routeChoices: [SelectorChoice] = []
    @State private var chooseRoute = false
    @State private var notice: String?
    @State private var previousRoute: RouteRollback?
    @State private var reportEvidence: ProbeSelectionEvidence?

    private var availableNodes: [Node] {
        nodes.filter { $0.region != .hongKong && (region == nil || $0.region == region) }
    }

    var body: some View {
        NavigationStack {
            List {
                Section {
                    connection
                    if !nodes.isEmpty {
                        DisclosureGroup("站点复测（\(sites.count) 项）") {
                            ForEach(ProbeTarget.sites) { site in
                                Toggle(site.title, isOn: Binding(
                                    get: { sites.contains(site) },
                                    set: { enabled in
                                        if enabled { sites.insert(site) }
                                        else { sites.remove(site) }
                                    }
                                ))
                            }
                            Picker("复测节点上限", selection: $deepLimit) {
                                ForEach([4, 8, 12, 20, 30], id: \.self) { Text("\($0) 个").tag($0) }
                            }
                            .disabled(sites.isEmpty && !routedTests)
                        }
                        .disabled(working != nil)
                    }
                    testAction
                    if let error { Label(error, systemImage: "exclamationmark.circle").foregroundStyle(.red) }
                    if let notice { Label(notice, systemImage: "checkmark.circle").foregroundStyle(.secondary) }
                } footer: {
                    Text("按节点标签过滤地区。先测通用延迟，再复测通过初筛的节点。")
                }

                Section {
                    Toggle("下载、出口和站点状态", isOn: $routedTests).disabled(working != nil)
                    Button("配置独立测速通道") { shownProbeSetup = true }
                    if let previousRoute {
                        Button("撤回上次选线 · \(previousRoute.group)") { undoRoute(previousRoute) }
                            .disabled(working != nil || demo)
                    }
                } header: {
                    Text("下载、出口与切换节点")
                } footer: {
                    Text("开启后通过专用通道测下载速度和出口。实测速率以 Mbps 显示。出口核验通过后，可从结果手动切换节点。")
                }

                if let report { reportSummary(report) }

                if nodes.isEmpty && working == nil {
                    Section {
                        Label("连接 Clash Mi 后，点「读取节点」。", systemImage: "point.3.connected.trianglepath.dotted")
                            .foregroundStyle(.secondary)
                        Button("查看演示") { loadDemo() }
                    }
                } else if !nodes.isEmpty {
                    nodeList
                }
            }
            .listStyle(.insetGrouped)
            .navigationTitle("节点测速")
            .toolbar {
                ToolbarItem(placement: .topBarTrailing) {
                    Button { shownSettings = true } label: { Image(systemName: "gearshape").accessibilityLabel("连接设置") }
                        .disabled(working != nil)
                }
                ToolbarItem(placement: .topBarLeading) {
                    NavigationLink {
                        List {
                            if history.isEmpty { Text("暂无测速记录").foregroundStyle(.secondary) }
                            ForEach(history) { item in
                                NavigationLink {
                                    List { reportSummary(item) }
                                        .navigationTitle("批次结果")
                                } label: {
                                    VStack(alignment: .leading) {
                                        Text(item.startedAt.formatted(date: .abbreviated, time: .shortened))
                                        Text("\(item.candidateCount) 个候选 · \(item.completedCount) 项已测\(item.stopped ? " · 已停止" : "")")
                                            .font(.caption).foregroundStyle(.secondary)
                                    }
                                }
                            }
                        }
                        .navigationTitle("测速历史")
                    } label: {
                        Image(systemName: "clock.arrow.circlepath").accessibilityLabel("测速历史")
                    }
                }
            }
            .sheet(isPresented: $shownSettings) {
                ConnectionSettings(port: port, secret: SecretStore.load()) { newPort in
                    port = newPort
                    readNodes()
                }
            }
            .sheet(isPresented: $shownProbeSetup) { probeSetup }
            .confirmationDialog("选择要切换的策略组", isPresented: $chooseRoute, titleVisibility: .visible) {
                ForEach(routeChoices) { choice in
                    Button("\(choice.group) → \(choice.node.name)") { applyRoute(choice) }
                }
                Button("取消", role: .cancel) {}
            } message: {
                Text("会影响此组的新连接。可从首页撤回上一次切换。")
            }
        }
        .tint(Color(uiColor: .systemTeal))
        .task {
            loadHistory()
            if let data = try? Data(contentsOf: Self.rollbackFile) {
                do { previousRoute = try JSONDecoder().decode(RouteRollback.self, from: data) }
                catch { self.error = "无法读取上一次选线的撤回记录。" }
            }
        }
        .onChange(of: scenePhase) { _, phase in
            if phase == .background { transport.invalidate() }
        }
    }

    private var probeSetup: some View {
        NavigationStack {
            List {
                Section {
                    Text("导出 JavaScript 覆写，在 Clash Mi 的「覆写」中从文件导入，应用到当前订阅后重新连接。已有自定义覆写时，把脚本里的 addClashNodeLabProbe 合入现有 main，保留原规则。")
                    Button("导出独立测速覆写") { exportingProbe = true }
                } footer: {
                    Text("监听端口仅为手机本机 \(RoutedProbe.port)，测速组不要加入日常规则。默认拒绝流量。启用后最多下载 26 MiB，应用会串行测速并核对实际出站链路。")
                }
            }
            .navigationTitle("独立测速通道")
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button("完成") { shownProbeSetup = false } } }
            .fileExporter(isPresented: $exportingProbe, document: ProbeConfigurationDocument(),
                          contentType: ProbeConfigurationDocument.type, defaultFilename: "clash-node-lab-probe") { result in
                if case .failure(let failure) = result { error = failure.localizedDescription }
            }
        }
    }

    private var connection: some View {
        HStack {
            VStack(alignment: .leading, spacing: 4) {
                Label(demo ? "演示数据" : "Clash Mi", systemImage: demo ? "sparkles" : "link")
                    .font(.headline)
                Text(demo ? "本轮不会发起网络请求" : "127.0.0.1:\(port)")
                    .font(.footnote.monospacedDigit())
                    .foregroundStyle(.secondary)
            }
            Spacer(minLength: 8)
            if loadingNodes { ProgressView().accessibilityLabel("正在读取节点") }
            Button(nodes.isEmpty || demo ? "读取节点" : "刷新") { readNodes() }
                .font(.subheadline.weight(.semibold))
                .frame(minHeight: 44)
                .disabled(working != nil)
        }
        .buttonStyle(.borderless)
    }

    @ViewBuilder private var testAction: some View {
        if working != nil && !loadingNodes {
            HStack {
                ProgressView(value: Double(phase == .download ? routedCompleted : report?.results[phase]?.count ?? 0),
                             total: Double(max(phaseTotal, 1))) {
                    Text(phase == .health ? "通用初筛" : phase == .download ? "独立通道复测" : "\(phase.title) 复测")
                }
                    .accessibilityLabel("测速进度")
                Button("停止") { working?.cancel() }.buttonStyle(.borderless)
                    .frame(minHeight: 44)
            }
        } else {
            Button {
                runTest(availableNodes)
            } label: {
                Label("\(region == nil ? "全量" : "地区")测速（\(availableNodes.count) 个）", systemImage: "gauge.with.dots.needle.67percent")
                    .frame(maxWidth: .infinity, minHeight: 44)
            }
            .buttonStyle(.borderedProminent)
            .disabled(availableNodes.isEmpty || working != nil)
            if !availableNodes.isEmpty {
                Button("快速测速") { runTest(NodeRegion.sample(availableNodes, count: 8), depth: .quick) }
                    .disabled(working != nil)
                Button("深度测速") {
                    let requested = availableNodes.filter { selected.contains($0) }
                    runTest(requested.isEmpty ? NodeRegion.sample(availableNodes, count: 6) : requested, depth: .deep)
                }
                .disabled(working != nil)
            }
            if !selected.isEmpty {
                Button("测速已选节点（\(selected.count) 个）") {
                    runTest(nodes.filter { selected.contains($0) })
                }
                .disabled(working != nil)
            }
        }
    }

    @ViewBuilder private func reportSummary(_ report: ProbeReport) -> some View {
        let overall = Array(report.overall.prefix(3))
        if report.fixedRoute == true {
            Section("综合排行 · 前三") {
                if overall.isEmpty { Text("暂无已核验线路").foregroundStyle(.secondary) }
                ForEach(overall) { entry in
                    HStack {
                        nodeLabel(entry.node)
                        Spacer()
                        Text("\(entry.coverage) 项").foregroundStyle(.secondary)
                        if self.report?.id == report.id, !report.demo, report.exits?[entry.node]?.eligible == true {
                            Button("选线") { prepareRoute(entry.node, in: report) }.buttonStyle(.borderless)
                                .disabled(working != nil)
                        }
                    }
                }
            }
            if let exits = report.exits, !exits.isEmpty {
                Section("出口核验") {
                    NavigationLink("查看 \(exits.count) 条线路") {
                        List(report.finalists.filter { exits[$0] != nil }) { node in
                            let item = exits[node]
                            VStack(alignment: .leading) {
                                nodeLabel(node)
                                Text([item?.region, item?.ip, item?.note].compactMap { $0 }.joined(separator: " · "))
                                    .font(.caption).foregroundStyle(.secondary)
                                if self.report?.id == report.id, item?.eligible == true {
                                    Button("按此节点选线") { prepareRoute(node, in: report) }
                                        .disabled(working != nil)
                                }
                            }
                        }.navigationTitle("出口核验")
                    }
                }
            }
        }
        ForEach([ProbeTarget.health] + report.sites + (report.fixedRoute == true ? [.download] : [])) { target in
            let ranked = report.ranking(for: target)
            let leaders = Array(ranked.filter { ($0.delay != nil || $0.mbps != nil) && report.canRank($0, for: target) }.prefix(3))
            let expected = target == .health ? report.candidateCount : target == .download
                ? min(report.finalists.count, report.routedNodeLimit ?? report.finalists.count) : report.finalists.count
            Section {
                if ranked.isEmpty {
                    Text(target == .download ? "本轮暂无下载结果" : "暂无结果").foregroundStyle(.secondary)
                } else if leaders.isEmpty {
                    Text(target == .download ? "没有已核验的下载速率" : "没有可排序的延迟").foregroundStyle(.secondary)
                }
                ForEach(Array(leaders.enumerated()), id: \.element.id) { pair in
                    resultRow(pair.element, rank: pair.offset + 1)
                }
                if !ranked.isEmpty {
                    NavigationLink("全部结果 · \(ranked.count)/\(expected)") {
                        List(ranked) { resultRow($0) }
                            .navigationTitle(target.title)
                            .navigationBarTitleDisplayMode(.inline)
                    }
                }
            } header: {
                Text("\(target.title) · \(target == .download ? "速率" : "延迟")前三\(report.demo ? "（演示）" : "")")
            }
        }
    }

    private var nodeList: some View {
        let visible = nodes.filter { filter.isEmpty || $0.name.localizedStandardContains(filter) ||
            ($0.provider?.localizedStandardContains(filter) ?? false) }
        return Section {
            Picker("标签地区", selection: $region) {
                Text("全部地区").tag(nil as NodeRegion?)
                ForEach(NodeRegion.allCases) { Text($0.rawValue).tag(Optional($0)) }
            }
            .disabled(working != nil)
            TextField("搜索节点或代理集", text: $filter)
            if !visible.isEmpty {
                Button("选中当前列表（\(visible.count) 个）") { selected.formUnion(visible) }
                    .disabled(working != nil || visible.allSatisfy { selected.contains($0) })
            }
            if visible.isEmpty { Text("没有匹配的节点").foregroundStyle(.secondary) }
            ForEach(visible) { node in
                Button {
                    if selected.contains(node) { selected.remove(node) }
                    else { selected.insert(node) }
                } label: {
                    HStack {
                        nodeLabel(node)
                        Spacer(minLength: 8)
                        Image(systemName: selected.contains(node) ? "checkmark.circle.fill" : "circle")
                            .foregroundStyle(selected.contains(node) ? Color.accentColor : Color.secondary)
                            .accessibilityHidden(true)
                    }
                    .frame(minHeight: 44)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityAddTraits(selected.contains(node) ? .isSelected : [])
                .disabled(working != nil)
            }
        } header: {
            HStack {
                Text("已选 \(selected.count)/\(nodes.count) 个节点")
                Spacer()
                Button("清空") { selected.removeAll() }.disabled(working != nil || selected.isEmpty)
            }
        }
    }

    private func nodeLabel(_ node: Node) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(node.name)
            if let provider = node.provider {
                Text(provider).font(.caption).foregroundStyle(.secondary)
            }
        }
    }

    private func resultRow(_ result: Measurement, rank: Int? = nil) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 10) {
            if let rank {
                Text(rank.formatted()).font(.footnote.monospacedDigit().weight(.semibold))
                    .foregroundStyle(.secondary)
                    .accessibilityLabel("第 \(rank) 名")
            }
            VStack(alignment: .leading, spacing: 4) {
                nodeLabel(result.node)
                if let failure = result.failure {
                    Text(failure).font(.caption).foregroundStyle(.secondary)
                }
                if let status = result.status {
                    Text(status).font(.caption).foregroundStyle(.secondary)
                }
                if result.routeConfirmed == false, result.delay != nil || result.mbps != nil || result.status != nil {
                    Text("链路未核验").font(.caption).foregroundStyle(.secondary)
                }
            }
            Spacer(minLength: 8)
            if let delay = result.delay {
                Text("\(delay) ms").font(.body.monospacedDigit().weight(.semibold)).fixedSize()
            }
            if let mbps = result.mbps {
                Text("\(mbps.formatted(.number.precision(.fractionLength(1)))) Mbps")
                    .font(.body.monospacedDigit().weight(.semibold)).fixedSize()
            }
        }
        .padding(.vertical, 3)
        .accessibilityElement(children: .combine)
    }

    private func loadDemo() {
        demo = true
        error = nil
        nodes = ["日本 · 东京", "台湾 · 台北", "新加坡 · 市区", "美国 · 洛杉矶"].map {
            Node(name: $0, type: "演示")
        }
        selected = Set(nodes)
        report = nil
    }

    private func readNodes() {
        guard working == nil else { return }
        loadingNodes = true
        error = nil
        let previous = demo ? Set<Node>() : selected
        demo = false
        report = nil
        nodes = []
        selected = []
        filter = ""
        region = nil
        working = Task {
            defer { loadingNodes = false; working = nil }
            do {
                let api = try ClashAPI(port: port, secret: SecretStore.load())
                let fresh = try await api.nodes()
                nodes = fresh
                selected = previous.intersection(fresh)
                if fresh.isEmpty { error = "没有可测速的节点。请确认 Clash Mi 已载入订阅。" }
            } catch {
                self.error = error.localizedDescription
            }
        }
    }

    private func runTest(_ requested: [Node], depth: ScanDepth = .standard) {
        let candidates = requested.filter { $0.region != .hongKong }
        guard working == nil, !candidates.isEmpty else {
            if working == nil { error = "所选节点均为香港标签，本轮未开始。" }
            return
        }
        let enabledSites = ProbeTarget.sites.filter { sites.contains($0) }
        let useDemo = demo
        let useRouted = routedTests && !useDemo
        let evidence = transport.current.map { ProbeSelectionEvidence(startedAt: .now, network: $0, port: port) }
        if useRouted, evidence == nil {
            error = "当前网络不可用，请确认 Clash Mi 已连接。"
            return
        }
        let limit = depth == .quick ? min(8, deepLimit) : deepLimit
        report = ProbeReport(candidateCount: candidates.count, deepLimit: limit, sites: enabledSites, demo: useDemo)
        reportEvidence = useRouted ? evidence : nil
        report?.fixedRoute = useRouted
        if useRouted { report?.routedNodeLimit = depth == .quick ? 2 : RoutedProbe.maximumDownloads }
        phase = .health
        phaseTotal = candidates.count
        error = nil
        notice = nil
        working = Task {
            defer { working = nil }
            do {
                let api: ClashAPI? = try (useDemo ? nil : ClashAPI(port: port, secret: SecretStore.load()))
                let probe: @Sendable (Node, ProbeTarget) async throws -> Int
                if let api {
                    probe = { node, target in
                        var values: [Int] = []
                        var lastError: (any Error)?
                        let attempts = depth == .deep ? 3 : target == .health ? 2 : 1
                        for _ in 0..<attempts {
                            do {
                                let delay = try await api.delay(for: node, target: target.url)
                                values.append(delay)
                                if target == .health, depth != .deep, delay <= ProbeReport.maxScreeningDelay { break }
                            } catch {
                                try Task.checkCancellation()
                                lastError = error
                            }
                        }
                        guard let delay = ProbeReport.screeningDelay(values, deep: depth == .deep) else {
                            throw lastError ?? ClashError.noDelay
                        }
                        return delay
                    }
                } else {
                    let sample = Dictionary(uniqueKeysWithValues: zip(nodes, [74, 98, 81, 162]))
                    probe = { node, target in
                        try await Task.sleep(for: .milliseconds(140))
                        let base = sample[node, default: 100]
                        return target == .health ? base : base + 25 + (ProbeTarget.sites.firstIndex(of: target) ?? 0) * 11
                    }
                }
                await measure(candidates, target: .health, probe: probe)
                let finalists = report?.finalists ?? []
                if useRouted, let api, let evidence, !finalists.isEmpty, !Task.isCancelled {
                    await measureRouted(finalists, sites: enabledSites, downloadLimit: report?.routedNodeLimit ?? 0,
                                        evidence: evidence, api: api)
                } else if !useRouted {
                    for site in enabledSites where !finalists.isEmpty {
                        if Task.isCancelled { break }
                        await measure(finalists, target: site, probe: probe)
                    }
                }
                if Task.isCancelled {
                    report?.stopped = true
                    let stopped = "已停止，保留完成的结果。"
                    error = error.map { "\(stopped) \($0)" } ?? stopped
                } else if finalists.isEmpty, !enabledSites.isEmpty || useRouted {
                    error = "没有节点通过初筛，可查看通用探测的全部结果。"
                }
                if let result = report, !result.demo, result.completedCount > 0 {
                    saveToHistory(result)
                }
            } catch {
                self.error = error.localizedDescription
            }
        }
    }

    private func measureRouted(_ candidates: [Node], sites: [ProbeTarget], downloadLimit: Int,
                               evidence: ProbeSelectionEvidence, api: ClashAPI) async {
        phase = .download
        phaseTotal = candidates.count
        routedCompleted = 0
        let initial: SelectorState
        do {
            initial = try await api.selector(RoutedProbe.group)
            guard initial.isSelector, initial.now != nil, initial.all?.contains("REJECT") == true else {
                throw RoutedError.missingSelector
            }
            guard try await api.isDedicated(RoutedProbe.group) else { throw RoutedError.groupUsedByRules }
        } catch ClashError.status(404) {
            error = RoutedError.missingSelector.localizedDescription
            return
        } catch {
            self.error = error.localizedDescription
            return
        }

        let prober = RoutedProbe(api: api)
        let names = Dictionary(grouping: nodes, by: \.name)
        let deadline = ContinuousClock.now.advanced(by: .seconds(240))
        var lastSelection = initial.now
        var downloads = 0
        for node in candidates {
            if Task.isCancelled { break }
            if ContinuousClock.now >= deadline {
                error = "独立复测已达时间上限，已保留完成的结果。"
                break
            }
            do {
                guard evidence.isCurrent(network: transport.current, port: port) else { throw RoutedError.evidenceExpired }
                guard names[node.name]?.count == 1, initial.all?.contains(node.name) == true else {
                    throw RoutedError.unknownNode
                }
                let current = try await api.selector(RoutedProbe.group)
                guard current.now == lastSelection, current.isSelector, current.all == initial.all else {
                    throw RoutedError.selectionChanged
                }
                if current.now != node.name {
                    guard try await api.isDedicated(RoutedProbe.group) else { throw RoutedError.groupUsedByRules }
                    lastSelection = node.name
                    do {
                        try await api.select(node.name, in: RoutedProbe.group)
                        guard try await api.selector(RoutedProbe.group).now == node.name else {
                            throw RoutedError.selectionChanged
                        }
                    } catch is CancellationError {
                        throw CancellationError()
                    } catch {
                        throw RoutedError.selectionChanged
                    }
                }
                let row = try await prober.measure(node, sites: sites, includeDownload: downloads < downloadLimit)
                guard evidence.isCurrent(network: transport.current, port: port) else { throw RoutedError.evidenceExpired }
                recordExit(row.exit, for: node)
                for (target, measurement) in row.sites { report?.results[target, default: []].append(measurement) }
                if let download = row.download { report?.results[.download, default: []].append(download) }
                if row.downloadAttempted { downloads += 1 }
            } catch is CancellationError {
                break
            } catch RoutedError.selectionChanged {
                error = RoutedError.selectionChanged.localizedDescription
                break
            } catch RoutedError.groupUsedByRules {
                error = RoutedError.groupUsedByRules.localizedDescription
                break
            } catch RoutedError.evidenceExpired {
                error = RoutedError.evidenceExpired.localizedDescription
                break
            } catch {
                if Task.isCancelled { break }
                let failure = error.localizedDescription
                let observed = ExitObservation(region: nil, ip: nil, routeConfirmed: false, note: failure)
                recordExit(observed, for: node)
            }
            routedCompleted += 1
        }

        if let original = initial.now, let expected = lastSelection, original != expected {
            // The worker may already be cancelled. A separate task still attempts a guarded restore.
            let restored = await Task.detached {
                do {
                    let live = try await api.selector(RoutedProbe.group)
                    if live.now == original { return true }
                    guard live.isSelector, live.all == initial.all, live.now == expected,
                          try await api.isDedicated(RoutedProbe.group) else { return false }
                    try await api.select(original, in: RoutedProbe.group)
                    return try await api.selector(RoutedProbe.group).now == original
                } catch { return false }
            }.value
            if !restored {
                let message = "独立测速组未能恢复到原选项。"
                error = error.map { "\($0) \(message)" } ?? message
            }
        }
    }

    private func recordExit(_ observation: ExitObservation, for node: Node) {
        var exits = report?.exits ?? [:]
        exits[node] = observation
        report?.exits = exits
    }

    private func prepareRoute(_ node: Node, in result: ProbeReport) {
        guard working == nil else { return }
        guard report?.id == result.id, let evidence = reportEvidence,
              evidence.isCurrent(network: transport.current, port: port), result.exits?[node]?.eligible == true else {
            error = RoutedError.evidenceExpired.localizedDescription
            return
        }
        performRouteOperation { api in
            let mode = try await api.operatingMode()
            routeChoices = try await api.selectors().compactMap { group, value in
                guard group != RoutedProbe.group,
                      (mode == "global" && group == "GLOBAL") || (mode == "rule" && group != "GLOBAL"),
                      let original = value.now, original != node.name,
                      value.all?.contains(node.name) == true else { return nil }
                return SelectorChoice(node: node, group: group, original: original,
                                      members: (value.all ?? []).sorted(), mode: mode, evidence: evidence)
            }.sorted { $0.group.localizedStandardCompare($1.group) == .orderedAscending }
            if routeChoices.isEmpty { error = "当前模式下没有包含该节点的可切换策略组。" }
            else { chooseRoute = true }
        }
    }

    private func applyRoute(_ choice: SelectorChoice) {
        performRouteOperation { api in
            guard choice.evidence.isCurrent(network: transport.current, port: port) else { throw RoutedError.evidenceExpired }
            let recent = try await api.delay(for: choice.node, target: ProbeTarget.health.url)
            guard recent <= ProbeReport.maxScreeningDelay else { throw ClashError.noDelay }
            let live = try await api.selector(choice.group)
            guard try await api.operatingMode() == choice.mode,
                  live.isSelector, live.now == choice.original, (live.all ?? []).sorted() == choice.members else {
                throw RoutedError.selectionChanged
            }
            let rollback = RouteRollback(port: port, group: choice.group, original: choice.original,
                                         selected: choice.node.name, members: choice.members)
            let prior = previousRoute
            guard choice.evidence.isCurrent(network: transport.current, port: port) else { throw RoutedError.evidenceExpired }
            try saveRollback(rollback)
            do {
                try await api.select(rollback.selected, in: rollback.group)
                guard try await api.selector(rollback.group).now == rollback.selected else { throw RoutedError.selectionChanged }
            } catch {
                if let after = try? await api.selector(rollback.group),
                   rollback.matches(after, current: port), after.now == rollback.original {
                    try saveRollback(prior)
                }
                throw error
            }
            notice = "已切换 \(choice.group) → \(choice.node.name)"
        }
    }

    private func undoRoute(_ rollback: RouteRollback) {
        performRouteOperation { api in
            let live = try await api.selector(rollback.group)
            guard rollback.matches(live, current: port) else { throw RoutedError.rollbackMismatch }
            if live.now != rollback.original {
                guard live.now == rollback.selected else { throw RoutedError.rollbackMismatch }
                try await api.select(rollback.original, in: rollback.group)
                guard try await api.selector(rollback.group).now == rollback.original else { throw RoutedError.rollbackMismatch }
            }
            try saveRollback(nil)
            notice = "已恢复 \(rollback.group) → \(rollback.original)"
        }
    }

    private func saveRollback(_ record: RouteRollback?) throws {
        let path = Self.rollbackFile
        if let record {
            try FileManager.default.createDirectory(at: path.deletingLastPathComponent(), withIntermediateDirectories: true)
            try JSONEncoder().encode(record).write(to: path, options: .atomic)
        } else if FileManager.default.fileExists(atPath: path.path) {
            try FileManager.default.removeItem(at: path)
        }
        previousRoute = record
    }

    private func performRouteOperation(_ operation: @escaping @MainActor (ClashAPI) async throws -> Void) {
        guard working == nil else { return }
        loadingNodes = true
        error = nil
        notice = nil
        working = Task {
            defer { loadingNodes = false; working = nil }
            do { try await operation(ClashAPI(port: port, secret: SecretStore.load())) }
            catch { self.error = error.localizedDescription }
        }
    }

    private func measure(
        _ candidates: [Node], target: ProbeTarget,
        probe: @escaping @Sendable (Node, ProbeTarget) async throws -> Int
    ) async {
        phase = target
        phaseTotal = candidates.count
        await ProbeBatch.measure(candidates, target: target, probe: probe) { result in
            report?.results[target, default: []].append(result)
        }
    }

    private func loadHistory() {
        guard let data = try? Data(contentsOf: Self.historyFile),
              let batches = try? JSONDecoder().decode([ProbeReport].self, from: data) else { return }
        history = Array(batches.prefix(6))
    }

    private func saveToHistory(_ result: ProbeReport) {
        history = Array(([result] + history).prefix(6))
        do {
            let folder = Self.historyFile.deletingLastPathComponent()
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            try JSONEncoder().encode(history).write(to: Self.historyFile, options: .atomic)
        } catch {
            let message = "测速历史未能保存到这台设备。"
            self.error = self.error.map { "\($0) \(message)" } ?? message
        }
    }
}

private struct SelectorChoice: Identifiable {
    let node: Node
    let group: String
    let original: String
    let members: [String]
    let mode: String
    let evidence: ProbeSelectionEvidence
    var id: String { group }
}

private struct ProbeConfigurationDocument: FileDocument {
    static let type = UTType(filenameExtension: "js") ?? .plainText
    static let readableContentTypes = [type]
    private var data = Data(RoutedProbe.configuration.utf8)

    init() {}
    init(configuration: ReadConfiguration) throws {
        guard let contents = configuration.file.regularFileContents else { throw CocoaError(.fileReadCorruptFile) }
        data = contents
    }

    func fileWrapper(configuration: WriteConfiguration) throws -> FileWrapper {
        FileWrapper(regularFileWithContents: data)
    }
}

private struct ConnectionSettings: View {
    @Environment(\.dismiss) private var dismiss
    @State private var port: String
    @State private var secret: String
    private let onSave: (String) -> Void
    @State private var error: String?

    init(port: String, secret: String, onSave: @escaping (String) -> Void) {
        _port = State(initialValue: port)
        _secret = State(initialValue: secret)
        self.onSave = onSave
    }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    LabeledContent("本机地址", value: "127.0.0.1")
                    TextField("控制端口", text: $port).keyboardType(.numberPad)
                    SecureField("面板密钥", text: $secret)
                        .textInputAutocapitalization(.never).autocorrectionDisabled()
                } footer: {
                    Text("在 Clash Mi 的核心设置中查看控制端口和面板密钥。请保持 VPN 已连接。")
                }
                if let error { Text(error).foregroundStyle(.red) }
            }
            .navigationTitle("连接设置")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("取消") { dismiss() } }
                ToolbarItem(placement: .confirmationAction) { Button("保存并读取", action: save) }
            }
        }
    }

    private func save() {
        let cleaned = secret.trimmingCharacters(in: .whitespacesAndNewlines)
        guard cleaned.unicodeScalars.allSatisfy({ (33...126).contains($0.value) }) else {
            error = "密钥中含有空白或不可用字符，请重新复制。"
            return
        }
        do {
            _ = try ClashAPI(port: port, secret: cleaned)
            guard SecretStore.save(cleaned) else { error = "无法保存密钥，请解锁手机后重试。"; return }
            dismiss()
            onSave(port)
        } catch {
            self.error = error.localizedDescription
        }
    }
}
