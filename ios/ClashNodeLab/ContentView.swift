import SwiftUI

private enum Target: String, CaseIterable, Identifiable {
    case quick = "通用探测"
    case google = "Google 首页"
    case chatGPT = "ChatGPT 首页"

    var id: Self { self }

    var url: URL {
        switch self {
        case .quick: URL(string: "https://www.gstatic.com/generate_204")!
        case .google: URL(string: "https://www.google.com/")!
        case .chatGPT: URL(string: "https://chatgpt.com/")!
        }
    }
}

@MainActor
struct ContentView: View {
    private static let limit = 12
    @AppStorage("controllerPort") private var port = "9090"
    @State private var target: Target = .quick
    @State private var nodes: [Node] = []
    @State private var selected: Set<Node> = []
    @State private var measurements: [Measurement] = []
    @State private var measuredTarget: Target = .quick
    @State private var filter = ""
    @State private var error: String?
    @State private var working: Task<Void, Never>?
    @State private var loadingNodes = false
    @State private var shownSettings = false
    @State private var demo = false
    @State private var total = 0

    var body: some View {
        NavigationStack {
            List {
                Section {
                    connection
                    Picker("测试网址", selection: $target) {
                        ForEach(Target.allCases) { Text($0.rawValue).tag($0) }
                    }
                    .disabled(working != nil)
                    testAction
                    if let error { Label(error, systemImage: "exclamationmark.circle").foregroundStyle(.red) }
                } footer: {
                    Text("结果是指定网址的探测延迟。首页探测无法确认登录或使用体验。")
                }

                if total > 0 { results }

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
            }
            .sheet(isPresented: $shownSettings) {
                ConnectionSettings(port: port, secret: SecretStore.load()) { newPort in
                    port = newPort
                    readNodes()
                }
            }
        }
        .tint(Color(uiColor: .systemTeal))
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
                ProgressView(value: Double(measurements.count), total: Double(total))
                    .accessibilityLabel("测速进度")
                Button("停止") { working?.cancel() }.buttonStyle(.borderless)
                    .frame(minHeight: 44)
            }
        } else {
            Button {
                runTest()
            } label: {
                Label("测速（\(selected.count) 个节点）", systemImage: "gauge.with.dots.needle.67percent")
                    .frame(maxWidth: .infinity, minHeight: 44)
            }
            .buttonStyle(.borderedProminent)
            .disabled(selected.isEmpty || working != nil)
        }
    }

    private var results: some View {
        let ranked = Measurement.ranked(measurements)
        let leaders = Array(ranked.filter { $0.delay != nil }.prefix(3))
        return Section {
            if ranked.isEmpty {
                Text(working == nil ? "没有已完成的结果" : "等待首个结果…").foregroundStyle(.secondary)
            } else if leaders.isEmpty && working == nil {
                Text("没有可排序的延迟").foregroundStyle(.secondary)
            }
            ForEach(Array(leaders.enumerated()), id: \.element.id) { pair in
                resultRow(pair.element, rank: pair.offset + 1)
            }
            if !ranked.isEmpty {
                NavigationLink("全部结果 · \(ranked.count)/\(total)") {
                    List(ranked) { resultRow($0) }
                        .navigationTitle(measuredTarget.rawValue)
                        .navigationBarTitleDisplayMode(.inline)
                }
            }
        } header: {
            Text("\(measuredTarget.rawValue) · 延迟前三\(demo ? "（演示）" : "")")
        }
    }

    private var nodeList: some View {
        let visible = nodes.filter { filter.isEmpty || $0.name.localizedStandardContains(filter) ||
            ($0.provider?.localizedStandardContains(filter) ?? false) }
        return Section {
            TextField("搜索节点或代理集", text: $filter)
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
                .disabled(working != nil || (!selected.contains(node) && selected.count >= Self.limit))
            }
        } header: {
            HStack {
                Text("候选节点 · \(selected.count)/\(Self.limit)")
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
        total = 0
        measurements = []
    }

    private func readNodes() {
        guard working == nil else { return }
        loadingNodes = true
        error = nil
        let previous = demo ? Set<Node>() : selected
        demo = false
        total = 0
        measurements = []
        nodes = []
        selected = []
        filter = ""
        working = Task {
            defer { loadingNodes = false; working = nil }
            do {
                let api = try ClashAPI(port: port, secret: SecretStore.load())
                let fresh = try await api.nodes()
                nodes = fresh
                let retained = previous.intersection(fresh)
                selected = retained.isEmpty ? Set(fresh.prefix(8)) : retained
                if fresh.isEmpty { error = "没有可测速的节点。请确认 Clash Mi 已载入订阅。" }
            } catch {
                self.error = error.localizedDescription
            }
        }
    }

    private func runTest() {
        guard working == nil, !selected.isEmpty else { return }
        let candidates = nodes.filter { selected.contains($0) }
        let url = target.url
        let useDemo = demo
        measuredTarget = target
        measurements = []
        total = candidates.count
        error = nil
        working = Task {
            defer { working = nil }
            do {
                let api: ClashAPI? = try (useDemo ? nil : ClashAPI(port: port, secret: SecretStore.load()))
                if let api {
                    try await withThrowingTaskGroup(of: Measurement.self) { group in
                        for start in stride(from: 0, to: candidates.count, by: 4) {
                            try Task.checkCancellation()
                            for node in candidates[start..<min(start + 4, candidates.count)] {
                                group.addTask {
                                    do {
                                        return Measurement(node: node, delay: try await api.delay(for: node, target: url))
                                    } catch {
                                        try Task.checkCancellation()
                                        return Measurement(node: node, failure: error.localizedDescription)
                                    }
                                }
                            }
                            while let measurement = try await group.next() { measurements.append(measurement) }
                        }
                    }
                } else {
                    for (index, node) in candidates.enumerated() {
                        try await Task.sleep(for: .milliseconds(140))
                        measurements.append(Measurement(node: node, delay: [74, 98, 81, 162][index]))
                    }
                }
                if measurements.allSatisfy({ $0.delay == nil }) { error = "本轮没有有效结果。可查看各节点的错误信息。" }
            } catch is CancellationError {
                error = "已停止，保留完成的结果。"
            } catch {
                self.error = error.localizedDescription
            }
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
