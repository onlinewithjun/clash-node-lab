import Foundation
import Network
import Combine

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
      const routing = [config.rules, config["sub-rules"], groups, listeners];
      if (JSON.stringify(routing).includes(group) ||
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
        let download: Measurement?
        let downloadAttempted: Bool
    }

    let api: ClashAPI

    func measure(_ node: Node, sites: [ProbeTarget], includeDownload: Bool = true) async throws -> Result {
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

        let trace = await observed(node, host: "www.cloudflare.com") { meter in
            try await exit(using: session, meter: meter)
        }
        let observation: ExitObservation
        switch trace.value {
        case .success(let value):
            observation = ExitObservation(region: value.region, ip: value.ip, routeConfirmed: trace.confirmed,
                note: !trace.confirmed ? "出口返回成功，未核验代理链" : value.region == "HK" ? "实测香港出口，已排除" : nil)
        case .failure(let failure):
            observation = ExitObservation(region: nil, ip: nil, routeConfirmed: false, note: failure.localizedDescription)
        }
        var siteResults: [ProbeTarget: Measurement] = [:]
        let excluded = observation.routeConfirmed && observation.region == "HK"
        if !excluded {
            for site in sites {
                if Task.isCancelled { break }
                siteResults[site] = await probeSite(site, node: node, session: session)
            }
        }

        var speed: Measurement?
        let downloadAttempted = includeDownload && !excluded && !Task.isCancelled
        if downloadAttempted { speed = await download(node, session: session) }
        if !Task.isCancelled, (try? await api.selector(Self.group))?.now != node.name {
            throw RoutedError.selectionChanged
        }
        return Result(exit: observation, sites: siteResults, download: speed, downloadAttempted: downloadAttempted)
    }

    private func exit(using session: URLSession, meter: RouteMetrics) async throws -> (region: String, ip: String) {
        var request = URLRequest(url: URL(string: "https://www.cloudflare.com/cdn-cgi/trace")!, timeoutInterval: 6)
        request.cachePolicy = .reloadIgnoringLocalCacheData
        let (bytes, response) = try await session.bytes(for: request, delegate: meter)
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
        let host = target.url.host!
        if target == .codex {
            let delegate = WebSocketStatus()
            let checked = await observed(node, host: host, meter: delegate) { _ in
                try await codexHandshake(configuration: session.configuration, delegate: delegate)
            }
            if case .success(let socket) = checked.value {
                if socket.opened {
                    return Measurement(node: node, delay: socket.delay, status: "WebSocket 握手成功", routeConfirmed: checked.confirmed)
                }
                if let code = socket.response?.statusCode {
                    if socket.response?.value(forHTTPHeaderField: "cf-mitigated")?.lowercased() == "challenge" {
                        return Measurement(node: node, failure: "风控验证", routeConfirmed: checked.confirmed)
                    }
                    if [401, 405].contains(code) {
                        return Measurement(node: node, delay: socket.delay, status: "需认证 · HTTP \(code)", routeConfirmed: checked.confirmed)
                    }
                    return Measurement(node: node, failure: "WebSocket 握手 · HTTP \(code)", routeConfirmed: checked.confirmed)
                }
            }
        }
        var request = URLRequest(url: target.url, timeoutInterval: 6)
        if target == .antigravity {
            request.httpMethod = "POST"
            request.httpBody = Data("{}".utf8)
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }
        let started = Date()
        let checked = await observed(node, host: host) { meter in
            let (bytes, response) = try await session.bytes(for: request, delegate: meter)
            defer { bytes.task.cancel() }
            guard let http = response as? HTTPURLResponse else { throw ClashError.invalidResponse }
            return (http, max(1, Int(Date().timeIntervalSince(started) * 1000)))
        }
        switch checked.value {
        case .success(let (http, delay)):
            if http.value(forHTTPHeaderField: "cf-mitigated")?.lowercased() == "challenge"
                || http.value(forHTTPHeaderField: "Location")?.contains("/sorry/") == true {
                return Measurement(node: node, failure: "风控验证", routeConfirmed: checked.confirmed)
            }
            if [ProbeTarget.codex, .antigravity].contains(target), [401, 405].contains(http.statusCode) {
                return Measurement(node: node, delay: delay, status: "需认证 · HTTP \(http.statusCode)", routeConfirmed: checked.confirmed)
            }
            if http.statusCode == 200 {
                if target == .codex { return Measurement(node: node, status: "HTTP 200 · 未验证 WebSocket", routeConfirmed: checked.confirmed) }
                return Measurement(node: node, delay: delay, status: "HTTP 200", routeConfirmed: checked.confirmed)
            }
            return Measurement(node: node, failure: "HTTP \(http.statusCode)", routeConfirmed: checked.confirmed)
        case .failure(let failure):
            return Measurement(node: node, failure: failure.localizedDescription, routeConfirmed: checked.confirmed)
        }
    }

    private func codexHandshake(configuration: URLSessionConfiguration, delegate: WebSocketStatus) async throws -> SocketObservation {
        try Task.checkCancellation()
        var address = URLComponents(url: ProbeTarget.codex.url, resolvingAgainstBaseURL: false)!
        address.scheme = "wss"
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

    private func download(_ node: Node, session: URLSession) async -> Measurement {
        var url = URLComponents(url: ProbeTarget.download.url, resolvingAgainstBaseURL: false)!
        url.queryItems = [URLQueryItem(name: "bytes", value: String(Self.sampleBytes)),
                          URLQueryItem(name: "sample", value: UUID().uuidString)]
        let meter = RouteMetrics()
        let request = URLRequest(url: url.url!, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 10)
        let checked = await observed(node, host: ProbeTarget.download.url.host!, meter: meter) { meter in
            let (file, response) = try await session.download(for: request, delegate: meter)
            defer { try? FileManager.default.removeItem(at: file) }
            let byteCount = try file.resourceValues(forKeys: [.fileSizeKey]).fileSize
            guard (response as? HTTPURLResponse)?.statusCode == 200, byteCount == Self.sampleBytes else {
                throw RoutedError.incompleteDownload
            }
        }
        if case .failure(let failure) = checked.value {
            return Measurement(node: node, failure: failure.localizedDescription, routeConfirmed: checked.confirmed)
        }
        guard let duration = meter.snapshot?.duration, duration > 0 else {
            return Measurement(node: node, failure: RoutedError.unverified.localizedDescription, routeConfirmed: false)
        }
        let speed = Double(Self.sampleBytes) * 8 / duration / 1_000_000
        return Measurement(node: node, mbps: speed, routeConfirmed: checked.confirmed)
    }

    private func observed<T>(
        _ node: Node, host: String, meter: RouteMetrics = RouteMetrics(),
        operation: (RouteMetrics) async throws -> T
    ) async -> (value: Swift.Result<T, any Error>, confirmed: Bool) {
        let watch = Task {
            var ports = Set<Int>()
            while !Task.isCancelled {
                if let snapshot = try? await api.connections() {
                    ports.formUnion(matchingPorts(snapshot, node: node, host: host))
                }
                do { try await Task.sleep(for: .milliseconds(25)) }
                catch { break }
            }
            return ports
        }
        defer { watch.cancel() }
        let result: Swift.Result<T, any Error>
        do { result = .success(try await withTaskCancellationHandler { try await operation(meter) } onCancel: { watch.cancel() }) }
        catch { result = .failure(error) }

        for _ in 0..<8 where meter.snapshot == nil && !Task.isCancelled {
            try? await Task.sleep(for: .milliseconds(20))
        }
        watch.cancel()
        var ports = await watch.value
        if let port = meter.snapshot?.localPort, !ports.contains(port), !Task.isCancelled,
           let latest = try? await api.connections() {
            ports.formUnion(matchingPorts(latest, node: node, host: host))
        }
        let localPort = meter.snapshot?.localPort
        return (result, localPort.map { ports.contains($0) } ?? false)
    }

    private func matchingPorts(_ connections: [RouteConnection], node: Node, host: String) -> [Int] {
        connections.compactMap { connection in
            let metadata = connection.metadata
            guard metadata.inboundName == Self.inbound, metadata.inboundPort == String(Self.port),
                  metadata.sourceIP == "127.0.0.1", metadata.host?.lowercased() == host.lowercased(),
                  connection.chains.first == node.name, connection.chains.contains(Self.group),
                  let source = metadata.sourcePort else { return nil }
            return Int(source)
        }
    }
}

