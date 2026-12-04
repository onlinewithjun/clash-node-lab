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
