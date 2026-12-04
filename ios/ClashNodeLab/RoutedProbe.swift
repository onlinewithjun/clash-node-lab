import Foundation
import Network

struct RoutedProbe: Sendable {
    static let group = "CNL · 独立测速"
    static let inbound = "cnl-iphone-probe"
    static let port: UInt16 = 17890
    static let sampleBytes = 2 * 1_048_576
    static let maximumDownloads = 13

    static let configuration = """
    function addClashNodeLabProbe(config) {
      const group = "\(group)";
      const inbound = "\(inbound)";
      const port = \(port);
      const groups = config["proxy-groups"] || [];
      const listeners = config.listeners || [];
      if (groups.some(item => item.name === group) ||
          listeners.some(item => item.name === inbound || Number(item.port) === port) ||
          [config.port, config["mixed-port"], config["socks-port"], config["redir-port"], config["tproxy-port"]]
            .some(value => Number(value) === port)) {
        throw new Error("Clash Node Lab: 测速组或端口已被占用");
      }
      config["proxy-groups"] = groups.concat([{ name: group, type: "select", "include-all": true,
        proxies: ["REJECT"], "default-selected": "REJECT", hidden: true }]);
      config.listeners = listeners.concat([{ name: inbound, type: "http", listen: "127.0.0.1",
        port: port, proxy: group, users: [] }]);
      return config;
    }

    function main(config) {
      return addClashNodeLabProbe(config);
    }
    """

    struct Result {
        let exit: ExitObservation
        let sites: [ProbeTarget: Measurement]
        let download: Measurement
    }

    let api: ClashAPI

    func measure(_ node: Node, sites: [ProbeTarget]) async throws -> Result {
        let endpoint = NWEndpoint.hostPort(host: "127.0.0.1", port: NWEndpoint.Port(rawValue: Self.port)!)
        var proxy = ProxyConfiguration(httpCONNECTProxy: endpoint)
        proxy.allowFailover = false
        let config = URLSessionConfiguration.ephemeral
        config.proxyConfigurations = [proxy]
        config.httpShouldSetCookies = false
        config.urlCredentialStorage = nil
        config.urlCache = nil
        config.timeoutIntervalForResource = 12
        let session = URLSession(configuration: config, delegate: NoRedirects(), delegateQueue: nil)
        defer { session.invalidateAndCancel() }

        let trace = try await exit(using: session)
        let isHongKong = trace.region == "HK"
        var siteResults: [ProbeTarget: Measurement] = [:]
        if !isHongKong {
            for site in sites {
                try Task.checkCancellation()
                siteResults[site] = await probeSite(site, node: node, session: session)
            }
        }

        // Even an excluded exit needs a route witness before its region can be attributed.
        let speed = try await download(node, session: session)
        let selected = try await api.selector(Self.group)
        guard selected.now == node.name else { throw RoutedError.selectionChanged }
        let observation = ExitObservation(
            region: trace.region, ip: trace.ip, routeConfirmed: true,
            note: isHongKong ? "实测香港出口，已排除" : nil
        )
        return Result(exit: observation, sites: siteResults,
                      download: isHongKong ? Measurement(node: node, failure: "香港出口，已排除")
                          : Measurement(node: node, mbps: speed))
    }

