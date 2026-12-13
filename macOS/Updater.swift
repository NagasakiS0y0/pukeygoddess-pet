import AppKit
import Foundation

enum UpdateCheckResult {
    case upToDate(current: String)
    case updateAvailable(latestTag: String, version: String, url: URL)
    case failed(String)
}

enum AppUpdater {
    static let releasesPageURL = URL(string: "https://github.com/NagasakiS0y0/pukeygoddess-pet/releases")!

    static var currentVersion: String {
        (Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String) ?? "1.4.1"
    }

    /// Manual-only check against GitHub's public Releases HTML page, avoiding api.github.com 403 rate limits.
    static func checkForUpdates(completion: @escaping (UpdateCheckResult) -> Void) {
        var req = URLRequest(url: releasesPageURL, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 12)
        req.setValue("PukeyGoddessPet-macOS/\(currentVersion)", forHTTPHeaderField: "User-Agent")

        URLSession.shared.dataTask(with: req) { data, response, error in
            if let error {
                DispatchQueue.main.async { completion(.failed("检查失败：\(error.localizedDescription)")) }
                return
            }
            guard let http = response as? HTTPURLResponse, (200..<400).contains(http.statusCode),
                  let data, let html = String(data: data, encoding: .utf8) else {
                let code = (response as? HTTPURLResponse)?.statusCode ?? 0
                DispatchQueue.main.async { completion(.failed("GitHub 返回状态 \(code)，请稍后重试")) }
                return
            }

            let tags = extractMacTags(from: html)
            guard let best = tags.max(by: { compareVersions($0.version, $1.version) < 0 }) else {
                DispatchQueue.main.async { completion(.upToDate(current: currentVersion)) }
                return
            }

            if compareVersions(best.version, currentVersion) > 0 {
                let url = URL(string: "https://github.com/NagasakiS0y0/pukeygoddess-pet/releases/tag/\(best.tag)") ?? releasesPageURL
                DispatchQueue.main.async { completion(.updateAvailable(latestTag: best.tag, version: best.version, url: url)) }
            } else {
                DispatchQueue.main.async { completion(.upToDate(current: currentVersion)) }
            }
        }.resume()
    }

    static func extractMacTags(from html: String) -> [(tag: String, version: String)] {
        guard let regex = try? NSRegularExpression(pattern: #"/NagasakiS0y0/pukeygoddess-pet/releases/tag/(mac-v([0-9]+\.[0-9]+\.[0-9]+))"#) else {
            return []
        }
        let range = NSRange(html.startIndex..., in: html)
        var seen = Set<String>()
        var out: [(String, String)] = []
        for m in regex.matches(in: html, range: range) {
            guard m.numberOfRanges >= 3,
                  let r1 = Range(m.range(at: 1), in: html),
                  let r2 = Range(m.range(at: 2), in: html) else { continue }
            let tag = String(html[r1])
            if seen.insert(tag).inserted {
                out.append((tag, String(html[r2])))
            }
        }
        return out
    }

    static func compareVersions(_ a: String, _ b: String) -> Int {
        let pa = a.split(separator: ".").compactMap { Int($0) }
        let pb = b.split(separator: ".").compactMap { Int($0) }
        let n = max(pa.count, pb.count)
        for i in 0..<n {
            let va = i < pa.count ? pa[i] : 0
            let vb = i < pb.count ? pb[i] : 0
            if va != vb { return va < vb ? -1 : 1 }
        }
        return 0
    }
}
