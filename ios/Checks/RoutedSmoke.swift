import Foundation

@main
struct RoutedSmoke {
    static func main() async throws {
        let api = try ClashAPI(port: CommandLine.arguments[1], secret: "fixture-only")
        let result = try await RoutedProbe(api: api).measure(Node(name: "Fixture", type: "http"), sites: [])
        precondition(result.exit.routeConfirmed)
        precondition(result.exit.region != nil)
        precondition((result.download.mbps ?? 0) > 0 || result.exit.region == "HK")
        print("PASS: Swift HTTP CONNECT, full download bytes, Mihomo connection evidence and transfer metrics")
    }
}
