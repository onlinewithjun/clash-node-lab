import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

struct Node: Identifiable, Hashable, Codable, Sendable {
    let name: String
    let type: String
    var provider: String? = nil

    var id: Self { self }

    var region: NodeRegion {
        let label = name.precomposedStringWithCompatibilityMapping
        return NodeRegion.allCases.first {
            !$0.pattern.isEmpty && label.range(of: $0.pattern, options: [.regularExpression, .caseInsensitive]) != nil
        } ?? .other
    }
}

enum NodeRegion: String, CaseIterable, Identifiable {
    case hongKong = "香港", japan = "日本", taiwan = "台湾", singapore = "新加坡", usa = "美国", other = "其他 / 未标注"

    var id: Self { self }
    var pattern: String {
        switch self {
        case .hongKong: #"🇭🇰|香港|(?<![a-z0-9])(?:hk|hkg|hong[ _-]*kong)(?=\d*([^a-z0-9]|$))"#
        case .japan: #"🇯🇵|日本|东京|東京|大阪|名古屋|(?<![a-z0-9])(?:jp|jpn|japan|tokyo)(?=\d*([^a-z0-9]|$))"#
        case .taiwan: #"🇹🇼|台湾|台灣|臺灣|台北|臺北|高雄|(?<![a-z0-9])(?:tw|twn|taiwan|taipei)(?=\d*([^a-z0-9]|$))"#
        case .singapore: #"🇸🇬|新加坡|狮城|獅城|(?<![a-z0-9])(?:sg|sgp|singapore)(?=\d*([^a-z0-9]|$))"#
        case .usa: #"🇺🇸|美国|美國|洛杉矶|洛杉磯|纽约|紐約|(?<![a-z0-9])(?:us|usa|united[ _-]+states)(?=\d*([^a-z0-9]|$))"#
        case .other: ""
        }
    }

    static func sample(_ nodes: [Node], count: Int) -> [Node] {
        let buckets = Dictionary(grouping: nodes, by: \.region)
        var result: [Node] = []
        for index in 0..<count {
            for region in allCases where region != .hongKong && result.count < count {
                if let bucket = buckets[region], index < bucket.count { result.append(bucket[index]) }
            }
            if result.count == count { break }
        }
        return result
    }
}

struct Measurement: Identifiable, Codable, Sendable {
    let node: Node
    var delay: Int? = nil
    var failure: String? = nil
    var mbps: Double? = nil
    var status: String? = nil
    var routeConfirmed: Bool? = nil

    var id: Node { node }

    static func ranked(_ measurements: [Self]) -> [Self] {
        measurements.sorted {
            if $0.mbps != $1.mbps { return ($0.mbps ?? -1) > ($1.mbps ?? -1) }
            if $0.delay != $1.delay { return ($0.delay ?? Int.max) < ($1.delay ?? Int.max) }
            let order = $0.node.name.localizedStandardCompare($1.node.name)
            if order != .orderedSame { return order == .orderedAscending }
            return ($0.node.provider ?? "") < ($1.node.provider ?? "")
        }
    }
}

enum ProbeTarget: String, Identifiable, Codable, Sendable {
    case health, chatGPT, google, x, youtube, download
    // Keep these keys so test history from earlier app versions still decodes.
    case codex, antigravity

    static let sites: [Self] = [.chatGPT, .google, .x, .youtube]
    var id: Self { self }

    var title: String {
        switch self {
        case .health: "通用探测"
        case .chatGPT: "ChatGPT"
        case .codex: "Codex"
        case .antigravity: "Antigravity"
        case .google: "Google"
        case .x: "X"
        case .youtube: "YouTube"
        case .download: "下载速率"
        }
    }

    var url: URL {
        let address = switch self {
        case .health: "https://www.gstatic.com/generate_204"
        case .chatGPT: "https://chatgpt.com/"
        case .codex: "https://chatgpt.com/backend-api/codex/responses"
        case .antigravity: "https://daily-cloudcode-pa.googleapis.com/v1internal:loadCodeAssist"
        case .google: "https://www.google.com/"
        case .x: "https://x.com/"
        case .youtube: "https://www.youtube.com/"
        case .download: "https://speed.cloudflare.com/__down"
        }
        return URL(string: address)!
    }
}

struct ProbeReport: Identifiable, Codable, Sendable {
    static let maxScreeningDelay = 1_500

