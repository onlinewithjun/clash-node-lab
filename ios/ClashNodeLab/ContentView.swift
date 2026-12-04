import SwiftUI

@MainActor
struct ContentView: View {
    private static let historyFile = URL.applicationSupportDirectory.appending(path: "probe-history.json")
    @AppStorage("controllerPort") private var port = "9090"
    @AppStorage("deepLimit") private var deepLimit = 12
    @State private var nodes: [Node] = []
    @State private var selected: Set<Node> = []
    @State private var sites = Set(ProbeTarget.sites)
    @State private var report: ProbeReport?
    @State private var history: [ProbeReport] = []
    @State private var phase: ProbeTarget = .health
    @State private var phaseTotal = 0
    @State private var filter = ""
    @State private var error: String?
    @State private var working: Task<Void, Never>?
    @State private var loadingNodes = false
    @State private var shownSettings = false
    @State private var demo = false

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
                            .disabled(sites.isEmpty)
                        }
                        .disabled(working != nil)
                    }
                    testAction
                    if let error { Label(error, systemImage: "exclamationmark.circle").foregroundStyle(.red) }
                } footer: {
                    Text("先扫描候选的通用延迟，再复测通过初筛的前 K 个节点。站点结果为端点探测延迟。")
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
        }
        .tint(Color(uiColor: .systemTeal))
        .task { loadHistory() }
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
                ProgressView(value: Double(report?.results[phase]?.count ?? 0), total: Double(max(phaseTotal, 1))) {
                    Text(phase == .health ? "通用初筛" : "\(phase.title) 复测")
                }
                    .accessibilityLabel("测速进度")
                Button("停止") { working?.cancel() }.buttonStyle(.borderless)
                    .frame(minHeight: 44)
            }
        } else {
            Button {
                runTest(nodes)
            } label: {
                Label("全量测速（\(nodes.count) 个）", systemImage: "gauge.with.dots.needle.67percent")
                    .frame(maxWidth: .infinity, minHeight: 44)
            }
            .buttonStyle(.borderedProminent)
            .disabled(nodes.isEmpty || working != nil)
            if !selected.isEmpty {
                Button("测速已选节点（\(selected.count) 个）") {
                    runTest(nodes.filter { selected.contains($0) })
                }
                .disabled(working != nil)
            }
        }
    }

    @ViewBuilder private func reportSummary(_ report: ProbeReport) -> some View {
        ForEach([ProbeTarget.health] + report.sites) { target in
            let ranked = report.ranking(for: target)
            let leaders = Array(ranked.filter { $0.delay != nil }.prefix(3))
            let expected = target == .health ? report.candidateCount : report.finalists.count
            Section {
                if ranked.isEmpty {
                    Text("暂无结果").foregroundStyle(.secondary)
                } else if leaders.isEmpty {
                    Text("没有可排序的延迟").foregroundStyle(.secondary)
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
                Text("\(target.title) · 延迟前三\(report.demo ? "（演示）" : "")")
            }
        }
    }

    private var nodeList: some View {
        let visible = nodes.filter { filter.isEmpty || $0.name.localizedStandardContains(filter) ||
            ($0.provider?.localizedStandardContains(filter) ?? false) }
        return Section {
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
            }
            Spacer(minLength: 8)
            if let delay = result.delay {
                Text("\(delay) ms").font(.body.monospacedDigit().weight(.semibold)).fixedSize()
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

    private func runTest(_ candidates: [Node]) {
        guard working == nil, !candidates.isEmpty else { return }
        let enabledSites = ProbeTarget.sites.filter { sites.contains($0) }
        let useDemo = demo
        report = ProbeReport(candidateCount: candidates.count, deepLimit: deepLimit, sites: enabledSites, demo: useDemo)
        phase = .health
        phaseTotal = candidates.count
        error = nil
        working = Task {
            defer { working = nil }
            do {
                let probe: @Sendable (Node, ProbeTarget) async throws -> Int
                if useDemo {
                    let sample = Dictionary(uniqueKeysWithValues: zip(nodes, [74, 98, 81, 162]))
                    probe = { node, target in
                        try await Task.sleep(for: .milliseconds(140))
                        let base = sample[node, default: 100]
                        return target == .health ? base : base + 25 + (ProbeTarget.sites.firstIndex(of: target) ?? 0) * 11
                    }
                } else {
                    let api = try ClashAPI(port: port, secret: SecretStore.load())
                    probe = { node, target in
                        let delay = try await api.delay(for: node, target: target.url)
                        if target == .health, delay > ProbeReport.maxScreeningDelay {
                            return try await api.delay(for: node, target: target.url)
                        }
                        return delay
                    }
                }
                await measure(candidates, target: .health, probe: probe)
                let finalists = report?.finalists ?? []
                for site in enabledSites where !finalists.isEmpty {
                    if Task.isCancelled { break }
                    await measure(finalists, target: site, probe: probe)
                }
                if Task.isCancelled {
                    report?.stopped = true
                    error = "已停止，保留完成的结果。"
                } else if finalists.isEmpty, !enabledSites.isEmpty {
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