    private func exit(using session: URLSession) async throws -> (region: String, ip: String) {
        var request = URLRequest(url: URL(string: "https://www.cloudflare.com/cdn-cgi/trace")!, timeoutInterval: 6)
        request.cachePolicy = .reloadIgnoringLocalCacheData
        let (bytes, response) = try await session.bytes(for: request)
        defer { bytes.task.cancel() }
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw RoutedError.exitUnknown }
        var data = Data()
        for try await byte in bytes {
            guard data.count < 4096 else { throw RoutedError.exitUnknown }
            data.append(byte)
        }
        let lines = String(decoding: data, as: UTF8.self).split(whereSeparator: \.isNewline)
        let region = lines.first { $0.hasPrefix("loc=") }.map { String($0.dropFirst(4)) }
        let ip = lines.first { $0.hasPrefix("ip=") }.map { String($0.dropFirst(3)) }
        guard let region, region.range(of: "^[A-Z]{2}$", options: .regularExpression) != nil,
              let ip, IPv4Address(ip) != nil || IPv6Address(ip) != nil else { throw RoutedError.exitUnknown }
        return (region, ip)
    }

    private func probeSite(_ target: ProbeTarget, node: Node, session: URLSession) async -> Measurement {
        if target == .codex, let socket = try? await codexHandshake(configuration: session.configuration) {
            if socket.opened { return Measurement(node: node, delay: socket.delay, status: "WebSocket 握手成功") }
            if let code = socket.response?.statusCode {
                if socket.response?.value(forHTTPHeaderField: "cf-mitigated")?.lowercased() == "challenge" {
                    return Measurement(node: node, failure: "风控验证")
                }
                if [401, 405].contains(code) {
                    return Measurement(node: node, delay: socket.delay, status: "需认证 · HTTP \(code)")
                }
                return Measurement(node: node, failure: "WebSocket 握手 · HTTP \(code)")
            }
        }
        var request = URLRequest(url: target.url, timeoutInterval: 6)
        if target == .antigravity {
            request.httpMethod = "POST"
            request.httpBody = Data("{}".utf8)
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }
        let started = Date()
        do {
            let (bytes, response) = try await session.bytes(for: request)
            defer { bytes.task.cancel() }
            guard let http = response as? HTTPURLResponse else { throw ClashError.invalidResponse }
            let delay = max(1, Int(Date().timeIntervalSince(started) * 1000))
            if http.value(forHTTPHeaderField: "cf-mitigated")?.lowercased() == "challenge"
                || http.value(forHTTPHeaderField: "Location")?.contains("/sorry/") == true {
                return Measurement(node: node, failure: "风控验证")
            }
            if [ProbeTarget.codex, .antigravity].contains(target), [401, 405].contains(http.statusCode) {
                return Measurement(node: node, delay: delay, status: "需认证 · HTTP \(http.statusCode)")
            }
            if http.statusCode == 200 {
                if target == .codex { return Measurement(node: node, status: "HTTP 200 · 未验证 WebSocket") }
                return Measurement(node: node, delay: delay, status: "HTTP 200")
            }
            return Measurement(node: node, failure: "HTTP \(http.statusCode)")
        } catch {
            return Measurement(node: node, failure: error.localizedDescription)
        }
    }

    private func codexHandshake(configuration: URLSessionConfiguration) async throws -> SocketObservation {
        try Task.checkCancellation()
        var address = URLComponents(url: ProbeTarget.codex.url, resolvingAgainstBaseURL: false)!
        address.scheme = "wss"
        let delegate = WebSocketStatus()
        let session = URLSession(configuration: configuration, delegate: delegate, delegateQueue: nil)
        let task = session.webSocketTask(with: address.url!)
        defer {
            task.cancel(with: .goingAway, reason: nil)
            session.invalidateAndCancel()
        }
        let started = Date()
        task.resume()
        for _ in 0..<120 {
            if delegate.opened || task.state == .completed { break }
            try await Task.sleep(for: .milliseconds(35))
        }
        return SocketObservation(opened: delegate.opened, response: task.response as? HTTPURLResponse,
                                 delay: max(1, Int(Date().timeIntervalSince(started) * 1000)))
    }

    private func download(_ node: Node, session: URLSession) async throws -> Double {
        var url = URLComponents(url: ProbeTarget.download.url, resolvingAgainstBaseURL: false)!
        url.queryItems = [URLQueryItem(name: "bytes", value: String(Self.sampleBytes)),
                          URLQueryItem(name: "sample", value: UUID().uuidString)]
        let existing = Set(try await api.connections().map(\.id))
        let meter = DownloadMetrics()
        let request = URLRequest(url: url.url!, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 10)
        try await withThrowingTaskGroup(of: Bool.self) { group in
            group.addTask { try await observeRoute(node, excluding: existing) }
            do {
                let (file, response) = try await session.download(for: request, delegate: meter)
                defer { try? FileManager.default.removeItem(at: file) }
                let byteCount = try file.resourceValues(forKeys: [.fileSizeKey]).fileSize
                guard (response as? HTTPURLResponse)?.statusCode == 200, byteCount == Self.sampleBytes else {
                    throw RoutedError.incompleteDownload
                }
                guard let seen = try await group.next(), seen else { throw RoutedError.unverified }
            } catch {
                group.cancelAll()
                throw error
            }
        }
        guard let duration = meter.transferTime, duration > 0 else { throw RoutedError.unverified }
        return Double(Self.sampleBytes) * 8 / duration / 1_000_000
    }

    private func observeRoute(_ node: Node, excluding ids: Set<String>) async throws -> Bool {
        let end = ContinuousClock.now.advanced(by: .seconds(12))
        while ContinuousClock.now < end {
            try Task.checkCancellation()
            let connections = try await api.connections()
            if connections.contains(where: { connection in
                !ids.contains(connection.id) && connection.metadata.inboundName == Self.inbound
                    && connection.metadata.inboundPort == String(Self.port)
                    && connection.metadata.sourceIP == "127.0.0.1"
                    && connection.metadata.host?.lowercased() == ProbeTarget.download.url.host
                    && connection.chains.first == node.name && connection.chains.contains(Self.group)
            }) { return true }
            try await Task.sleep(for: .milliseconds(35))
        }
        return false
    }
}

