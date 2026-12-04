import Foundation

@main
struct CoreCheck {
    static func main() throws {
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
    }
}