    static func screeningDelay(_ values: [Int], deep: Bool) -> Int? {
        if !deep { return values.min() }
        let ordered = values.sorted()
        guard !ordered.isEmpty else { return nil }
        let middle = ordered.count / 2
        return ordered.count.isMultiple(of: 2)
            ? (ordered[middle - 1] + ordered[middle] + 1) / 2 : ordered[middle]
    }
    var id = UUID()
    var startedAt = Date()
    let candidateCount: Int
    let deepLimit: Int
    let sites: [ProbeTarget]
    let demo: Bool
    var stopped = false
    var results: [ProbeTarget: [Measurement]] = [:]
    var exits: [Node: ExitObservation]? = nil
    var fixedRoute: Bool? = nil
    var routedNodeLimit: Int? = nil

    var completedCount: Int { results.values.reduce(0) { $0 + $1.count } }

    var finalists: [Node] {
        let screened = Measurement.ranked(results[.health, default: []])
        return screened.lazy.filter { ($0.delay ?? Int.max) <= Self.maxScreeningDelay }.prefix(deepLimit).map(\.node)
    }

    func ranking(for target: ProbeTarget) -> [Measurement] {
        let rows = results[target, default: []]
        guard target != .health, fixedRoute == true else { return Measurement.ranked(rows) }
        return Measurement.ranked(rows.filter { canRank($0, for: target) })
            + rows.filter { !canRank($0, for: target) }
    }

    func canRank(_ measurement: Measurement, for target: ProbeTarget) -> Bool {
        target == .health || fixedRoute != true
            || (measurement.routeConfirmed == true && exits?[measurement.node]?.eligible == true)
    }

    var overall: [OverallStanding] {
        guard fixedRoute == true else { return [] }
        let eligible = finalists.filter { exits?[$0]?.eligible == true }
        let weightedRanks = (sites + [.download]).map { target in
            ranking(for: target).filter { ($0.delay != nil || $0.mbps != nil) && canRank($0, for: target) }.map(\.node)
        }
        return eligible.compactMap { node in
            let scores = weightedRanks.compactMap { $0.firstIndex(of: node).map { 1 / (1 + Double($0)) } }
            guard !scores.isEmpty else { return nil }
            return OverallStanding(node: node, coverage: scores.count, score: scores.reduce(0, +))
        }.sorted { lhs, rhs in
            if lhs.coverage != rhs.coverage { return lhs.coverage > rhs.coverage }
            if lhs.score != rhs.score { return lhs.score > rhs.score }
            return lhs.node.name.localizedStandardCompare(rhs.node.name) == .orderedAscending
        }
    }
}

struct ProbeSelectionEvidence: Sendable {
    let startedAt: Date
    let network: UUID
    let port: String

    func isCurrent(network: UUID?, port: String, now: Date = .now) -> Bool {
        let age = now.timeIntervalSince(startedAt)
        return self.network == network && self.port == port && (0...900).contains(age)
    }
}

struct OverallStanding: Identifiable {
    let node: Node
    let coverage: Int
    let score: Double
    var id: Node { node }
}

struct ExitObservation: Codable, Sendable {
    let region: String?
    let ip: String?
    let routeConfirmed: Bool
    let note: String?

    var eligible: Bool { routeConfirmed && region != nil && region != "HK" }
}

struct SelectorState: Codable, Sendable {
    let type: String
    let now: String?
    let all: [String]?

    var isSelector: Bool { type.lowercased() == "selector" }
}

struct RouteRollback: Codable, Sendable {
    let port: String
    let group: String
    let original: String
    let selected: String
    let members: [String]

    func matches(_ selector: SelectorState, current port: String) -> Bool {
        self.port == port && selector.isSelector && (selector.all ?? []).sorted() == members
    }
}

struct RouteConnection: Decodable, Sendable {
    struct Metadata: Decodable, Sendable {
        let inboundName: String?
        let inboundPort: String?
        let sourceIP: String?
        let sourcePort: String?
        let host: String?
    }

    let id: String
    let metadata: Metadata
    let chains: [String]
}

private struct RouteConnectionList: Decodable { let connections: [RouteConnection]? }

private struct ModeResponse: Decodable { let mode: String }

private struct SelectorInventory: Decodable { let proxies: [String: SelectorState] }

struct RuleDestinations: Decodable {
    struct Rule: Decodable {
        let type: String
        let proxy: String
    }
    let rules: [Rule]

