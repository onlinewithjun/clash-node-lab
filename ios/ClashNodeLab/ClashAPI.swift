import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

struct Node: Identifiable, Hashable, Codable, Sendable {
    let name: String
    let type: String
    var provider: String? = nil

    var id: Self { self }
}

struct Measurement: Identifiable, Codable, Sendable {
    let node: Node
    var delay: Int? = nil
    var failure: String? = nil

    var id: Node { node }

    static func ranked(_ measurements: [Self]) -> [Self] {
        measurements.sorted {
            if $0.delay != $1.delay { return ($0.delay ?? Int.max) < ($1.delay ?? Int.max) }
            let order = $0.node.name.localizedStandardCompare($1.node.name)
            if order != .orderedSame { return order == .orderedAscending }
            return ($0.node.provider ?? "") < ($1.node.provider ?? "")
        }
    }
}

enum ProbeTarget: String, CaseIterable, Identifiable, Codable, Sendable {
    case health, chatGPT, codex, antigravity, google

    static let sites = allCases.filter { $0 != .health }
    var id: Self { self }

    var title: String {
        switch self {
        case .health: "通用探测"
        case .chatGPT: "ChatGPT"
        case .codex: "Codex"
        case .antigravity: "Antigravity"
        case .google: "Google"
        }
    }

    var url: URL {
        let address = switch self {
        case .health: "https://www.gstatic.com/generate_204"
        case .chatGPT: "https://chatgpt.com/"
        case .codex: "https://chatgpt.com/backend-api/codex/responses"
        case .antigravity: "https://daily-cloudcode-pa.googleapis.com/v1internal:loadCodeAssist"
        case .google: "https://www.google.com/"
        }
        return URL(string: address)!
    }
}

struct ProbeReport: Identifiable, Codable, Sendable {
    static let maxScreeningDelay = 1_500
    var id = UUID()
    var startedAt = Date()
    let candidateCount: Int
    let deepLimit: Int
    let sites: [ProbeTarget]
    let demo: Bool
    var stopped = false
    var results: [ProbeTarget: [Measurement]] = [:]

    var completedCount: Int { results.values.reduce(0) { $0 + $1.count } }

    var finalists: [Node] {
        let screened = Measurement.ranked(results[.health, default: []])
        return screened.lazy.filter { ($0.delay ?? Int.max) <= Self.maxScreeningDelay }.prefix(deepLimit).map(\.node)
    }

    func ranking(for target: ProbeTarget) -> [Measurement] {
        Measurement.ranked(results[target, default: []])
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
        group.addTaskUnlessCancelled {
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

private final class NoRedirects: NSObject, URLSessionTaskDelegate, Sendable {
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
        let urlRequest = try request(path, query: query)
        let (data, response): (Data, URLResponse)
        do {
            (data, response) = try await Self.session.data(for: urlRequest)
        } catch {
            try Task.checkCancellation()
            throw ClashError.connection
        }
        guard let http = response as? HTTPURLResponse else { throw ClashError.invalidResponse }
        guard http.statusCode == 200 else { throw ClashError.status(http.statusCode) }
        do {
            return try JSONDecoder().decode(T.self, from: data)
        } catch {
            throw ClashError.invalidResponse
        }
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