final class TransportRevision: ObservableObject, @unchecked Sendable {
    private let monitor = NWPathMonitor()
    private let lock = NSLock()
    private var id: UUID?

    init() {
        monitor.pathUpdateHandler = { [weak self] path in
            guard let self else { return }
            self.lock.withLock { self.id = path.status == .satisfied ? UUID() : nil }
        }
        monitor.start(queue: DispatchQueue(label: "ClashNodeLab.transport"))
    }

    deinit { monitor.cancel() }

    var current: UUID? { lock.withLock { id } }

    func invalidate() { lock.withLock { if id != nil { id = UUID() } } }
}

private struct SocketObservation {
    let opened: Bool
    let response: HTTPURLResponse?
    let delay: Int
}

private final class WebSocketStatus: RouteMetrics, URLSessionWebSocketDelegate, @unchecked Sendable {
    private let lock = NSLock()
    private var connected = false

    var opened: Bool { lock.withLock { connected } }

    func urlSession(_ session: URLSession, webSocketTask: URLSessionWebSocketTask, didOpenWithProtocol protocol: String?) {
        lock.withLock { connected = true }
    }

}

enum RoutedError: LocalizedError {
    case missingSelector, selectionChanged, unknownNode, exitUnknown, incompleteDownload, unverified, rollbackMismatch, groupUsedByRules, evidenceExpired