    var verifiableRoots: [String]? {
        guard !rules.contains(where: {
            let type = $0.type.lowercased().filter(\.isLetter)
            return type == "subrules" || type == "subrule"
        }) else { return nil }
        return rules.map(\.proxy)
    }
}

enum ProbeBatch {
    @MainActor
    static func measure(
        _ nodes: [Node], target: ProbeTarget,
        probe: @escaping @Sendable (Node, ProbeTarget) async throws -> Int,
        receive: (Measurement) -> Void
    ) async {
        await withTaskGroup(of: Measurement?.self) { group in
            var pending = nodes.makeIterator()
            for _ in 0..<min(4, nodes.count) {
                guard let node = pending.next() else { break }
                enqueue(node, target: target, probe: probe, in: &group)
            }
            while let result = await group.next() {
                if let result { receive(result) }
                if !Task.isCancelled, let node = pending.next() {
                    enqueue(node, target: target, probe: probe, in: &group)
                }
            }
        }
    }

    private static func enqueue(
        _ node: Node, target: ProbeTarget,
        probe: @escaping @Sendable (Node, ProbeTarget) async throws -> Int,
        in group: inout TaskGroup<Measurement?>
    ) {
        _ = group.addTaskUnlessCancelled {
            do {
                return Measurement(node: node, delay: try await probe(node, target))
            } catch {
                guard !Task.isCancelled else { return nil }
                return Measurement(node: node, failure: error.localizedDescription)
            }
        }
    }
}

enum ClashError: LocalizedError {
    case invalidPort, connection, invalidResponse, status(Int), noDelay

    var errorDescription: String? {
        switch self {
        case .invalidPort: "控制端口应为 1–65535。"
        case .connection: "连不上 Clash Mi。请保持 VPN 已连接，并核对核心设置里的控制端口。"
        case .invalidResponse: "控制接口返回了无法识别的数据。请确认填的是外部控制端口。"
        case .status(401), .status(403): "认证未通过。请核对 Clash Mi 的面板密钥。"
        case .status(404): "找不到节点或接口（HTTP 404）。请刷新节点，或核对 Clash Mi 版本。"
        case .status(408), .status(504), .noDelay: "测速超时或无有效延迟。"
        case .status(let code): "控制接口返回 HTTP \(code)。"
        }
    }
}

final class NoRedirects: NSObject, URLSessionTaskDelegate, Sendable {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(nil)
    }
}

struct ClashAPI: Sendable {
    private let port: Int
    private let secret: String
    private static let session: URLSession = {
        let config = URLSessionConfiguration.ephemeral
        config.connectionProxyDictionary = [:]
        config.urlCache = nil
        config.httpShouldSetCookies = false
        config.urlCredentialStorage = nil
        config.timeoutIntervalForResource = 10
        return URLSession(configuration: config, delegate: NoRedirects(), delegateQueue: nil)
    }()

    init(port: String, secret: String) throws {
        guard let number = Int(port), (1...65535).contains(number) else { throw ClashError.invalidPort }
        self.port = number
        self.secret = secret
    }

    func nodes() async throws -> [Node] {
        let inventory: ProxyList = try await get(["proxies"])
        var nodes = inventory.proxies.compactMap { key, value in value.node(named: key) }
        let providers: ProviderList
        do {
            providers = try await get(["providers", "proxies"])
        } catch ClashError.status(404) {
            return Self.sorted(nodes)
        }

        for (provider, entry) in providers.providers where entry.vehicleType?.lowercased() != "compatible" {
            for proxy in entry.proxies {
                guard let name = proxy.name, let node = proxy.node(named: name, provider: provider) else { continue }
                nodes.append(node)
            }
        }
        let providerNames = Set(nodes.filter { $0.provider != nil }.map(\.name))
        return Self.sorted(Array(Set(nodes.filter { $0.provider != nil || !providerNames.contains($0.name) })))
    }

    func delay(for node: Node, target: URL) async throws -> Int {
        let query = [URLQueryItem(name: "url", value: target.absoluteString), URLQueryItem(name: "timeout", value: "5000")]
        let path = ["proxies", node.name, "delay"]
        let result: Delay
        if let provider = node.provider {
            result = try await get(["providers", "proxies", provider, node.name, "healthcheck"], query: query)
        } else {
            result = try await get(path, query: query)
        }
        guard result.delay > 0 else { throw ClashError.noDelay }
        return result.delay
    }