private struct SocketObservation {
    let opened: Bool
    let response: HTTPURLResponse?
    let delay: Int
}

private final class WebSocketStatus: NSObject, URLSessionWebSocketDelegate, @unchecked Sendable {
    private let lock = NSLock()
    private var connected = false

    var opened: Bool { lock.withLock { connected } }

    func urlSession(_ session: URLSession, webSocketTask: URLSessionWebSocketTask, didOpenWithProtocol protocol: String?) {
        lock.withLock { connected = true }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(nil)
    }
}

enum RoutedError: LocalizedError {
    case missingSelector, selectionChanged, unknownNode, exitUnknown, incompleteDownload, unverified, rollbackMismatch, groupUsedByRules

    var errorDescription: String? {
        switch self {
        case .missingSelector: "Clash Mi 未载入独立测速组。请导入覆写并重新连接。"
        case .selectionChanged: "策略组选线已变化，已停止以避免误用线路。"
        case .unknownNode: "该节点名称不唯一，或不在当前策略组中。"
        case .exitUnknown: "出口服务未返回可识别的 IP 和地区。"
        case .incompleteDownload: "未收到完整的 2 MiB 下载样本。"
        case .unverified: "未同时确认代理连接、指定节点链路和下载计时，速率不计入排行。"
        case .rollbackMismatch: "当前配置或选线已变化，无法安全撤回。"
        case .groupUsedByRules: "独立测速组已被日常规则引用。请从日常策略组和规则中移除后再测。"
        }
    }
}

private final class DownloadMetrics: NSObject, URLSessionTaskDelegate, @unchecked Sendable {
    private let lock = NSLock()
    private var time: TimeInterval?

    var transferTime: TimeInterval? { lock.withLock { time } }

    func urlSession(_ session: URLSession, task: URLSessionTask, didFinishCollecting metrics: URLSessionTaskMetrics) {
        guard let transaction = metrics.transactionMetrics.last, transaction.isProxyConnection,
              transaction.resourceFetchType == .networkLoad,
              let start = transaction.responseStartDate, let end = transaction.responseEndDate else { return }
        lock.withLock { time = end.timeIntervalSince(start) }
    }
}
