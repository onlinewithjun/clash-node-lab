import Foundation

@main
struct RoutedSmoke {
    static func main() async throws {
        let api = try ClashAPI(port: CommandLine.arguments[1], secret: "fixture-only")
        let mode = CommandLine.arguments[2]
        let result = try await RoutedProbe(api: api).measure(Node(name: "Fixture", type: "http"), sites: [.google],
                                                             includeDownload: mode != "sites-only")
        precondition(result.exit.routeConfirmed)
        precondition(result.exit.region != nil)
        precondition(result.sites[.google] != nil || result.exit.region == "HK")
        if result.exit.region != "HK" {
            switch mode {
            case "download": precondition((result.download?.mbps ?? 0) > 0 && result.download?.routeConfirmed == true)
            case "broken-download": precondition(result.download?.failure != nil && result.downloadAttempted)
            case "sites-only": precondition(result.download == nil && !result.downloadAttempted)
            default: preconditionFailure("Unknown test mode")
            }
        }
        print("PASS: \(mode) retains per-request route evidence and independent probe results")
    }
}