    func connections() async throws -> [RouteConnection] {
        let result: RouteConnectionList = try await get(["connections"])
        return result.connections ?? []
    }

    func selector(_ name: String) async throws -> SelectorState {
        try await get(["proxies", name])
    }

    func selectors() async throws -> [String: SelectorState] {
        let inventory: SelectorInventory = try await get(["proxies"])
        return inventory.proxies.filter { $0.value.isSelector }
    }

    func operatingMode() async throws -> String {
        let configuration: ModeResponse = try await get(["configs"])
        return configuration.mode.lowercased()
    }

    func isDedicated(_ group: String) async throws -> Bool {
        let inventory: SelectorInventory = try await get(["proxies"])
        let mode = try await operatingMode()
        var routes: [String]
        switch mode {
        case "global":
            guard let active = inventory.proxies["GLOBAL"]?.now else { return false }
            routes = [active]
        case "rule":
            let rules: RuleDestinations = try await get(["rules"])
            guard let roots = rules.verifiableRoots else { return false }
            routes = roots
        case "direct": routes = []
        default: return false
        }
        var visited = Set<String>()
        while let next = routes.popLast() {
            if next == group { return false }
            if visited.insert(next).inserted { routes.append(contentsOf: inventory.proxies[next]?.all ?? []) }
        }
        return true
    }

    func select(_ node: String, in group: String) async throws {
        var urlRequest = try request(["proxies", group])
        urlRequest.httpMethod = "PUT"
        urlRequest.setValue("application/json", forHTTPHeaderField: "Content-Type")
        urlRequest.httpBody = try JSONEncoder().encode(["name": node])
        _ = try await response(to: urlRequest, expected: 204)
    }

    func request(_ path: [String], query: [URLQueryItem] = []) throws -> URLRequest {
        var url = URLComponents()
        url.scheme = "http"
        url.host = "127.0.0.1"
        url.port = port
        let segmentCharacters = CharacterSet(charactersIn: "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_")
        let pathSegments = try path.map {
            guard let encoded = $0.addingPercentEncoding(withAllowedCharacters: segmentCharacters) else {
                throw ClashError.invalidResponse
            }
            return encoded
        }
        url.percentEncodedPath = "/" + pathSegments.joined(separator: "/")
        if !query.isEmpty {
            url.queryItems = query
            url.percentEncodedQuery = url.percentEncodedQuery?.replacingOccurrences(of: "+", with: "%2B")
        }
        guard let destination = url.url else { throw ClashError.invalidResponse }
        var request = URLRequest(url: destination, timeoutInterval: 8)
        if !secret.isEmpty { request.setValue("Bearer \(secret)", forHTTPHeaderField: "Authorization") }
        return request
    }

    private func get<T: Decodable>(_ path: [String], query: [URLQueryItem] = []) async throws -> T {
        let data = try await response(to: request(path, query: query), expected: 200)
        do {
            return try JSONDecoder().decode(T.self, from: data)
        } catch {
            throw ClashError.invalidResponse
        }
    }

    private func response(to urlRequest: URLRequest, expected: Int) async throws -> Data {
        let (data, response): (Data, URLResponse)
        do {
            (data, response) = try await Self.session.data(for: urlRequest)
        } catch {
            try Task.checkCancellation()
            throw ClashError.connection
        }
        guard let http = response as? HTTPURLResponse else { throw ClashError.invalidResponse }
        guard http.statusCode == expected else { throw ClashError.status(http.statusCode) }
        return data
    }

    private static func sorted(_ nodes: [Node]) -> [Node] {
        Measurement.ranked(nodes.map { Measurement(node: $0) }).map(\.node)
    }
}

private struct ProxyList: Decodable { let proxies: [String: Proxy] }
private struct ProviderList: Decodable { let providers: [String: Provider] }
private struct Provider: Decodable { let proxies: [Proxy]; let vehicleType: String? }
private struct Delay: Decodable { let delay: Int }

private struct Proxy: Decodable {
    let name: String?
    let type: String
    let all: [String]?

    func node(named name: String, provider: String? = nil) -> Node? {
        let excluded = ["direct", "reject", "rejectdrop", "compatible", "pass", "dns", "selector", "urltest",
                        "fallback", "loadbalance", "relay", "smart"]
        guard all == nil, !excluded.contains(type.lowercased()), !name.isEmpty else { return nil }
        return Node(name: name, type: type, provider: provider)
    }
}