    var errorDescription: String? {
        switch self {
        case .missingSelector: "Clash Mi 未载入独立测速组。请导入覆写并重新连接。"
        case .selectionChanged: "策略组选线已变化，已停止以避免误用线路。"
        case .unknownNode: "该节点名称不唯一，或不在当前策略组中。"
        case .exitUnknown: "出口服务未返回可识别的 IP 和地区。"
        case .incompleteDownload: "未收到完整的 2 MiB 下载样本。"
        case .unverified: "未同时确认代理连接、指定节点链路和下载计时，速率不计入排行。"
        case .rollbackMismatch: "当前配置或选线已变化，无法安全撤回。"
        case .groupUsedByRules: "无法确认测速组与日常路由隔离。请检查测速组引用和 SUB-RULE，可继续使用普通延迟模式。"
        case .evidenceExpired: "网络或控制地址已变化，或结果已过期。请重新测速核验出口。"
        }
    }
}

private class RouteMetrics: NSObject, URLSessionTaskDelegate, @unchecked Sendable {
    struct Snapshot {
        let localPort: Int?
        let duration: TimeInterval?
    }

    private let lock = NSLock()
    private var summary: Snapshot?

    var snapshot: Snapshot? { lock.withLock { summary } }

    func urlSession(_ session: URLSession, task: URLSessionTask, didFinishCollecting metrics: URLSessionTaskMetrics) {
        let transaction = metrics.transactionMetrics.last
        let localPort = transaction?.isProxyConnection == true && transaction?.resourceFetchType == .networkLoad
            ? transaction?.localPort : nil
        let duration = transaction?.responseStartDate.flatMap { start in transaction?.responseEndDate?.timeIntervalSince(start) }
        lock.withLock { summary = Snapshot(localPort: localPort, duration: duration) }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(nil)
    }
}
