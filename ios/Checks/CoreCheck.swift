import Foundation

@main
struct CoreCheck {
    @MainActor
    static func main() async throws {
        let client = try ClashAPI(port: "9090", secret: "test-only")
        let target = "https://example.com/?query=a+b&key=value"
        let request = try client.request(
            ["providers", "proxies", "A/B", "东京 #1", "healthcheck"],
            query: [URLQueryItem(name: "url", value: target)]
        )
        let url = URLComponents(url: request.url!, resolvingAgainstBaseURL: false)!
        precondition(url.scheme == "http" && url.host == "127.0.0.1" && url.port == 9090)
        precondition(url.percentEncodedPath == "/providers/proxies/A%2FB/%E4%B8%9C%E4%BA%AC%20%231/healthcheck")
        precondition(url.queryItems?.first?.value == target && url.percentEncodedQuery!.contains("%2B"))
        precondition(request.httpMethod == "GET" && request.value(forHTTPHeaderField: "Authorization") == "Bearer test-only")

        precondition(ProbeTarget.sites == [.chatGPT, .google, .x, .youtube])
        precondition(ProbeTarget.sites.map(\.url.host) == ["chatgpt.com", "www.google.com", "x.com", "www.youtube.com"])
        let archivedTargets = try JSONDecoder().decode([ProbeTarget].self, from: Data(#"["codex","antigravity"]"#.utf8))
        precondition(archivedTargets == [.codex, .antigravity])

        let ranking = Measurement.ranked([
            Measurement(node: Node(name: "B", type: "demo"), failure: "timeout"),
            Measurement(node: Node(name: "A", type: "demo"), delay: 100),
            Measurement(node: Node(name: "C", type: "demo"), delay: 80)
        ])
        precondition(ranking.map(\.node.name) == ["C", "A", "B"])

        var report = ProbeReport(candidateCount: 4, deepLimit: 2, sites: [.google, .chatGPT], demo: false)
        report.results[.health] = ranking + [Measurement(node: Node(name: "Slow", type: "demo"), delay: 1_501)]
        precondition(report.finalists.map(\.name) == ["C", "A"])
        let restored = try JSONDecoder().decode(ProbeReport.self, from: JSONEncoder().encode(report))
        precondition(restored.finalists == report.finalists)
        precondition(restored.exits == nil && restored.fixedRoute == nil)
        precondition(ProbeReport.screeningDelay([1600, 500], deep: false) == 500)
        precondition(ProbeReport.screeningDelay([1600, 500], deep: true) == 1050)
        precondition(ProbeReport.screeningDelay([], deep: false) == nil)
        let normalRules = try JSONDecoder().decode(RuleDestinations.self,
            from: Data(#"{"rules":[{"type":"Match","proxy":"DIRECT"}]}"#.utf8))
        precondition(normalRules.verifiableRoots == ["DIRECT"])
        let nestedRules = try JSONDecoder().decode(RuleDestinations.self,
            from: Data(#"{"rules":[{"type":"SubRules","proxy":"normal-web"},{"type":"Match","proxy":"DIRECT"}]}"#.utf8))
        precondition(nestedRules.verifiableRoots == nil)
        let network = UUID()
        let time = Date(timeIntervalSince1970: 1000)
        let evidence = ProbeSelectionEvidence(startedAt: time, network: network, port: "9090")
        precondition(evidence.isCurrent(network: network, port: "9090", now: time.addingTimeInterval(900)))
        precondition(!evidence.isCurrent(network: network, port: "9090", now: time.addingTimeInterval(901)))
        precondition(!evidence.isCurrent(network: UUID(), port: "9090", now: time))
        precondition(!evidence.isCurrent(network: network, port: "9091", now: time))

        let japan = Node(name: "日本 · 1", type: "demo")
        let taiwan = Node(name: "TW02", type: "demo")
        let hongKong = Node(name: "香港 JP 03", type: "demo")
        precondition(NodeRegion.sample([hongKong, japan, taiwan], count: 3) == [japan, taiwan])
        report.fixedRoute = true
        report.exits = [
            ranking[0].node: ExitObservation(region: "HK", ip: nil, routeConfirmed: true, note: nil),
            ranking[1].node: ExitObservation(region: "JP", ip: nil, routeConfirmed: true, note: nil)
        ]
        report.results[.download] = [
            Measurement(node: ranking[0].node, mbps: 100, routeConfirmed: true),
            Measurement(node: ranking[1].node, mbps: 50, routeConfirmed: true)
        ]
        let unchecked = Measurement(node: ranking[1].node, delay: 1, routeConfirmed: false)
        precondition(!report.canRank(unchecked, for: .google))
        precondition(report.canRank(unchecked, for: .health))
        precondition(report.ranking(for: .download).first?.mbps == 50)
        precondition(report.overall.map(\.node) == [ranking[1].node])
        let rollback = RouteRollback(port: "9090", group: "Group", original: "A", selected: "B", members: ["A", "B"])
        precondition(rollback.matches(SelectorState(type: "Selector", now: "B", all: ["B", "A"]), current: "9090"))
        precondition(!rollback.matches(SelectorState(type: "Selector", now: "B", all: ["A", "B", "C"]), current: "9090"))
        precondition(!rollback.matches(SelectorState(type: "Selector", now: "B", all: ["A", "B"]), current: "9091"))

        let nodes = (1...16).map { Node(name: "Node \($0)", type: "demo") }
        let tracker = ProbeTracker()
        await ProbeBatch.measure(nodes, target: .google, probe: { _, target in
            precondition(target == .google)
            return await tracker.measure()
        }) { report.results[.google, default: []].append($0) }
        let highestConcurrency = await tracker.highestConcurrency
        precondition(Set(report.ranking(for: .google).map(\.node)) == Set(nodes))
        precondition(report.results[.google]?.count == 16 && highestConcurrency <= 4)
    }
}

private actor ProbeTracker {
    private var active = 0
    private(set) var highestConcurrency = 0

    func measure() async -> Int {
        active += 1
        highestConcurrency = max(highestConcurrency, active)
        try? await Task.sleep(for: .milliseconds(10))
        active -= 1
        return 50
    }
}
